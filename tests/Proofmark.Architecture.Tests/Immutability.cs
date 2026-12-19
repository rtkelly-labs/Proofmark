using System.Reflection;
using Xunit;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// Public values are immutable after construction: public properties may be read-only or <c>init</c>-only, never
/// assignable through a <c>set</c> accessor. Mutation inside a call or private builder is allowed; callers holding a
/// public value must not be able to change it. Read from the built assemblies, so every public type added to src is
/// checked without a list to maintain.
/// </summary>
public sealed class Immutability
{
    [Fact]
    public void Public_properties_are_get_only_or_init_only()
    {
        var faults = Src.All
            .SelectMany(Src.Declared)
            .Where(static type => type.IsPublic || type.IsNestedPublic)
            .SelectMany(Assignable)
            .ToList();

        Assert.Empty(faults);
    }

    [Fact]
    public void The_check_names_each_assignable_property_and_allows_init()
    {
        _ = new Shapes.Mutable();
        _ = new Shapes.InitOnly { Value = "set once" };
        _ = new Shapes.GetOnly();

        Assert.Equal(
            [$"{typeof(Shapes.Mutable).FullName}.Value has a set accessor; use init or a get-only property"],
            Assignable(typeof(Shapes.Mutable)));
        Assert.Empty(Assignable(typeof(Shapes.InitOnly)));
        Assert.Empty(Assignable(typeof(Shapes.GetOnly)));
    }

    /// <summary>
    /// Each public property on <paramref name="type"/> that has a setter other than an <c>init</c> accessor. A property
    /// is public when its getter or setter is; inherited properties belong to their declaring type.
    /// </summary>
    private static IEnumerable<string> Assignable(Type type) =>
        type.GetProperties(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(static property => property.GetMethod is { IsPublic: true } || property.SetMethod is { IsPublic: true })
            .Where(static property => property.SetMethod is { } setter && !IsInit(setter))
            .Select(static property => $"{property.DeclaringType!.FullName}.{property.Name} has a set accessor; use init or a get-only property");

    /// <summary>Whether a setter is an <c>init</c> accessor, marked by its required IsExternalInit modifier.</summary>
    private static bool IsInit(MethodInfo setter) => setter.ReturnParameter
        .GetRequiredCustomModifiers()
        .Any(static modifier => modifier.Name == "IsExternalInit");

    private static class Shapes
    {
        public sealed class Mutable
        {
            public string Value { get; set; } = "";
        }

        public sealed record InitOnly
        {
            public string Value { get; init; } = "";
        }

        public sealed class GetOnly
        {
            public string Value { get; } = "";
        }
    }
}
