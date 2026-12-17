using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;
using Ops = Proofmark.Values.ValueOperations;

namespace Proofmark.Cel.Tests;

/// <summary>
/// Types as values, as CEL has them: <c>type(x)</c> gives the type of a value with its parameters erased, and the type
/// names (<c>int</c>, <c>list</c>, <c>null_type</c>, <c>type</c>; not <c>dyn</c>) denote type values. Any two type values
/// may be compared. A declared or local variable of the same name hides the denotation.
/// </summary>
public sealed class TypeValues
{
    private static readonly IReadOnlyDictionary<string, Value> None = new Dictionary<string, Value>(StringComparer.Ordinal);

    [Theory]
    [InlineData("type(1)", "int : type(int)")]
    [InlineData("type(1u)", "uint : type(uint)")]
    [InlineData("type(1.5)", "double : type(double)")]
    [InlineData("type(true)", "bool : type(bool)")]
    [InlineData("type('a')", "string : type(string)")]
    [InlineData("type(b'a')", "bytes : type(bytes)")]
    [InlineData("type(null)", "null_type : type(null_type)")]
    [InlineData("type([1])", "list : type(list(int))")]
    [InlineData("type({'a': 1})", "map : type(map(string, int))")]
    [InlineData("type(int)", "type : type(type(int))")]
    [InlineData("type(1 / 0)", "error(PM0302 1 / 0 divides by zero) : type(int)")]
    [InlineData("map", "map : type(map(dyn, dyn))")]
    [InlineData(".null_type", "null_type : type(null_type)")]
    [InlineData("type", "type : type(type(dyn))")]
    [InlineData("type([1]) == type(['a'])", "true : bool")]
    [InlineData("type(1) == int && type(1) != uint", "true : bool")]
    [InlineData("type(dyn(1u)) == uint", "true : bool")]
    [InlineData("[int, string]", "[int, string] : list(type(dyn))")]
    [InlineData("[int, int]", "[int, int] : list(type(int))")]
    [InlineData("[int] + [uint]", "[int, uint] : list(type(dyn))")]
    [InlineData("true ? int : uint", "int : type(dyn)")]
    [InlineData("[1].map(int, int + 1)", "[2] : list(int)")]
    public void Types_are_values(string text, string outcome)
    {
        var parsed = Parser.Parse(text);
        var check = Checker.Check(parsed, Shape.Empty);
        Assert.True(check.Succeeded, string.Join("\n", check.Diagnostics));
        Assert.Equal(outcome, $"{Evaluator.Evaluate(parsed.Expression!, None)} : {check.Type}");
    }

    [Theory]
    [InlineData("dyn", "PM0201 'dyn' isn't declared; nothing is declared here")]
    [InlineData("int + 1", "PM0202 '+' can't add a type and an int")]
    [InlineData("type()", "PM0204 type() can't take nothing; it takes a value")]
    [InlineData("size(int)", "PM0204 size() can't take a type; it takes a string, bytes, a list or a map")]
    [InlineData("[int] + [1]", "PM0202 '+' can't add a list of types and a list of ints")]
    public void Type_values_fit_only_where_a_type_or_any_value_does(string text, string message)
        => Assert.Equal(message, Checker.Check(Parser.Parse(text), Shape.Empty).Diagnostics.Single().ToString());

    [Fact]
    public void A_variable_hides_the_type_name_it_shares()
    {
        var parsed = Parser.Parse("int + 1");
        Assert.Equal(ExprType.Int, Checker.Check(parsed, Shape.Empty.WithVariable("int", ExprType.Int)).Type);
        Assert.Equal(Value.Of(3L), Evaluator.Evaluate(parsed.Expression!, new Dictionary<string, Value>(StringComparer.Ordinal) { ["int"] = Value.Of(2L) }));
    }

    [Fact]
    public void A_type_value_is_named_and_compares_by_name()
    {
        Assert.Equal(ValueKind.Type, Value.Type("int").Kind);
        Assert.Equal("int", Value.Type("int").Name);
        Assert.Equal(string.Empty, Value.Type(null!).Name);
        Assert.Equal(Value.Type("int").GetHashCode(), Value.Type("int").GetHashCode());
        Assert.True(Value.Type("int").Equals(Value.Type("int")));
        Assert.False(Value.Type("int").Equals(Value.Of("int")));
        Assert.Equal("type", Ops.TypeOf(Value.Type("google.protobuf.Duration")).ToString());
        Assert.Equal(ExprType.TypeOf(ExprType.Dyn), TypeRules.Literal(Value.Type("google.protobuf.Duration")));
        Assert.Equal(ExprType.TypeOf(ExprType.Int), TypeRules.Literal(Value.Type("int")));
        Assert.Equal("a type", ExprType.TypeOf(ExprType.Int).Describe());
        Assert.Equal("type(dyn)", ExprType.TypeOf(null!).ToString());
        Assert.Equal(TypeKind.Type, ExprType.TypeOf(ExprType.Int).Kind);
        Assert.True(Types.Compatible(ExprType.TypeOf(ExprType.Int), ExprType.TypeOf(ExprType.ListOf(ExprType.String))));
        Assert.False(Types.Compatible(ExprType.TypeOf(ExprType.Int), ExprType.Int));
        Assert.False(Types.Compatible(ExprType.ListOf(ExprType.Int), ExprType.ListOf(ExprType.String)));
        Assert.False(Types.Compatible(ExprType.FunctionOf(ExprType.Int), ExprType.FunctionOf(ExprType.Int, ExprType.Int)));
        Assert.Equal("error(PM0309 a type can't be a map key; keys are ints, uints, bools or strings)", Evaluator.Evaluate(Parser.Parse("{int: 1}").Expression!, None).ToString());
    }
}
