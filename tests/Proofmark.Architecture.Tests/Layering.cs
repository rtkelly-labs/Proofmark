using System.Reflection;
using ArchUnitNET.Fluent.Slices;
using Xunit;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// Proofmark's layers: <c>Proofmark.Cel</c> at the bottom, <c>Proofmark.Scenarios</c> and the host seam on it, the
/// generator on both, and the test runtime on nothing, with no cycle at any depth; Roslyn only in the generator, and nothing but
/// the BCL under the core, which loads inside the consumer's compiler.
/// </summary>
public sealed class Layering
{
    /// <summary>
    /// The Proofmark assemblies each src assembly may reference, which are only those beneath it and only those it
    /// needs: a host adopts Proofmark.Hosting with the core alone, without the spec parser, and generated tests take
    /// Proofmark.Testing with no Proofmark assembly behind it (the generator carries Cel and Scenarios in the compiler).
    /// </summary>
    private static readonly Dictionary<string, string[]> MayReference = new(StringComparer.Ordinal)
    {
        ["Proofmark.Cel"] = [],
        ["Proofmark.Scenarios"] = ["Proofmark.Cel"],
        ["Proofmark.Hosting"] = ["Proofmark.Cel"],
        ["Proofmark.Testing"] = [],
        ["Proofmark.Generator"] = ["Proofmark.Cel", "Proofmark.Scenarios"],
        // The proofmark tool reads claims with Scenarios and binds through `dotnet build`, never the generator in-process.
        ["Proofmark.Tool"] = ["Proofmark.Cel", "Proofmark.Scenarios"],
    };

    [Fact]
    public void Each_src_assembly_references_only_the_layers_beneath_it()
    {
        Assert.Equal(MayReference.Keys.Order(StringComparer.Ordinal), Src.All.Select(Name).Order(StringComparer.Ordinal));

        var faults = Src.All
            .SelectMany(assembly => References(assembly)
                .Where(static name => name.StartsWith("Proofmark.", StringComparison.Ordinal))
                .Where(name => !MayReference[Name(assembly)].Contains(name))
                .Select(name => $"{Name(assembly)} references {name}"))
            .ToList();

        Assert.Empty(faults);
    }

    [Fact]
    public void No_namespace_depends_on_another_that_depends_back_on_it() =>
        Src.Check(SliceRuleDefinition.Slices().Matching("Proofmark.(**)").Should().BeFreeOfCycles());

    [Fact]
    public void Only_the_generator_references_Roslyn()
    {
        var faults = Src.All
            .Where(static assembly => assembly != Src.Generator)
            .SelectMany(static assembly => References(assembly)
                .Where(static name => name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
                .Select(name => $"{Name(assembly)} references {name}"))
            .ToList();

        Assert.Empty(faults);
        Src.Check(RoslynFreeTypes(Src.Cel, Src.Scenarios, Src.Hosting, Src.Testing, Src.Tool));
    }

    /// <summary>The rule above can fail: the generator is made of Roslyn types.</summary>
    [Fact]
    public void The_Roslyn_rule_names_the_types_that_use_Roslyn()
    {
        var violations = Src.Violations(RoslynFreeTypes(Src.Generator));

        Assert.Contains(violations, static v => v.Contains("Proofmark.Generator.ClaimGenerator does depend on", StringComparison.Ordinal));
    }

    /// <summary>
    /// The core takes no package: on netstandard2.0 its polyfills are its own source, so it references netstandard alone,
    /// and on net10.0 and later only the framework's own assemblies, those in the runtime's directory.
    /// </summary>
    [Fact]
    public void The_core_references_only_the_BCL()
    {
        var framework = Src.Cel.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()!.FrameworkName;

        var foreign = References(Src.Cel).Where(name => !Bcl(framework, name)).ToList();

        Assert.Empty(foreign);
    }

    [Theory]
    [InlineData(".NETStandard,Version=v2.0", "netstandard", true)]
    [InlineData(".NETStandard,Version=v2.0", "System.Memory", false)]
    [InlineData(".NETCoreApp,Version=v11.0", "System.Runtime", true)]
    [InlineData(".NETCoreApp,Version=v11.0", "System.Memory", true)]
    [InlineData(".NETCoreApp,Version=v11.0", "Microsoft.Bcl.HashCode", false)]
    [InlineData(".NETCoreApp,Version=v11.0", "Proofmark.Scenarios", false)]
    public void The_BCL_is_the_framework_s_own_assemblies(string framework, string name, bool bcl) => Assert.Equal(bcl, Bcl(framework, name));

    private static bool Bcl(string framework, string name) =>
        framework.StartsWith(".NETStandard", StringComparison.Ordinal)
            ? name == "netstandard"
            : File.Exists(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, name + ".dll"));

    private static ArchUnitNET.Fluent.Syntax.Elements.Types.TypesShouldConjunction RoslynFreeTypes(params Assembly[] assemblies) =>
        Types().That().ResideInAssembly(assemblies[0], assemblies[1..])
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^Microsoft\.CodeAnalysis(\..*)?$")
            .AndShould().NotDependOnAnyTypesThat().ResideInAssemblyMatching(@"^Microsoft\.CodeAnalysis");

    private static string Name(Assembly assembly) => assembly.GetName().Name!;

    private static IEnumerable<string> References(Assembly assembly) => assembly.GetReferencedAssemblies().Select(static a => a.Name!);
}
