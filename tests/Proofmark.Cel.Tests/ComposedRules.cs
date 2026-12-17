using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// The pure-CEL rules the checker composes with a shape, and a binder over other symbols will compose with its own:
/// typing, operators and macros, over types alone. Each rule gives what the checker gives for the same types.
/// </summary>
public sealed class ComposedRules
{
    private static readonly ExprType ListInt = ExprType.ListOf(ExprType.Int);
    private static readonly ExprType MapStringInt = ExprType.MapOf(ExprType.String, ExprType.Int);

    [Fact]
    public void Literals_take_their_kind_and_a_value_built_in_code_is_dyn_inside()
    {
        Assert.Equal(
            ["bool", "int", "uint", "double", "string", "bytes", "null_type", "list(dyn)", "map(dyn, dyn)", "error"],
            new[]
            {
                Value.True, Value.Of(1L), Value.Of(1UL), Value.Of(1.5), Value.Of("a"), Value.OfBytes([1]), Value.Null,
                Value.List([Value.Of(1L)]), Value.Map([new(Value.Of("k"), Value.Of(1L))]), Errors.NoValue("x"),
            }.Select(static v => TypeRules.Literal(v).ToString()));
    }

    [Fact]
    public void A_field_comes_from_a_map_with_string_keys_and_dyn_or_an_error_pass_through()
    {
        Assert.Equal(ExprType.Int, TypeRules.Field(MapStringInt));
        Assert.Equal(ExprType.Int, TypeRules.Field(ExprType.MapOf(ExprType.Dyn, ExprType.Int)));
        Assert.Equal(ExprType.Dyn, TypeRules.Field(ExprType.Dyn));
        Assert.Equal(ExprType.Error, TypeRules.Field(ExprType.Error));
        Assert.Null(TypeRules.Field(ExprType.MapOf(ExprType.Int, ExprType.Int)));
        Assert.Null(TypeRules.Field(ExprType.Int));
    }

    [Fact]
    public void Lists_and_maps_join_their_element_types()
    {
        Assert.Equal(ListInt, TypeRules.List([ExprType.Int, ExprType.Int]));
        Assert.Equal(ExprType.ListOf(ExprType.Dyn), TypeRules.List([ExprType.Int, ExprType.String]));
        Assert.Equal(ExprType.ListOf(ExprType.Dyn), TypeRules.List([]));
        Assert.Equal(MapStringInt, TypeRules.Map([ExprType.String], [ExprType.Int]));
        Assert.Equal(
            [true, true, true, true, true, true, false, false, false],
            new[] { ExprType.Int, ExprType.Uint, ExprType.Bool, ExprType.String, ExprType.Dyn, ExprType.Error, ExprType.Double, ExprType.Bytes, ListInt }.Select(TypeRules.IsKey));
    }

    [Fact]
    public void Conditions_choices_and_equality_follow_cel()
    {
        Assert.Equal([true, true, true, false], new[] { ExprType.Bool, ExprType.Dyn, ExprType.Error, ExprType.Int }.Select(TypeRules.IsCondition));
        Assert.Equal(ExprType.Int, TypeRules.Branches(ExprType.Int, ExprType.Int));
        Assert.Equal(ExprType.ListOf(ExprType.Dyn), TypeRules.Branches(ListInt, ExprType.ListOf(ExprType.Dyn)));
        Assert.Equal(ExprType.Error, TypeRules.Branches(ExprType.Error, ExprType.Int));
        Assert.Equal(ExprType.Error, TypeRules.Branches(ExprType.Int, ExprType.Error));
        Assert.Null(TypeRules.Branches(ExprType.Int, ExprType.String));
        Assert.Equal(ExprType.Bool, TypeRules.Equality(ExprType.Int, ExprType.Dyn));
        Assert.Equal(ExprType.Bool, TypeRules.Equality(ExprType.Null, ExprType.Int));
        Assert.Equal(ExprType.Bool, TypeRules.Equality(ExprType.Int, ExprType.Null));
        Assert.Equal(ExprType.Error, TypeRules.Equality(ExprType.Error, ExprType.Int));
        Assert.Equal(ExprType.Error, TypeRules.Equality(ExprType.Int, ExprType.Error));
        Assert.Null(TypeRules.Equality(ExprType.Int, ExprType.String));
    }

    [Fact]
    public void Operators_and_builtins_resolve_by_receiver_and_argument_types()
    {
        Assert.Equal(ExprType.Int, OperatorRules.Resolve(Operators.Add, null, [ExprType.Int, ExprType.Int]));
        Assert.Equal(ExprType.String, OperatorRules.Resolve(Operators.Index, null, [ExprType.ListOf(ExprType.String), ExprType.Int]));
        Assert.Equal(ExprType.Int, OperatorRules.Resolve(Operators.Index, null, [MapStringInt, ExprType.String]));
        Assert.Equal(ExprType.Int, OperatorRules.Resolve("size", ExprType.String, []));
        Assert.Equal(ExprType.Int, OperatorRules.Resolve("size", null, [ListInt]));
        Assert.Equal(ExprType.Bool, OperatorRules.Resolve(Operators.Less, null, [ExprType.Int, ExprType.Double]));
        Assert.Null(OperatorRules.Resolve(Operators.Add, null, [ExprType.Int, ExprType.String]));
        Assert.Null(OperatorRules.Resolve("size", null, []));
        Assert.Null(OperatorRules.Resolve("contains", null, [ExprType.String, ExprType.String]));
        Assert.Null(OperatorRules.Resolve("contains", ExprType.Int, [ExprType.String]));
        Assert.Null(OperatorRules.Resolve("Fold", null, []));
        Assert.Empty(OperatorRules.Overloads("Fold"));
        Assert.All(OperatorRules.Overloads(Operators.Add), static o => Assert.Equal(Operators.Add, o.Name));
    }

    [Fact]
    public void Macros_loop_over_items_or_keys_and_give_a_bool_or_a_list()
    {
        Assert.Equal(ExprType.Int, MacroRules.Item(ListInt));
        Assert.Equal(ExprType.String, MacroRules.Item(MapStringInt));
        Assert.Equal(ExprType.Dyn, MacroRules.Item(ExprType.Dyn));
        Assert.Equal(ExprType.Error, MacroRules.Item(ExprType.Error));
        Assert.Null(MacroRules.Item(ExprType.Int));
        Assert.Equal(["bool", "bool", "bool", "list(int)", "list(string)", "list(dyn)"], new[]
        {
            MacroRules.Result("all", ExprType.Int, null), MacroRules.Result("exists", ExprType.Int, null), MacroRules.Result("exists_one", ExprType.Int, null),
            MacroRules.Result("filter", ExprType.Int, null), MacroRules.Result("map", ExprType.Int, ExprType.String), MacroRules.Result("map", ExprType.Int, null),
        }.Select(static t => t!.ToString()));
        Assert.Null(MacroRules.Result("sortBy", ExprType.Int, null));
    }

    [Fact]
    public void Two_variable_macros_bind_an_index_and_an_item_or_a_key_and_a_value()
    {
        Assert.Equal((ExprType.Int, ExprType.Int), MacroRules.Pair(ListInt));
        Assert.Equal((ExprType.String, ExprType.Int), MacroRules.Pair(MapStringInt));
        Assert.Equal((ExprType.Dyn, ExprType.Dyn), MacroRules.Pair(ExprType.Dyn));
        Assert.Equal((ExprType.Error, ExprType.Error), MacroRules.Pair(ExprType.Error));
        Assert.Null(MacroRules.Pair(ExprType.Int));
        Assert.Equal(["bool", "list(string)", "list(dyn)", "map(int, string)", "map(int, dyn)"], new[]
        {
            MacroRules.Result("existsOne", ExprType.Int, null), MacroRules.Result("transformList", ExprType.Int, ExprType.String),
            MacroRules.Result("transformList", ExprType.Int, null), MacroRules.Result("transformMap", ExprType.Int, ExprType.String),
            MacroRules.Result("transformMap", ExprType.Int, null),
        }.Select(static t => t!.ToString()));
    }

    /// <summary>The checker composes the operator rules: <c>a op b</c> over variables of every pair of types checks to what the rule resolves, or is refused when it resolves nothing.</summary>
    [Fact]
    public void The_checker_gives_what_the_operator_rules_give()
    {
        ExprType[] types = [ExprType.Int, ExprType.Uint, ExprType.Double, ExprType.String, ExprType.Bytes, ExprType.Bool, ListInt, MapStringInt];
        (string Op, string Function)[] operators =
        [
            ("+", Operators.Add), ("-", Operators.Subtract), ("*", Operators.Multiply), ("/", Operators.Divide), ("%", Operators.Remainder),
            ("<", Operators.Less), ("<=", Operators.LessOrEqual), (">", Operators.Greater), (">=", Operators.GreaterOrEqual), ("in", Operators.In),
        ];
        foreach (var (left, right, op) in from l in types from r in types from o in operators select (l, r, o))
        {
            var shape = Shape.Empty.WithVariable("a", left).WithVariable("b", right);
            var checkedType = Checker.Check(Parser.Parse($"a {op.Op} b"), shape);
            var resolved = OperatorRules.Resolve(op.Function, null, [left, right]);
            Assert.Equal(resolved ?? ExprType.Error, checkedType.Type);
            Assert.Equal(resolved is null, !checkedType.Succeeded);
        }
    }
}
