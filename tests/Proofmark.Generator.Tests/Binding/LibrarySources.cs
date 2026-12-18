using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator.DocClaims;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A library's source file, forwarded by <c>&lt;ProofmarkDocProject&gt;</c>, is read without a semantic model: each
/// member whose doc comment carries a claim is keyed by what its declaration says (the metadata name of its type, its
/// name, kind, arity and normalised parameter types), so the binder can find it in the referenced library.
/// </summary>
public sealed class LibrarySources
{
    private const string Claim = """
        /// <code>
        /// 1 ── F() ──▶ 1
        /// </code>
        """;

    private const string Source = $$"""
        namespace Outer
        {
            namespace Inner
            {
                {{Claim}}
                public sealed class Box<T>
                {
                    {{Claim}}
                    public Box(global::System.Int32 value, string? name) { }

                    {{Claim}}
                    public static implicit operator Box<T>(T value) => new(0, null);

                    {{Claim}}
                    public static explicit operator int(Box<T> box) => 0;

                    {{Claim}}
                    public int Count => 0;

                    {{Claim}}
                    public int this[int index] => index;

                    {{Claim}}
                    public static Box<T> operator +(Box<T> a, Box<T> b) => a;

                    {{Claim}}
                    public TOut Map<TOut>(System.Func<T, TOut?> f) => default!;

                    public sealed class Nested
                    {
                        {{Claim}}
                        public static int Twice(this int x, params int[] rest) => x;
                    }
                }

                {{Claim}}
                public enum Colour { Red }
            }
        }

        {{Claim}}
        public static class Global
        {
            {{Claim}}
            public static int Plain() => 0;

            /// <summary>No claim.</summary>
            public static int Undocumented() => 0;
        }
        """;

    [Fact]
    public void An_operator_is_keyed_by_its_metadata_name_and_a_member_no_claim_documents_by_its_kind()
    {
        const string Operators = """
            namespace Lib;

            public struct V
            {
                /// <code>a ──▶ b</code>
                public static V operator +(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator +(V a) => a;

                /// <code>a ──▶ b</code>
                public static V operator -(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator -(V a) => a;

                /// <code>a ──▶ b</code>
                public static V operator *(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator /(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator %(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator &(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator |(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator ^(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator <<(V a, int b) => a;

                /// <code>a ──▶ b</code>
                public static V operator >>(V a, int b) => a;

                /// <code>a ──▶ b</code>
                public static V operator >>>(V a, int b) => a;

                /// <code>a ──▶ b</code>
                public static V operator ==(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator !=(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator <(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator >(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator <=(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator >=(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public static V operator !(V a) => a;

                /// <code>a ──▶ b</code>
                public static V operator ~(V a) => a;

                /// <code>a ──▶ b</code>
                public static V operator ++(V a) => a;

                /// <code>a ──▶ b</code>
                public static V operator --(V a) => a;

                /// <code>a ──▶ b</code>
                public static V operator true(V a) => a;

                /// <code>a ──▶ b</code>
                public static V operator false(V a) => a;

                /// <code>a ──▶ b</code>
                public static V operator checked +(V a, V b) => a;

                /// <code>a ──▶ b</code>
                public int this[int i] => i;

                /// <code>a ──▶ b</code>
                public event System.Action E { add { } remove { } }

                /// <code>a ──▶ b</code>
                public event System.Action F;

                /// <code>a ──▶ b</code>
                public int Size;

                /// <code>a ──▶ b</code>
                ~V() { }
            }

            public enum Colour
            {
                /// <code>a ──▶ b</code>
                Red,
            }
            """;

        var members = DocSource.Read("/lib/V.cs", SourceText.From(Operators), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "op_Addition",
                "op_UnaryPlus",
                "op_Subtraction",
                "op_UnaryNegation",
                "op_Multiply",
                "op_Division",
                "op_Modulus",
                "op_BitwiseAnd",
                "op_BitwiseOr",
                "op_ExclusiveOr",
                "op_LeftShift",
                "op_RightShift",
                "op_UnsignedRightShift",
                "op_Equality",
                "op_Inequality",
                "op_LessThan",
                "op_GreaterThan",
                "op_LessThanOrEqual",
                "op_GreaterThanOrEqual",
                "op_LogicalNot",
                "op_OnesComplement",
                "op_Increment",
                "op_Decrement",
                "op_True",
                "op_False",
                "op_CheckedAddition",
                "Indexer this[]",
                "Event E",
                "Event F",
                "Field Size",
                "Finalizer ~V",
                "Field Red",
            ],
            members.Where(static m => m.Key.Kind != DocMemberKind.Type).Select(static m => m.Key.Kind == DocMemberKind.Operator ? m.Key.Name : $"{m.Key.Kind} {m.Key.Name}"));
    }

    [Fact]
    public void Each_documented_member_is_keyed_by_its_declaration()
    {
        var members = DocSource.Read("/lib/Box.cs", SourceText.From(Source), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "Type Outer.Inner.Box`1.Box() Box",
                "Constructor Outer.Inner.Box`1..ctor(Int32,string) Box",
                "Operator Outer.Inner.Box`1.op_Implicit(T)~Box<T> op_Implicit",
                "Operator Outer.Inner.Box`1.op_Explicit(Box<T>)~int op_Explicit",
                "Property Outer.Inner.Box`1.Count() Count",
                "Indexer Outer.Inner.Box`1.this[]() this[]",
                "Operator Outer.Inner.Box`1.op_Addition(Box<T>,Box<T>) op_Addition",
                "Method Outer.Inner.Box`1.Map``1(Func<T,TOut>) Map",
                "Method Outer.Inner.Box`1+Nested.Twice(int,int[]) Twice extension",
                "Type Outer.Inner.Colour.Colour() Colour",
                "Type Global.Global() Global",
                "Method Global.Plain() Plain",
            ],
            members.Select(static m => $"{m.Key.Kind} {m.Key} {m.Key.ClaimName}{(m.Key.IsExtension ? " extension" : "")}"));
        Assert.Equal("Outer.Inner.Box`1..ctor(Int32, string)", members[1].Key.Display);
        Assert.Equal("Outer.Inner.Box`1.op_Explicit(Box<T>) to int", members[3].Key.Display);
        Assert.Equal(new Proofmark.Generator.Model.SourceSpot("/lib/Box.cs", 13, 13), members[1].Member.Spot);
    }

    [Fact]
    public void A_key_finds_its_member_in_the_library_only_when_exactly_one_fits()
    {
        const string library = """
            namespace Lib;

            public sealed class Box
            {
                public Box(int x) { }

                public static implicit operator Box(int x) => new(x);

                public int Count => 0;

                public int Size;

                public int M(int x) => x;

                public int M(int? x) => 0;

                public int N(int x) => x;

                public int N(string x) => 0;

                public int N<T>(int x) => x;

                public int N(int x, int y) => x;
            }
            """;
        var compilation = DocProject.Of(library).Library;
        string? Found(DocMemberKind kind, string name, int arity, params string[] parameters) =>
            Proofmark.Generator.Binding.ClaimBinder.Resolve(new MemberKey("Lib.Box", name, kind, arity, Proofmark.Generator.Model.EquatableArray.From(parameters.ToList()), false), compilation)?.ToDisplayString();

        Assert.Equal("Lib.Box.Count", Found(DocMemberKind.Property, "Count", 0));
        Assert.Equal("Lib.Box.Box(int)", Found(DocMemberKind.Constructor, ".ctor", 0, "int"));
        Assert.Equal("Lib.Box.implicit operator Lib.Box(int)", Found(DocMemberKind.Operator, "op_Implicit", 0, "int"));
        Assert.Equal("Lib.Box.N(string)", Found(DocMemberKind.Method, "N", 0, "string"));
        Assert.Equal("Lib.Box.N<T>(int)", Found(DocMemberKind.Method, "N", 1, "int"));
        Assert.Null(Found(DocMemberKind.Method, "M", 0, "int"));
        Assert.Null(Found(DocMemberKind.Method, "Size", 0));
        Assert.Null(Found(DocMemberKind.Property, "Size", 0));
        Assert.Null(Found(DocMemberKind.Property, "N", 0, "string"));
        Assert.Null(Found(DocMemberKind.Method, "N", 0, "int", "string"));
        Assert.Null(Found(DocMemberKind.Method, "N", 0, "long"));
        Assert.Null(Proofmark.Generator.Binding.ClaimBinder.Resolve(new MemberKey("Lib.Missing", "N", DocMemberKind.Method, 0, Proofmark.Generator.Model.EquatableArray<string>.Empty, false), compilation));
    }

    [Theory]
    [InlineData("int", "int")]
    [InlineData("global::System.Collections.Generic.List<global::System.String?>", "List<String>")]
    [InlineData("System.Func<T, (int A, string B)>", "Func<T,(intA,stringB)>")]
    [InlineData("int[]?", "int[]")]
    public void A_parameter_type_is_reduced_to_compare_with_the_library(string written, string normalised) =>
        Assert.Equal(normalised, MemberKey.Normalize(written));
}
