using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArchUnitNET.Fluent.Slices;
using Mono.Cecil;
using Xunit;
using ArchLoader = ArchUnitNET.Loader.ArchLoader;
using IType = ArchUnitNET.Domain.IType;
using LoadedArchitecture = ArchUnitNET.Domain.Architecture;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// The layer map's rules (<see cref="LayerMap"/>), for every layer: each references only the layers below it that it
/// names, and beyond them only the BCL and its foreign assemblies (so Roslyn only in the generator), on every target
/// framework it builds; each type depends only on what its layer may reference, and uses only the engine's seam; each
/// type lives in its layer's namespaces; no namespace cycle; and Testing's package ships exactly the generator. The
/// engine's own, stricter rules are <see cref="CelIsolation"/>'s.
/// </summary>
public sealed partial class Layering
{
    /// <summary>The map names every src project, and every layer it does not mark optional is built.</summary>
    [Fact]
    public void The_map_names_every_src_assembly()
    {
        var projects = Directory.GetDirectories(Path.Combine(Src.Root, "src"))
            .Where(static dir => File.Exists(Path.Combine(dir, Path.GetFileName(dir) + ".csproj")))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal);
        var mapped = LayerMap.Layers.Where(static l => !l.Optional || Src.All.Any(a => Name(a) == l.Assembly)).Select(static l => l.Assembly);

        Assert.Equal(mapped.Order(StringComparer.Ordinal), projects);
        Assert.Equal(mapped.Order(StringComparer.Ordinal), Src.All.Select(Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_map_is_layered() => Assert.Empty(MapFaults(LayerMap.Layers));

    /// <summary>The map's own check can fail: a reference up or across, a ship that isn't below, and a seam without the engine.</summary>
    [Fact]
    public void The_map_check_names_each_reference_that_is_not_below()
    {
        Layer[] map =
        [
            new("A", 0, []) { MayReference = ["B"] },
            new("B", 0, []) { Ships = ["A"] },
            new("C", 1, []) { MayReference = ["A", "Z"], Seam = ["A.T"] },
        ];

        FixtureTypes.AssertExactly(
            [
                "A may reference B, which is not below it",
                "B ships A, which is not below it",
                "C has a seam into Proofmark.Cel, which it may not reference",
                "C may reference Z, which the map does not name",
            ],
            MapFaults(map));
    }

    /// <summary>Read from every build of each assembly, so netstandard2.0, which the compiler loads, is checked too.</summary>
    [Fact]
    public void Each_assembly_references_only_what_its_layer_allows()
    {
        var faults = Src.All
            .SelectMany(static assembly => Src.Builds(assembly).SelectMany(build => ReferenceFaults(LayerMap.Of(Name(assembly)), build.Framework, build.Path)))
            .ToList();

        Assert.True(faults.Count == 0, "References the layer map does not allow:\n" + string.Join("\n", faults));
    }

    [Fact]
    public void The_reference_check_names_the_assembly_and_what_it_references()
    {
        var self = typeof(Layering).Assembly;
        var layer = new Layer(Name(self), 9, []) { MayReference = ["Proofmark.Claims"], Foreign = ["xunit", "TngTech", "ArchUnitNET", "Mono.Cecil"] };

        var faults = ReferenceFaults(layer, ".NETCoreApp,Version=v11.0", self.Location);

        FixtureTypes.AssertHas("Proofmark.Architecture.Tests (.NETCoreApp,Version=v11.0) references Proofmark.Cel, which it may not (it may reference Proofmark.Claims, the BCL, xunit*, TngTech*, ArchUnitNET*, Mono.Cecil*)", faults);
        Assert.DoesNotContain(faults, static f => f.Contains("references Proofmark.Claims,", StringComparison.Ordinal) || f.Contains("references System.Runtime,", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(".NETStandard,Version=v2.0", "netstandard", true)]
    [InlineData(".NETStandard,Version=v2.0", "System.Memory", false)]
    [InlineData(".NETCoreApp,Version=v11.0", "System.Runtime", true)]
    [InlineData(".NETCoreApp,Version=v11.0", "System.Memory", true)]
    [InlineData(".NETCoreApp,Version=v11.0", "Microsoft.Bcl.HashCode", false)]
    [InlineData(".NETCoreApp,Version=v11.0", "Proofmark.Claims", false)]
    public void The_BCL_is_the_framework_s_own_assemblies(string framework, string name, bool bcl) => Assert.Equal(bcl, Bcl(framework, name));

    /// <summary>Type by type, so a fault names the type that takes the dependency.</summary>
    [Fact]
    public void Each_type_depends_only_on_what_its_layer_may_reference()
    {
        var faults = Src.All
            .Where(static a => Name(a) != LayerMap.Engine)
            .SelectMany(static a => DependencyFaults(LayerMap.Of(Name(a)), Src.Loaded))
            .ToList();

        Assert.True(faults.Count == 0, "Dependencies the layer map does not allow:\n" + string.Join("\n", faults));
    }

    [Fact]
    public void The_dependency_check_names_the_type_and_its_dependency()
    {
        var layer = new Layer(Name(typeof(Layering).Assembly), 9, ["Proofmark.Architecture.Tests.**"]) { MayReference = [LayerMap.Engine], Bcl = ["System"] };

        var faults = DependencyFaults(layer, FixtureTypes.Loaded).Where(static f => f.StartsWith(FixtureTypes.Prefix, StringComparison.Ordinal));

        FixtureTypes.AssertExactly(
            [
                "Proofmark.Architecture.Tests.Fixtures.UsesClaims depends on Proofmark.Claims.Claim, in Proofmark.Claims, which Proofmark.Architecture.Tests may not reference",
                "Proofmark.Architecture.Tests.Fixtures.UsesHttp depends on System.Net.Http.HttpClient, in System.Net.Http, which is not on Proofmark.Architecture.Tests's BCL allowlist",
                "Proofmark.Architecture.Tests.Fixtures.UsesRoslyn depends on Microsoft.CodeAnalysis.SyntaxNode, in Microsoft.CodeAnalysis, which Proofmark.Architecture.Tests may not reference",
            ],
            faults);
    }

    /// <summary>A single BCL type a layer allows is admitted alone, not its namespace.</summary>
    [Fact]
    public void The_dependency_check_admits_a_single_allowed_BCL_type()
    {
        var layer = new Layer(Name(typeof(Layering).Assembly), 9, ["Proofmark.Architecture.Tests.**"])
        {
            MayReference = [LayerMap.Engine, "Proofmark.Claims"],
            Foreign = ["Microsoft.CodeAnalysis"],
            Bcl = ["System"],
            BclTypes = ["System.Net.Http.HttpClient"],
        };

        Assert.DoesNotContain(DependencyFaults(layer, FixtureTypes.Loaded), static f => f.StartsWith(FixtureTypes.Prefix, StringComparison.Ordinal));
    }

    /// <summary>A seam entry nothing uses is stale, so a seam only narrows.</summary>
    [Fact]
    public void Each_layer_uses_only_the_engine_s_seam()
    {
        var faults = Src.All
            .Where(static a => Name(a) != LayerMap.Engine)
            .SelectMany(static a => SeamFaults(LayerMap.Of(Name(a)), Src.Loaded))
            .ToList();

        Assert.True(faults.Count == 0, "Uses of the engine beyond the seam, and seam entries nothing uses:\n" + string.Join("\n", faults));
    }

    [Fact]
    public void The_seam_check_names_each_use_beyond_it_and_each_unused_entry()
    {
        var layer = new Layer(Name(typeof(Layering).Assembly), 9, []) { Seam = ["Proofmark.Expressions.Parser", "Proofmark.Expressions.Span"] };

        var faults = SeamFaults(layer, FixtureTypes.Loaded);

        FixtureTypes.AssertHas("Proofmark.Architecture.Tests.Fixtures.UsesEngine uses Proofmark.Expressions.Lexer, which is not on Proofmark.Architecture.Tests's seam", faults);
        FixtureTypes.AssertHas("Proofmark.Architecture.Tests's seam lists Proofmark.Expressions.Span, which it does not use", faults);
        Assert.DoesNotContain(faults, static f => f.Contains("Expressions.Parser,", StringComparison.Ordinal) || f.Contains("lists Proofmark.Expressions.Parser", StringComparison.Ordinal));
    }

    /// <summary>The engine's namespaces are <see cref="CelIsolation"/>'s rule, which holds the list of what is still moving.</summary>
    [Fact]
    public void Each_type_lives_in_its_layer_s_namespaces()
    {
        var faults = Src.All
            .Where(static a => Name(a) != LayerMap.Engine)
            .SelectMany(static a => NamespaceFaults(LayerMap.Of(Name(a)), Src.Loaded))
            .ToList();

        Assert.True(faults.Count == 0, "Types outside their layer's namespaces:\n" + string.Join("\n", faults));
    }

    [Fact]
    public void The_namespace_check_names_each_type_outside_its_layer()
    {
        var layer = new Layer(Name(typeof(Layering).Assembly), 9, ["Proofmark.Architecture"]);

        FixtureTypes.AssertHas("Proofmark.Architecture.Tests.Layering is in Proofmark.Architecture.Tests, which Proofmark.Architecture.Tests does not declare", NamespaceFaults(layer, FixtureTypes.Loaded));
    }

    [Fact]
    public void No_namespace_depends_on_another_that_depends_back_on_it() =>
        Src.Check(SliceRuleDefinition.Slices().Matching("Proofmark.(**)").Should().BeFreeOfCycles());

    /// <summary>
    /// A layer that ships others packs exactly their netstandard2.0 builds and those they reference, as analyzers: what
    /// Testing's package carries into the consumer's compiler.
    /// </summary>
    [Fact]
    public void Each_package_ships_what_its_layer_ships()
    {
        foreach (var layer in LayerMap.Layers.Where(static l => l.Ships.Length > 0))
        {
            Assert.Equal(layer.Ships.SelectMany(LayerMap.WithBeneath).Distinct().Order(StringComparer.Ordinal), Analyzers(layer.Assembly));
        }
    }

    internal static List<string> MapFaults(Layer[] map)
    {
        var level = map.ToDictionary(static l => l.Assembly, static l => l.Level, StringComparer.Ordinal);
        string Below(Layer layer, string verb, string target) =>
            !level.TryGetValue(target, out var at) ? $"{layer.Assembly} {verb} {target}, which the map does not name"
            : at >= layer.Level ? $"{layer.Assembly} {verb} {target}, which is not below it" : "";

        return
        [
            .. map.SelectMany(l => l.MayReference.Select(t => Below(l, "may reference", t)).Concat(l.Ships.Select(t => Below(l, "ships", t))))
                .Concat(map.Where(static l => l.Seam.Length > 0 && !l.MayReference.Contains(LayerMap.Engine))
                    .Select(static l => $"{l.Assembly} has a seam into {LayerMap.Engine}, which it may not reference"))
                .Where(static f => f.Length > 0)
                .Order(StringComparer.Ordinal),
        ];
    }

    internal static List<string> ReferenceFaults(Layer layer, string framework, string path)
    {
        using var module = ModuleDefinition.ReadModule(path);
        var allowed = string.Join(", ", [.. layer.MayReference, "the BCL", .. layer.Foreign.Select(static f => f + "*")]);
        return
        [
            .. module.AssemblyReferences.Select(static r => r.Name)
                .Where(name => !Allowed(layer, n => Bcl(framework, n), name))
                .Select(name => $"{layer.Assembly} ({framework}) references {name}, which it may not (it may reference {allowed})"),
        ];
    }

    /// <summary>
    /// ArchUnitNET resolves every build's BCL types to the running runtime's assemblies, a netstandard2.0 build's
    /// included, so here the BCL is the runtime's (and netstandard, should one stay unresolved).
    /// </summary>
    internal static List<string> DependencyFaults(Layer layer, LoadedArchitecture architecture) =>
    [
        .. Dependencies(layer, architecture)
            .Select(d => (d.Origin, d.Target, Assembly: AssemblyOf(d.Target)))
            .Where(d => d.Assembly != layer.Assembly)
            .Select(d => !Allowed(layer, RuntimeBcl, d.Assembly)
                    ? $"{d.Origin} depends on {d.Target.FullName}, in {d.Assembly}, which {layer.Assembly} may not reference"
                : layer.Bcl is { } bcl && RuntimeBcl(d.Assembly) && !bcl.Contains(d.Target.Namespace.FullName) && !layer.BclTypes.Contains(d.Target.FullName)
                    ? $"{d.Origin} depends on {d.Target.FullName}, in {d.Target.Namespace.FullName}, which is not on {layer.Assembly}'s BCL allowlist"
                : "")
            .Where(static f => f.Length > 0)
            .Distinct()
            .Order(StringComparer.Ordinal),
    ];

    internal static List<string> SeamFaults(Layer layer, LoadedArchitecture architecture)
    {
        var uses = Dependencies(layer, architecture)
            .Where(static d => AssemblyOf(d.Target) == LayerMap.Engine)
            .Select(static d => (d.Origin, Target: Outermost(d.Target.FullName)))
            .Distinct()
            .ToList();

        return
        [
            .. uses.Where(u => !layer.Seam.Contains(u.Target)).Select(u => $"{u.Origin} uses {u.Target}, which is not on {layer.Assembly}'s seam")
                .Concat(layer.Seam.Where(s => !uses.Exists(u => u.Target == s)).Select(s => $"{layer.Assembly}'s seam lists {s}, which it does not use"))
                .Order(StringComparer.Ordinal),
        ];
    }

    internal static List<string> NamespaceFaults(Layer layer, LoadedArchitecture architecture) =>
    [
        .. Declared(layer, architecture)
            .Where(t => !LayerMap.Owns(layer, t.Namespace.FullName))
            .Select(t => $"{t.FullName} is in {t.Namespace.FullName}, which {layer.Assembly} does not declare")
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>
    /// Each dependency of a layer's types, named by the type that takes it: a closure's or a lambda cache's dependency
    /// belongs to the type whose code it is. Generic parameters, and coverlet's hit trackers, are no dependency.
    /// </summary>
    internal static IEnumerable<(string Origin, IType Target)> Dependencies(Layer layer, LoadedArchitecture architecture) =>
        architecture.Types
            .Where(t => AssemblyOf(t) == layer.Assembly && !Instrumentation(t))
            .SelectMany(static t => t.Dependencies.Select(d => (Origin: Outermost(t.FullName), d.Target)))
            .Where(d => !d.Target.IsGenericParameter && !Instrumentation(d.Target) && d.Origin[0] != '<'
                && !(LayerMap.Linked.Contains(d.Target.FullName) && LayerMap.Owns(layer, d.Target.Namespace.FullName)));

    /// <summary>The types a layer's source declares, not those the compiler or coverlet add.</summary>
    internal static IEnumerable<IType> Declared(Layer layer, LoadedArchitecture architecture) =>
        architecture.Types.Where(t => AssemblyOf(t) == layer.Assembly && !Instrumentation(t) && !t.IsCompilerGenerated
            && Outermost(t.FullName).Split('.')[^1][0] != '<'
            && !(t.Namespace.FullName == "Microsoft.CodeAnalysis" && t.Name == "EmbeddedAttribute"));

    internal static bool Bcl(string framework, string name) =>
        framework.StartsWith(".NETStandard", StringComparison.Ordinal)
            ? name == "netstandard"
            : File.Exists(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, name + ".dll"));

    internal static string AssemblyOf(IType type) => type.Assembly.FullName.Split(',')[0];

    internal static string Framework(Assembly assembly) =>
        assembly.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()!.FrameworkName;

    /// <summary>The outermost type of a nested one: <c>A+B</c> or <c>A/B</c> ──▶ <c>A</c>.</summary>
    internal static string Outermost(string fullName) => fullName.Split('+', '/')[0];

    private static bool RuntimeBcl(string name) => name == "netstandard" || Bcl(".NETCoreApp", name);

    private static bool Allowed(Layer layer, Func<string, bool> bcl, string name) =>
        name == layer.Assembly
        || layer.MayReference.Contains(name)
        || bcl(name)
        || layer.Foreign.Any(f => name.StartsWith(f, StringComparison.Ordinal));

    private static bool Instrumentation(IType type) => type.Namespace.FullName.StartsWith("Coverlet", StringComparison.Ordinal);

    /// <summary>The assemblies a project's package puts in analyzers/dotnet/cs, from its project file.</summary>
    private static IEnumerable<string> Analyzers(string assembly) =>
        XDocument.Load(Path.Combine(Src.Root, "src", assembly, assembly + ".csproj")).Descendants("None")
            .Where(static e => (string?)e.Attribute("PackagePath") == "analyzers/dotnet/cs")
            .SelectMany(static e => DllName().Matches((string)e.Attribute("Include")!).Select(static m => m.Groups[1].Value))
            .Order(StringComparer.Ordinal);

    private static string Name(Assembly assembly) => assembly.GetName().Name!;

    [GeneratedRegex(@"([A-Za-z][\w.]*)\.dll")]
    private static partial Regex DllName();
}
