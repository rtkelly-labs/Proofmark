using Microsoft.CodeAnalysis;
using Proofmark.Claims.Headers;
using Proofmark.Generator.Binding;
using Proofmark.Generator.DocClaims;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Every member a header can name, printed as PM0521 lists it (<see cref="HeaderMembers.Hole"/>), reads back as a
/// header that names that member and no other: the printer and the parser agree on every type and member shape.
/// </summary>
public sealed class HeaderRoundTrips
{
    private const string Lib = """
        using System;
        using System.Collections;
        using System.Collections.Generic;

        namespace Lib.Shapes;

        public struct Every
        {
            public static void Of(bool a, byte b, sbyte c, short d, ushort e, int f, uint g, long h, ulong i, char j) { }
            public static void Of(float a, double b, decimal c, string d, object e) { }
            public static void Of(int[] a, int[,] b, int? c, string? d, IEnumerable e, List<int[]> f) { }
            public static void Of(Func<int, Func<string, bool>> a, KeyValuePair<int, string> b, Nested.Deeper c) { }
            public static void Of<T>(T a, T[] b, IEnumerable<T> c, T? d) where T : struct { }
            public static void Of<T, U>(Func<T, U> a, IDictionary<T, U> b) { }
            public static void Loose(dynamic a) { }

            public Every(int a) { }
            public Every(string a, int b) { }

            public int Value => 0;
            public static Every operator +(Every a) => a;
            public static Every operator +(Every a, Every b) => a;
            public static Every operator -(Every a) => a;
            public static Every operator -(Every a, Every b) => a;
            public static Every operator *(Every a, int b) => a;
            public static Every operator *(int a, Every b) => b;
            public static Every operator /(Every a, Every b) => a;
            public static Every operator %(Every a, Every b) => a;
            public static Every operator &(Every a, Every b) => a;
            public static Every operator |(Every a, Every b) => a;
            public static Every operator ^(Every a, Every b) => a;
            public static Every operator <<(Every a, int b) => a;
            public static Every operator >>(Every a, int b) => a;
            public static Every operator >>>(Every a, int b) => a;
            public static Every operator !(Every a) => a;
            public static Every operator ~(Every a) => a;
            public static Every operator ++(Every a) => a;
            public static Every operator --(Every a) => a;
            public static bool operator ==(Every a, Every b) => true;
            public static bool operator !=(Every a, Every b) => false;
            public static bool operator <(Every a, Every b) => true;
            public static bool operator >(Every a, Every b) => false;
            public static bool operator <=(Every a, Every b) => true;
            public static bool operator >=(Every a, Every b) => false;
            public static bool operator true(Every a) => true;
            public static bool operator false(Every a) => false;
            public static implicit operator Every(int a) => default;
            public static implicit operator Every(string a) => default;
            public static explicit operator int(Every a) => 0;
            public static explicit operator long(Every a) => 0;
            public override bool Equals(object? obj) => true;
            public override int GetHashCode() => 0;

            public static class Nested
            {
                public sealed class Deeper : IComparable, IComparable<Deeper>
                {
                    int IComparable.CompareTo(object? other) => 0;
                    int IComparable<Deeper>.CompareTo(Deeper? other) => 0;
                    public static int Count(Deeper a) => 0;
                }
            }
        }

        public interface IPattern<T>
        {
            string Format(T value);
            string Format(T value, int width);
        }
        """;

    private static readonly Lazy<Compilation> Library = new(() => DocProject.Of(Lib).Library);

    // By position, as Roslyn reads back no ID of a generic interface's explicit implementation.
    private static readonly Lazy<List<ISymbol>> Nameables = new(() => [.. Named(Library.Value).SelectMany(type => type.GetMembers()).Where(Nameable)]);

    public static TheoryData<int, string> Members()
    {
        var data = new TheoryData<int, string>();
        foreach (var (member, at) in Nameables.Value.Select((member, at) => (member, at)))
        {
            data.Add(at, member.GetDocumentationCommentId()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Members))]
    public void A_printed_member_reads_back_as_that_member(int at, string id)
    {
        var member = Nameables.Value[at];
        var printed = "Lib.Shapes." + HeaderMembers.Hole(member);

        var header = ClaimsHeader.Parse(printed, out var error);

        Assert.Null(error);
        Assert.Equal(printed, header!.ToString());
        var (group, problem, _) = HeaderMembers.Resolve(header!, printed, Library.Value, []);
        Assert.Null(problem);
        Assert.Equal([id], group.Select(found => found.GetDocumentationCommentId()));
        Assert.Same(member, Assert.Single(group));
    }

    [Fact]
    public void A_using_line_imports_the_type_and_a_name_two_imports_give_is_PM0521()
    {
        var header = ClaimsHeader.Parse("IPattern[_].Format(_)", out _)!;

        var (group, _, _) = HeaderMembers.Resolve(header, "IPattern[_].Format(_)", Library.Value, ["Lib.Shapes", "Lib.Nowhere.Deeper"]);

        Assert.Equal(["M:Lib.Shapes.IPattern`1.Format(`0)"], group.Select(found => found.GetDocumentationCommentId()));
    }

    private static IEnumerable<INamedTypeSymbol> Named(Compilation compilation)
    {
        var shapes = compilation.GlobalNamespace.GetNamespaceMembers().Single(n => n.Name == "Lib").GetNamespaceMembers().Single();
        return shapes.GetTypeMembers().SelectMany(Nested);

        static IEnumerable<INamedTypeSymbol> Nested(INamedTypeSymbol type) => [type, .. type.GetTypeMembers().SelectMany(Nested)];
    }

    private static bool Nameable(ISymbol member) => member switch
    {
        IMethodSymbol method => method.DeclaredAccessibility == Accessibility.Public || method.ExplicitInterfaceImplementations.Length > 0
            ? method.MethodKind is MethodKind.Ordinary or MethodKind.Constructor or MethodKind.UserDefinedOperator or MethodKind.Conversion or MethodKind.ExplicitInterfaceImplementation && !method.IsImplicitlyDeclared
            : false,
        IPropertySymbol property => property.DeclaredAccessibility == Accessibility.Public,
        _ => false,
    };
}
