using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// How src's types are shaped: who sees each assembly's internals, and which public classes may be inherited.
/// </summary>
public sealed class TypeShape
{
    /// <summary>
    /// Each src assembly's InternalsVisibleTo grants, with why. A grant widens what a refactor must keep, so a new one is
    /// a decision, and one nothing uses is removed.
    /// </summary>
    private static readonly Dictionary<string, string[]> Friends = new(StringComparer.Ordinal)
    {
        // Claims reads the spec forms through the internal Parser.Parse(source, spec, definition); the two release together.
        ["Proofmark.Cel"] = ["Proofmark.Cel.Tests", "Proofmark.Claims", "Proofmark.Oracle"],
        // The generator reads the claim arrows; it ships the Claims build beside itself.
        ["Proofmark.Claims"] = ["Proofmark.Claims.Tests", "Proofmark.Generator"],
        ["Proofmark.Hosting"] = ["Proofmark.Hosting.Tests"],
        ["Proofmark.Testing"] = [],
        // The regression suite drives the generator's doc-comment front end; the oracle reuses its doc-project harness.
        ["Proofmark.Generator"] = ["Proofmark.Generator.Tests", "Proofmark.Oracle.Tests", "Proofmark.Regression.Tests"],
        // The internal oracle exposes its tokens, tables and witnesses only to its own suite.
        ["Proofmark.Oracle"] = ["Proofmark.Oracle.Tests"],
    };

    [Fact]
    public void Internals_are_visible_only_where_the_grants_say()
    {
        Assert.Equal(Friends.Keys.Order(StringComparer.Ordinal), Src.All.Select(static a => a.GetName().Name!).Order(StringComparer.Ordinal));
        foreach (var assembly in Src.All)
        {
            var granted = assembly.GetCustomAttributes<InternalsVisibleToAttribute>().Select(static a => a.AssemblyName).Order(StringComparer.Ordinal);

            Assert.Equal(Friends[assembly.GetName().Name!], granted);
        }
    }

    /// <summary>A public class is sealed or abstract: inheriting it is not part of any package's contract.</summary>
    [Fact]
    public void Public_concrete_classes_are_sealed() =>
        Src.Check(Classes().That().ArePublic().And().AreNotAbstract().Should().BeSealed());
}
