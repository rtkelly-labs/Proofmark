using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;
using ArchLoader = ArchUnitNET.Loader.ArchLoader;
using LoadedArchitecture = ArchUnitNET.Domain.Architecture;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// The CEL engine stands alone, so it can leave the repository: on every target framework it references only the BCL
/// (no package, no Proofmark assembly), its types use only its own namespaces and an explicit allowlist of the BCL's
/// (<see cref="LayerMap"/>), and nothing in it names Proofmark: no other Proofmark namespace, no type named for it, no
/// string that says it or a PM code. Read from each build's IL with ArchUnitNET and Cecil, closures counted as their
/// type's own code.
/// </summary>
public sealed partial class CelIsolation
{
    /// <summary>
    /// The engine's types that still break the use rule, each with what remains, while the split that makes the engine
    /// independent lands. Each list mutes only its own rule, and a listed type that no longer breaks it fails, so the
    /// lists only shrink. Edited by the engine split's author.
    /// </summary>
    internal static readonly Dictionary<string, string> PendingUses = new(StringComparer.Ordinal)
    {
        ["Proofmark.Excerpt"] = "src/Shared/Excerpt.cs is linked in; the engine keeps its own helper in its namespace",
        ["Proofmark.Values.Quoting"] = "quotes through the linked Proofmark.Excerpt",
    };

    /// <summary>The engine's types that still name Proofmark, each with what remains; see <see cref="PendingUses"/>.</summary>
    internal static readonly Dictionary<string, string> PendingNames = new(StringComparer.Ordinal)
    {
        ["Proofmark.Expressions.SyntaxErrors"] = "PM01xx and PM04xx codes, and \"Proofmark has no loops\" and its kin",
        ["Proofmark.Expressions.TypeErrors"] = "PM02xx codes",
        ["Proofmark.Values.Errors"] = "PM03xx codes",
        ["Proofmark.Evaluation.Evaluator"] = "PM0311",
    };

    private static readonly Layer Engine = LayerMap.Of(LayerMap.Engine);

    [Fact]
    public void The_engine_is_read_in_every_build()
    {
        var frameworks = Src.Builds(Src.Cel).Select(static b => b.Framework).ToList();

        Assert.Contains(".NETStandard,Version=v2.0", frameworks);
        Assert.Contains(Layering.Framework(Src.Cel), frameworks);
    }

    [Fact]
    public void The_engine_references_only_the_BCL()
    {
        var faults = Src.Builds(Src.Cel).SelectMany(static b => Layering.ReferenceFaults(Engine, b.Framework, b.Path)).ToList();

        Assert.True(faults.Count == 0, "The engine references more than the BCL:\n" + string.Join("\n", faults));
    }

    [Fact]
    public void The_engine_uses_only_its_own_namespaces_and_its_BCL_allowlist() =>
        AssertNone(Uses(), PendingUses, "Uses beyond the engine's own namespaces and BCL allowlist");

    [Fact]
    public void The_engine_names_no_Proofmark() =>
        AssertNone(Names(), PendingNames, "Proofmark named inside the engine");

    [Fact]
    public void Each_pending_type_still_breaks_its_rule()
    {
        var stale = Stale(Uses(), PendingUses).Select(static t => $"{t} (PendingUses)")
            .Concat(Stale(Names(), PendingNames).Select(static t => $"{t} (PendingNames)"))
            .ToList();

        Assert.True(stale.Count == 0, "Pending, but no longer breaking that rule (remove them):\n" + string.Join("\n", stale));
    }

    [Fact]
    public void The_use_check_names_the_type_and_what_it_uses()
    {
        var layer = new Layer("Proofmark.Architecture.Tests", 0, ["Proofmark.Architecture.Tests.Fixtures"]) { Bcl = ["System"] };

        var faults = UseFaults(layer, FixtureTypes.Loaded)
            .Where(static f => f.Type.StartsWith(FixtureTypes.Prefix, StringComparison.Ordinal)).Select(static f => f.Fault);

        FixtureTypes.AssertExactly(
            [
                "Proofmark.Architecture.Tests.Fixtures.UsesClaims depends on Proofmark.Claims.Claim, in Proofmark.Claims, which Proofmark.Architecture.Tests may not reference",
                "Proofmark.Architecture.Tests.Fixtures.UsesEngine depends on Proofmark.Expressions.Lexer, in Proofmark.Cel, which Proofmark.Architecture.Tests may not reference",
                "Proofmark.Architecture.Tests.Fixtures.UsesEngine depends on Proofmark.Expressions.Parser, in Proofmark.Cel, which Proofmark.Architecture.Tests may not reference",
                "Proofmark.Architecture.Tests.Fixtures.UsesEngine depends on Proofmark.Expressions.Source, in Proofmark.Cel, which Proofmark.Architecture.Tests may not reference",
                "Proofmark.Architecture.Tests.Fixtures.UsesHttp depends on System.Net.Http.HttpClient, in System.Net.Http, which is not on Proofmark.Architecture.Tests's BCL allowlist",
                "Proofmark.Architecture.Tests.Fixtures.UsesOwnNamespace depends on Proofmark.Architecture.Tests.Layering, in Proofmark.Architecture.Tests, which is not Proofmark.Architecture.Tests's own namespace",
                "Proofmark.Architecture.Tests.Fixtures.UsesRoslyn depends on Microsoft.CodeAnalysis.SyntaxNode, in Microsoft.CodeAnalysis, which Proofmark.Architecture.Tests may not reference",
            ],
            faults);
    }

    [Fact]
    public void The_name_check_names_each_type_that_says_Proofmark()
    {
        var faults = NameFaults(typeof(CelIsolation).Assembly.Location)
            .Where(static f => f.Type.StartsWith(FixtureTypes.Prefix, StringComparison.Ordinal)).Select(static f => f.Fault);

        FixtureTypes.AssertExactly(
            [
                "Proofmark.Architecture.Tests.Fixtures.ProofmarkNamed is named for Proofmark",
                "Proofmark.Architecture.Tests.Fixtures.SaysCodes names PM codes: PM0103, PM0201",
                "Proofmark.Architecture.Tests.Fixtures.SaysCodes says \"Proofmark has no loops\"",
            ],
            faults);
    }

    private static IEnumerable<(string Type, string Fault)> Uses() => Builds().SelectMany(static b => UseFaults(Engine, b.Architecture));

    private static IEnumerable<(string Type, string Fault)> Names() => Src.Builds(Src.Cel).SelectMany(static b => NameFaults(b.Path));

    private static IEnumerable<string> Stale(IEnumerable<(string Type, string Fault)> faults, Dictionary<string, string> pending)
    {
        var breaking = faults.Select(static f => f.Type).ToHashSet(StringComparer.Ordinal);
        return pending.Keys.Where(type => !breaking.Contains(type));
    }

    private static void AssertNone(IEnumerable<(string Type, string Fault)> faults, Dictionary<string, string> pending, string what)
    {
        var unlisted = faults.Where(f => !pending.ContainsKey(f.Type)).Select(static f => f.Fault).Distinct().ToList();

        Assert.True(unlisted.Count == 0, $"{what}:\n{string.Join("\n", unlisted)}");
    }

    /// <summary>Each build of the engine, loaded on its own for ArchUnitNET, uninstrumented.</summary>
    private static IEnumerable<(string Framework, LoadedArchitecture Architecture)> Builds() =>
        Src.Builds(Src.Cel).Select(static b => (b.Framework,
            new ArchLoader().LoadFilteredDirectory(Path.GetDirectoryName(b.Path)!, Path.GetFileName(b.Path)).Build()));

    /// <summary>
    /// What the layer's types use beyond what it may: <see cref="Layering.DependencyFaults"/>, its own types outside its
    /// namespaces (<see cref="Layering.NamespaceFaults"/>), and uses of them.
    /// </summary>
    internal static IEnumerable<(string Type, string Fault)> UseFaults(Layer layer, LoadedArchitecture architecture) =>
        Layering.DependencyFaults(layer, architecture).Select(static f => (Type: f[..f.IndexOf(' ', StringComparison.Ordinal)], Fault: f))
            .Concat(Layering.NamespaceFaults(layer, architecture).Select(static f => (Type: f[..f.IndexOf(' ', StringComparison.Ordinal)], Fault: f)))
            .Concat(Layering.Dependencies(layer, architecture)
                .Where(d => Layering.AssemblyOf(d.Target) == layer.Assembly && !LayerMap.Owns(layer, d.Target.Namespace.FullName)
                    && d.Origin != Layering.Outermost(d.Target.FullName))
                .Select(d => (Type: d.Origin, Fault: $"{d.Origin} depends on {Layering.Outermost(d.Target.FullName)}, in {layer.Assembly}, which is not {layer.Assembly}'s own namespace")))
            .Distinct()
            .OrderBy(static f => f.Fault, StringComparer.Ordinal);

    /// <summary>
    /// Each type of an assembly file named for Proofmark, or whose code or constants say Proofmark or a PM code; a
    /// closure's strings are its type's.
    /// </summary>
    internal static IEnumerable<(string Type, string Fault)> NameFaults(string path)
    {
        using var module = ModuleDefinition.ReadModule(path);
        var types = module.GetTypes().Where(static t => !t.Namespace.StartsWith("Coverlet", StringComparison.Ordinal)).ToList();
        var strings = types
            .SelectMany(static t => t.Methods.Where(static m => m.HasBody)
                .SelectMany(static m => m.Body.Instructions.Where(static i => i.OpCode == OpCodes.Ldstr).Select(static i => (string)i.Operand))
                .Concat(t.Fields.Where(static f => f.HasConstant && f.Constant is string).Select(static f => (string)f.Constant))
                .Select(s => (Type: Owner(t), Text: s)))
            .ToList();

        return
        [
            .. types.Where(static t => t.Name.Contains("Proofmark", StringComparison.Ordinal)).Select(static t => (Owner(t), $"{Owner(t)} is named for Proofmark"))
                .Concat(strings.Where(static s => s.Text.Contains("Proofmark", StringComparison.Ordinal))
                    .Select(static s => (s.Type, $"{s.Type} says \"{Quote(s.Text)}\"")))
                .Concat(strings.GroupBy(static s => s.Type, static s => PmCode().Matches(s.Text).Select(static m => m.Value))
                    .Select(static g => (g.Key, Codes: g.SelectMany(static c => c).Distinct().Order(StringComparer.Ordinal).ToList()))
                    .Where(static g => g.Codes.Count > 0)
                    .Select(static g => (g.Key, $"{g.Key} names PM codes: {string.Join(", ", g.Codes)}")))
                .Distinct()
                .OrderBy(static f => f.Item2, StringComparer.Ordinal),
        ];
    }

    /// <summary>A string as a message quotes it: at most 60 characters.</summary>
    private static string Quote(string text) => text.Length <= 60 ? text : text[..59] + "…";

    private static string Owner(TypeDefinition type) => type.DeclaringType is { } outer ? Owner(outer) : type.FullName;

    [GeneratedRegex(@"\bPM\d{4}\b")]
    private static partial Regex PmCode();
}
