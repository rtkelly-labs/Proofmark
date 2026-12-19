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
        // The placeholder suite and the AOT smoke app exercise the skeleton without making it public API.
        ["Proofmark"] = ["Proofmark.AotSmoke", "Proofmark.Tests"],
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
        Src.Check(Classes().That().ArePublic().And().AreNotAbstract().Should().BeSealed().WithoutRequiringPositiveResults());
}
