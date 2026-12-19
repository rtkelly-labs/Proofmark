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
            .Where(Src.IsPublic)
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
        _ = new Shapes.RefMutable();
        _ = new Shapes.RefReadonly();
        _ = new HiddenShapes.Mutable();

        Assert.Equal(
            [$"{typeof(Shapes.Mutable).FullName}.Value has a set accessor; use init or a get-only property"],
            Assignable(typeof(Shapes.Mutable)));
        Assert.Empty(Assignable(typeof(Shapes.InitOnly)));
        Assert.Empty(Assignable(typeof(Shapes.GetOnly)));
        Assert.Equal(
            [$"{typeof(Shapes.RefMutable).FullName}.Value has a writable ref-return getter; return by value or ref readonly"],
            Assignable(typeof(Shapes.RefMutable)));
        Assert.Empty(Assignable(typeof(Shapes.RefReadonly)));
    }

    [Fact]
    public void Public_check_uses_the_complete_declaring_type_chain()
    {
        Assert.True(Src.IsPublic(typeof(List<int>.Enumerator)));
        Assert.False(Src.IsPublic(typeof(HiddenShapes.Mutable)));
    }

    [Fact]
    public void Public_fields_are_const_or_readonly()
    {
        var faults = Src.All
            .SelectMany(Src.Declared)
            .Where(Src.IsPublic)
            .SelectMany(WritableFields)
            .ToList();

        Assert.Empty(faults);
    }

    [Fact]
    public void The_field_check_names_each_writable_field_and_allows_constants_and_readonly()
    {
        _ = new Shapes.Fields.Mutable();
        _ = new Shapes.Fields.ReadOnlyField();
        _ = Shapes.Fields.Constant;
        _ = Shapes.Fields.ReadOnlyField.Shared;

        Assert.Equal(
            [
                $"{typeof(Shapes.Fields.Mutable).FullName}.Shared is a writable public field; use a get-only property, const or static readonly",
                $"{typeof(Shapes.Fields.Mutable).FullName}.Value is a writable public field; use a get-only property, const or static readonly",
            ],
            WritableFields(typeof(Shapes.Fields.Mutable)).Order(StringComparer.Ordinal));
        Assert.Empty(WritableFields(typeof(Shapes.Fields.ReadOnlyField)));
    }

    /// <summary>Each public field on <paramref name="type"/> that a caller can assign: not a constant and not read-only.</summary>
    private static IEnumerable<string> WritableFields(Type type) =>
        type.IsEnum
            ? []
            : type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(static field => !field.IsLiteral && !field.IsInitOnly)
                .Select(static field => $"{field.DeclaringType!.FullName}.{field.Name} is a writable public field; use a get-only property, const or static readonly");

    [Fact]
    public void Public_structs_are_readonly()
    {
        var faults = Src.All
            .SelectMany(Src.Declared)
            .Where(static type => Src.IsPublic(type) && type.IsValueType && !type.IsEnum && !type.IsPrimitive)
            .Where(static type => !IsReadOnly(type))
            .Select(static type => $"{type.FullName} is a mutable public struct; mark it readonly")
            .ToList();

        Assert.Empty(faults);
    }

    [Fact]
    public void The_struct_check_names_a_mutable_struct_and_allows_a_readonly_one()
    {
        _ = new Shapes.Structs.Mutable(1);
        _ = new Shapes.Structs.Immutable(1);

        Assert.Equal(
            [$"{typeof(Shapes.Structs.Mutable).FullName} is a mutable public struct; mark it readonly"],
            MutableStructs(typeof(Shapes.Structs.Mutable)));
        Assert.Empty(MutableStructs(typeof(Shapes.Structs.Immutable)));
    }

    private static IEnumerable<string> MutableStructs(Type type) =>
        type.IsValueType && !type.IsEnum && !IsReadOnly(type)
            ? [$"{type.FullName} is a mutable public struct; mark it readonly"]
            : [];

    private static bool IsReadOnly(Type type) => type.GetCustomAttributesData()
        .Any(static attribute => attribute.AttributeType.Namespace == "System.Runtime.CompilerServices"
            && attribute.AttributeType.Name == "IsReadOnlyAttribute");

    [Fact]
    public void Public_collection_members_use_read_only_interfaces()
    {
        var faults = Src.All
            .SelectMany(Src.Declared)
            .Where(Src.IsPublic)
            .SelectMany(CollectionFaults)
            .ToList();

        Assert.Empty(faults);
    }

    [Fact]
    public void The_collection_check_names_mutable_members_and_allows_read_only_interfaces()
    {
        _ = new Shapes.Collections.Bad();
        _ = new Shapes.Collections.Good();

        Assert.Equal(
            [$"{typeof(Shapes.Collections.Bad).FullName}.Bits exposes System.Collections.BitArray; use IReadOnlyList, IReadOnlyCollection, IReadOnlyDictionary or IEnumerable"],
            CollectionFaults(typeof(Shapes.Collections.Bad)));
        Assert.Empty(CollectionFaults(typeof(Shapes.Collections.Good)));
    }

    private static IEnumerable<string> CollectionFaults(Type type) =>
        type.GetMembers(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Select(static member => member switch
            {
                PropertyInfo property => (Name: property.Name, Type: (Type?)property.PropertyType),
                FieldInfo field => (Name: field.Name, Type: (Type?)field.FieldType),
                _ => (Name: "", Type: null),
            })
            .Where(static member => member.Type is not null && IsMutableCollection(member.Type))
            .Select(member => $"{type.FullName}.{member.Name} exposes {member.Type}; use IReadOnlyList, IReadOnlyCollection, IReadOnlyDictionary or IEnumerable");

    private static bool IsMutableCollection(Type type)
    {
        if (type == typeof(string) || !typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
        {
            return false;
        }

        if (!type.IsGenericType)
        {
            return true;
        }

        var definition = type.GetGenericTypeDefinition();
        return definition != typeof(IReadOnlyList<>)
            && definition != typeof(IReadOnlyCollection<>)
            && definition != typeof(IReadOnlyDictionary<,>)
            && definition != typeof(IEnumerable<>);
    }

    /// <summary>
    /// Each public property on <paramref name="type"/> that has a setter other than an <c>init</c> accessor, or a getter
    /// that returns a writable by-reference value. A property is public when its getter or setter is; inherited
    /// properties belong to their declaring type.
    /// </summary>
    private static IEnumerable<string> Assignable(Type type) =>
        type.GetProperties(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(static property => property.GetMethod is { IsPublic: true } || property.SetMethod is { IsPublic: true })
            .Select(static property => property.SetMethod is { } setter && !IsInit(setter)
                ? $"{property.DeclaringType!.FullName}.{property.Name} has a set accessor; use init or a get-only property"
                : property.GetMethod is { IsPublic: true } getter && IsWritableRef(getter)
                    ? $"{property.DeclaringType!.FullName}.{property.Name} has a writable ref-return getter; return by value or ref readonly"
                    : null)
            .OfType<string>();

    /// <summary>Whether a setter is an <c>init</c> accessor, marked by its required IsExternalInit modifier.</summary>
    private static bool IsInit(MethodInfo setter) => setter.ReturnParameter
        .GetRequiredCustomModifiers()
        .Any(static modifier => modifier.Name == "IsExternalInit");

    /// <summary>Whether a getter returns a writable reference rather than a value or a <c>ref readonly</c>.</summary>
    private static bool IsWritableRef(MethodInfo getter) =>
        getter.ReturnType.IsByRef
        && !getter.ReturnParameter.GetRequiredCustomModifiers().Any(static modifier =>
            modifier.FullName == typeof(System.Runtime.InteropServices.InAttribute).FullName);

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

        public sealed class RefMutable
        {
            private int _value;

            public ref int Value => ref _value;
        }

        public sealed class RefReadonly
        {
            private readonly int _value;

            public ref readonly int Value => ref _value;
        }

        public static class Fields
        {
            public sealed class Mutable
            {
                public static int Shared;

                public int Value;

                public Mutable()
                {
                    Shared = 1;
                    Value = 1;
                }
            }

            public sealed class ReadOnlyField
            {
                public static readonly object Shared = new();
            }

            public const int Constant = 1;
        }

        public static class Structs
        {
            public struct Mutable
            {
                public Mutable(int value) => Value = value;

                public int Value { get; set; }
            }

            public readonly struct Immutable
            {
                public Immutable(int value) => Value = value;

                public int Value { get; }
            }
        }

        public static class Collections
        {
            public sealed class Bad
            {
                public System.Collections.BitArray Bits { get; } = new(1);
            }

            public sealed class Good
            {
                private readonly string[] _names = [];

                public IReadOnlyList<int> Values { get; } = [];

                public IReadOnlyDictionary<string, int> Map { get; } = new Dictionary<string, int>();

                public IEnumerable<string> Names => _names;
            }
        }
    }
}

internal static class HiddenShapes
{
    public sealed class Mutable
    {
        public string Value { get; set; } = "";
    }
}
