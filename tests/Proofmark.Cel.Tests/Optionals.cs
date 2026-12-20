using CsCheck;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;
using Ops = Proofmark.Values.ValueOperations;

namespace Proofmark.Cel.Tests;

/// <summary>
/// CEL's optional types, as cel-go defines them, in strict CEL: <c>a.?f</c> and <c>a[?k]</c>, optional list elements
/// (<c>[?x]</c>) and map entries (<c>{?k: v}</c>), <c>optional.of</c>, <c>optional.ofNonZeroValue</c> and
/// <c>optional.none</c>, <c>hasValue</c>, <c>value</c>, <c>or</c> and <c>orValue</c> (which work out their fallback only when
/// it is needed), and the macros <c>optMap</c> and <c>optFlatMap</c>. Selecting or indexing from an optional chains.
/// </summary>
public sealed class Optionals
{
    private static readonly IReadOnlyDictionary<string, Value> None = new Dictionary<string, Value>(StringComparer.Ordinal);

    [Theory]
    [InlineData("a.?b", "(_?._ a \"b\")")]
    [InlineData("a.?`content-type`", "(_?._ a \"content-type\")")]
    [InlineData("a [ ? 0 ]", "(_[?_] a 0)")]
    [InlineData("a.? b.c", "(. (_?._ a \"b\") c)")]
    [InlineData("[?a, b, ?c]", "[?a b ?c]")]
    [InlineData("[[?a], ?[b]]", "[[?a] ?[b]]")]
    [InlineData("{?'k': v, 'j': w}", "{?\"k\":v \"j\":w}")]
    [InlineData("optional.of(1)", "(optional.of 1)")]
    [InlineData("o.optMap(v, v + 1)", "(loop v o)")]
    [InlineData("o.optFlatMap(v, v.?a)", "(loop v o)")]
    public void Reads_optional_syntax_as_cel_go_does(string text, string tree) => Assert.Equal(tree, Scenario.Tree(text));

    [Theory]
    [InlineData("a.?b()", "PM0116 '.?b' selects an optional field and can't be called; call it as .b(), or call a function of the optional, as in .?b.orValue(x)")]
    [InlineData("has(a.?b)", "PM0402 has() takes a field selection, as in has(order.discount)")]
    [InlineData("[?]", "PM0103 expected a value after '?', but found ']'")]
    [InlineData("o.optMap(v)", "PM0401 optMap() takes a variable name and a transform, as in m.?key.optMap(v, v + 1)")]
    [InlineData("o.optMap(.v, v)", "PM0401 optMap() takes a variable name and a transform, as in m.?key.optMap(v, v + 1)")]
    [InlineData("o.optFlatMap(1, v)", "PM0401 optFlatMap() takes a variable name and a transform that gives an optional, as in m.?key.optFlatMap(v, v.?sub)")]
    public void Refuses_misused_optional_syntax_with_exact_text(string text, string diagnostic) => Scenario.Refused(text, diagnostic);

    [Fact]
    public void Refuses_a_named_argument_to_an_optional_macro_on_the_spec_surface()
        => SpecScenario.Refused("o.optMap(v, t: 1)", "PM0401 optMap() takes a variable name and a transform, as in m.?key.optMap(v, v + 1)");

    [Theory]
    [InlineData("optional.of(1)", "optional.of(1) : optional_type(int)")]
    [InlineData(".optional.of(null)", "optional.of(null) : optional_type(null_type)")]
    [InlineData("optional.none()", "optional.none() : optional_type(dyn)")]
    [InlineData("optional.of(1).value() + optional.none().orValue(2)", "3 : int")]
    [InlineData("optional.none().hasValue() || !optional.of(1).hasValue()", "false : bool")]
    [InlineData("optional.of(1).or(optional.of(1 / 0))", "optional.of(1) : optional_type(int)")]
    [InlineData("optional.of(1).orValue(1 / 0)", "1 : int")]
    [InlineData("optional.none().or(optional.of('a'))", "optional.of(\"a\") : optional_type(string)")]
    [InlineData("{'a': 1}.?a", "optional.of(1) : optional_type(int)")]
    [InlineData("{'a': 1}.?b", "optional.none() : optional_type(int)")]
    [InlineData("{'a': 1}[?'a']", "optional.of(1) : optional_type(int)")]
    [InlineData("[1][?0]", "optional.of(1) : optional_type(int)")]
    [InlineData("[1][?-1]", "optional.none() : optional_type(int)")]
    [InlineData("[1][?1]", "optional.none() : optional_type(int)")]
    [InlineData("optional.of({'a': {'b': 1}}).a.b", "optional.of(1) : optional_type(int)")]
    [InlineData("optional.of({'a': {}}).a.b", "optional.none() : optional_type(dyn)")]
    [InlineData("optional.none().a[0]", "optional.none() : optional_type(dyn)")]
    [InlineData("optional.of([[1]])[0][?0]", "optional.of(1) : optional_type(int)")]
    [InlineData("optional.of({'a': 1}).?a", "optional.of(1) : optional_type(int)")]
    [InlineData("optional.none().?a", "optional.none() : optional_type(dyn)")]
    [InlineData("optional.of({1: 'a'})[1]", "optional.of(\"a\") : optional_type(string)")]
    [InlineData("has(optional.of({'a': 1}).a) && !has(optional.none().a)", "true : bool")]
    [InlineData("[?optional.of(1), 2, ?optional.none()]", "[1, 2] : list(int)")]
    [InlineData("{?'a': optional.of(1), 'b': 2, ?'c': optional.none()}", "{\"a\": 1, \"b\": 2} : map(string, int)")]
    [InlineData("[optional.none(), optional.of(1)]", "[optional.none(), optional.of(1)] : list(optional_type(int))")]
    [InlineData("[optional.of(1), null]", "[optional.of(1), null] : list(optional_type(int))")]
    [InlineData("[null, optional.of(1)][1]", "optional.of(1) : optional_type(int)")]
    [InlineData("true ? optional.of(dyn(1)) : optional.none()", "optional.of(1) : optional_type(dyn)")]
    [InlineData("optional.of(1) == optional.of(1.0 - 0.0 == 1.0 ? 1 : 2)", "true : bool")]
    [InlineData("optional.none() != optional.of(1) && optional.of(1) != optional.none()", "true : bool")]
    [InlineData("type(optional.of(1)) == optional_type", "true : bool")]
    [InlineData("optional.of(2).optMap(v, v * 2)", "optional.of(4) : optional_type(int)")]
    [InlineData("optional.none().optMap(v, v).orValue('none')", "\"none\" : string")]
    [InlineData("{'a': {'b': 1}}.?a.optFlatMap(v, v.?b)", "optional.of(1) : optional_type(int)")]
    [InlineData("{'a': {}}.?a.optFlatMap(v, v.?b)", "optional.none() : optional_type(dyn)")]
    [InlineData("dyn(optional.of('a')).orValue(1)", "\"a\" : dyn")]
    [InlineData("optional.of(1).or(dyn(optional.of('a')))", "optional.of(1) : optional_type(dyn)")]
    [InlineData("dyn(optional.of(1)).optFlatMap(v, v)", "1 : dyn")]
    [InlineData("[] + [1]", "[1] : list(int)")]
    [InlineData("type([]) == list && {} == {}", "true : bool")]
    public void Optionals_give_cel_values_and_types(string text, string outcome)
    {
        var parsed = Parser.Parse(text);
        var check = Checker.Check(parsed, Shape.Empty);
        Assert.True(check.Succeeded, string.Join("\n", check.Diagnostics));
        Assert.Equal(outcome, $"{Evaluator.Evaluate(parsed.Expression!, None)} : {check.Type}");
    }

    [Theory]
    [InlineData("null", "optional.none()")]
    [InlineData("false", "optional.none()")]
    [InlineData("true", "optional.of(true)")]
    [InlineData("0", "optional.none()")]
    [InlineData("1", "optional.of(1)")]
    [InlineData("0u", "optional.none()")]
    [InlineData("1u", "optional.of(1u)")]
    [InlineData("-0.0", "optional.none()")]
    [InlineData("0.5", "optional.of(0.5)")]
    [InlineData("''", "optional.none()")]
    [InlineData("'a'", "optional.of(\"a\")")]
    [InlineData("b''", "optional.none()")]
    [InlineData("b'a'", "optional.of(b\"a\")")]
    [InlineData("[]", "optional.none()")]
    [InlineData("[0]", "optional.of([0])")]
    [InlineData("{}", "optional.none()")]
    [InlineData("{0: 0}", "optional.of({0: 0})")]
    [InlineData("duration('0s')", "optional.none()")]
    [InlineData("duration('1s')", "optional.of(duration(\"1s\"))")]
    [InlineData("timestamp(0)", "optional.none()")]
    [InlineData("timestamp(1)", "optional.of(timestamp(\"1970-01-01T00:00:01Z\"))")]
    [InlineData("int", "optional.of(int)")]
    [InlineData("optional.none()", "optional.of(optional.none())")]
    [InlineData("1 / 0", "error(PM0302 1 / 0 divides by zero)")]
    public void Of_non_zero_value_drops_each_kinds_zero_value(string value, string outcome)
        => Assert.Equal(outcome, Scenario.Runs($"optional.ofNonZeroValue({value})").ToString());

    [Theory]
    [InlineData("[?1]", "PM0216 '?' marks an optional element, so it needs an optional, but this one is an int; drop the '?', or write optional.of(x)")]
    [InlineData("{?'a': 'b'}", "PM0216 '?' marks an optional element, so it needs an optional, but this one is a string; drop the '?', or write optional.of(x)")]
    [InlineData("[1].optMap(x, x)", "PM0217 optMap() works on an optional, but got a list of ints")]
    [InlineData("[1].optFlatMap(x, y)", "PM0217 optFlatMap() works on an optional, but got a list of ints\nPM0201 'y' isn't declared; nothing is declared here")]
    [InlineData("optional.of(1).optFlatMap(x, x)", "PM0218 optFlatMap() needs a transform that gives an optional, but it gives an int; use optMap() for a plain value")]
    [InlineData("optional.of(1).optMap(x, y)", "PM0201 'y' isn't declared; nothing is declared here")]
    [InlineData("optional.of(y).optMap(x, x)", "PM0201 'y' isn't declared; nothing is declared here")]
    [InlineData("(1).?a", "PM0206 '.?a' needs a map, but got an int")]
    [InlineData("optional.of(1).?a", "PM0206 '.?a' needs a map, but got an optional")]
    [InlineData("optional.of(1).a", "PM0206 '.a' needs a map, but got an optional")]
    [InlineData("y.?a", "PM0201 'y' isn't declared; nothing is declared here")]
    [InlineData("[1][?'a']", "PM0207 a list index must be an int, but it is a string")]
    [InlineData("[optional.of(1)] + 1", "PM0202 '+' can't add a list of optionals and an int")]
    [InlineData("optional.of(1).or(1)", "PM0204 or() on an optional can't take an int; it takes an optional")]
    [InlineData("optional.of()", "PM0204 optional.of() can't take nothing; it takes a value")]
    [InlineData("optional.foo()", "PM0201 'optional' isn't declared; nothing is declared here")]
    public void Misused_optionals_are_rejected_with_exact_text(string text, string diagnostic) => Scenario.Rejected(text, diagnostic);

    [Theory]
    [InlineData("optional.none().value()", "error(PM0319 optional.none() has no value; test it with hasValue(), or give a default with orValue())")]
    [InlineData("(1).hasValue()", "error(PM0305 hasValue() needs an optional, but got an int)")]
    [InlineData("(1 / 0).value()", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1).or(optional.none())", "error(PM0305 or() needs an optional, but got an int)")]
    [InlineData("optional.none().or(1)", "error(PM0305 or() needs an optional, but got an int)")]
    [InlineData("optional.none().or(1 / 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1).orValue(2)", "error(PM0305 orValue() needs an optional, but got an int)")]
    [InlineData("or(1)", "error(PM0313 there is no function 'or')")]
    [InlineData("optional.none().orValue()", "error(PM0313 there is no function 'orValue')")]
    [InlineData("[?1]", "error(PM0305 '?' needs an optional, but got an int)")]
    [InlineData("{?'a': 1}", "error(PM0305 '?' needs an optional, but got an int)")]
    [InlineData("(1).optMap(x, x)", "error(PM0305 optMap() needs an optional, but got an int)")]
    [InlineData("(1 / 0).optMap(x, x)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("optional.of(1).optMap(x, x / 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1).?a", "error(PM0316 '.?a' needs a map, but got an int)")]
    [InlineData("(1 / 0).?a", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("optional.of(null).a", "error(PM0316 '.a' needs a map, but got null)")]
    [InlineData("optional.of(0).?a", "error(PM0316 '.?a' needs a map, but got an int)")]
    [InlineData("(1)[?0]", "error(PM0305 '[?]' needs a list or a map, but got an int)")]
    [InlineData("[1][?0.5]", "error(PM0315 a list index must be a whole number, but it was 0.5)")]
    [InlineData("[1][?(1 / 0)]", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("optional.of(1 / 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("optional.of(1) + 1", "error(PM0305 '+' can't add an optional and an int)")]
    [InlineData("optional.of(1) == 1", "false")]
    public void Optionals_fail_at_run_time_with_exact_text(string text, string outcome) => Assert.Equal(outcome, Scenario.Runs(text).ToString());

    [Fact]
    public void A_named_fallback_is_no_optional_call()
        => Assert.Equal("error(PM0313 there is no function 'or')", SpecScenario.Runs("optional.none().or(a: optional.none())").ToString());

    [Fact]
    public void Optional_values_compare_by_content()
    {
        var one = Value.OptionalOf(Value.Of(1L));
        var none = Value.OptionalNone;
        Assert.Equal(ValueKind.Optional, none.Kind);
        Assert.True(none.Equals(Value.OptionalNone));
        Assert.False(none.Equals(one));
        Assert.Equal(one, Value.OptionalOf(Value.Of(1L)));
        Assert.Equal(one.GetHashCode(), Value.OptionalOf(Value.Of(1L)).GetHashCode());
        Assert.NotEqual(one, Value.OptionalNone);
        Assert.NotEqual(Value.OptionalNone, one);
        Assert.NotEqual<Value>(one, Value.Of(1L));
        Assert.NotEqual(Value.OptionalNone.GetHashCode(), one.GetHashCode());
        Assert.Equal("optional.of(null)", Value.OptionalOf(null!).ToString());
        Assert.False(Value.OptionalNone.HasValue);
        Assert.Null(Value.OptionalNone.Inner);
        Assert.Equal(Value.Of(1L), ((OptionalValue)one).Inner);
        Assert.Equal(Value.Error("PM0302", "x"), Value.OptionalOf(Value.Error("PM0302", "x")));
        Assert.Equal(Value.True, Ops.Equal(one, Value.OptionalOf(Value.Of(1.0))));
        Assert.Equal(Value.False, Ops.Equal(one, Value.OptionalNone));
        Assert.Equal(Value.False, Ops.Equal(Value.OptionalNone, one));
        Assert.Equal(Value.True, Ops.Equal(Value.OptionalNone, Value.OptionalNone));
        Assert.Equal(Value.False, Ops.Equal(Value.OptionalOf(Value.Of(double.NaN)), Value.OptionalOf(Value.Of(double.NaN))));
    }

    [Fact]
    public void The_value_operations_on_optionals_are_callable_directly()
    {
        var map = Value.Map([new(Value.Of("a"), Value.Of(1L))]);
        static Value Boom() => throw new InvalidOperationException("worked out a fallback that wasn't needed");
        Assert.Equal("optional.of(1)", Ops.OptionalSelect(map, "a").ToString());
        Assert.Equal("optional.none()", Ops.OptionalSelect(Value.OptionalOf(map), "b").ToString());
        Assert.Equal("optional.of(1)", Ops.OptionalIndex(Value.OptionalOf(map), Value.Of("a")).ToString());
        Assert.Equal("optional.none()", Ops.OptionalIndex(Value.OptionalNone, Value.Of(0L)).ToString());
        Assert.Equal(Value.True, Ops.HasValue(Value.OptionalOf(map)));
        Assert.Equal(map, Ops.ValueOf(Value.OptionalOf(map)));
        Assert.Equal(Value.OptionalOf(map), Ops.Or(Value.OptionalOf(map), Boom));
        Assert.Equal(Value.OptionalOf(Value.Of(2L)), Ops.Or(Value.OptionalNone, () => Value.OptionalOf(Value.Of(2L))));
        Assert.Equal("error(PM0305 or() needs an optional, but got an int)", Ops.Or(Value.OptionalNone, () => Value.Of(1L)).ToString());
        Assert.Equal(Value.Error("x", "y"), Ops.Or(Value.Error("x", "y"), Boom));
        Assert.Equal("error(PM0305 or() needs an optional, but got an int)", Ops.Or(Value.Of(1L), Boom).ToString());
        Assert.Equal(map, Ops.OrValue(Value.OptionalOf(map), Boom));
        Assert.Equal(Value.Of(2L), Ops.OrValue(Value.OptionalNone, () => Value.Of(2L)));
        Assert.Equal(Value.Error("x", "y"), Ops.OrValue(Value.Error("x", "y"), Boom));
        Assert.Equal("error(PM0305 orValue() needs an optional, but got an int)", Ops.OrValue(Value.Of(1L), Boom).ToString());
        Assert.Equal(Value.OptionalNone, Ops.OfNonZeroValue(Value.Of(string.Empty)));
        Assert.Equal(Value.OptionalNone, Ops.Select(Value.OptionalNone, "a"));
        Assert.Equal(Value.False, Ops.Has(Value.OptionalNone, "a"));
        Assert.Equal(Value.OptionalNone, Ops.Index(Value.OptionalNone, Value.Of(0L)));
        Assert.Equal(Value.Type("optional_type"), Ops.TypeOf(Value.OptionalNone));
    }

    [Fact]
    public void The_type_rules_for_optionals_compose_without_a_shape()
    {
        var optionalInt = ExprType.OptionalOf(ExprType.Int);
        Assert.Equal(TypeKind.Optional, optionalInt.Kind);
        Assert.Equal("optional_type(list(int))", ExprType.OptionalOf(ExprType.ListOf(ExprType.Int)).ToString());
        Assert.Equal("optional_type(dyn)", ExprType.OptionalOf(null!).ToString());
        Assert.Equal(optionalInt, TypeRules.OptionalField(ExprType.MapOf(ExprType.String, ExprType.Int)));
        Assert.Equal(optionalInt, TypeRules.OptionalField(ExprType.OptionalOf(ExprType.MapOf(ExprType.String, ExprType.Int))));
        Assert.Equal(ExprType.OptionalOf(ExprType.Dyn), TypeRules.OptionalField(ExprType.Dyn));
        Assert.Equal(ExprType.Error, TypeRules.OptionalField(ExprType.Error));
        Assert.Null(TypeRules.OptionalField(ExprType.Int));
        Assert.Equal(ExprType.Int, TypeRules.Unwrapped(optionalInt));
        Assert.Equal(ExprType.Dyn, TypeRules.Unwrapped(ExprType.Dyn));
        Assert.Null(TypeRules.Unwrapped(ExprType.Int));
        Assert.Equal(optionalInt, TypeRules.Literal(Value.OptionalOf(Value.Of(1L))));
        Assert.Equal(ExprType.OptionalOf(ExprType.Dyn), TypeRules.Literal(Value.OptionalNone));
        Assert.Equal(optionalInt, MacroRules.Result("optMap", ExprType.String, ExprType.Int));
        Assert.Equal(ExprType.OptionalOf(ExprType.Dyn), MacroRules.Result("optMap", ExprType.String, null));
        Assert.Equal(optionalInt, MacroRules.Result("optFlatMap", ExprType.String, optionalInt));
        Assert.Equal(ExprType.OptionalOf(ExprType.Dyn), MacroRules.Result("optFlatMap", ExprType.String, null));

        // What optional.none() holds is open while the checker works, and settled to dyn for anyone asking the rules.
        Assert.Equal(ExprType.OptionalOf(ExprType.Dyn), OperatorRules.Resolve("optional.none", null, []));
        Assert.Equal(ExprType.OptionalOf(ExprType.ParameterOf("A")), Assert.Single(Builtins.Of("optional.none")).Result);
        Assert.Equal(ExprType.Int, OperatorRules.Resolve("orValue", ExprType.OptionalOf(ExprType.Int), [ExprType.Int]));
        Assert.Equal(ExprType.Dyn, OperatorRules.Resolve("orValue", ExprType.Dyn, [ExprType.Int]));
        Assert.Equal(ExprType.ListOf(ExprType.Dyn), OperatorRules.Resolve(Operators.Add, null, [ExprType.ListOf(ExprType.Int), ExprType.Dyn]));
        Assert.Equal(ExprType.Int, Types.Join(ExprType.Open, ExprType.Int));
        Assert.Equal(ExprType.Int, Types.Join(ExprType.Int, ExprType.Open));
        Assert.Equal(ExprType.Dyn, Types.Join(ExprType.Dyn, ExprType.Open));
        Assert.Equal(optionalInt, Types.Join(ExprType.OptionalOf(ExprType.Dyn), optionalInt));
        Assert.Equal(ExprType.TypeOf(ExprType.Int), Types.Join(ExprType.TypeOf(ExprType.Dyn), ExprType.TypeOf(ExprType.Int)));
        Assert.Equal(ExprType.Dyn, Types.Join(optionalInt, ExprType.Int));
        Assert.Equal(ExprType.Int, Types.Unify(ExprType.Open, ExprType.Int));
        Assert.Equal(ExprType.Dyn, Types.Settled(ExprType.Open));
        Assert.Equal(ExprType.TypeOf(ExprType.Dyn), Types.Settled(ExprType.TypeOf(ExprType.Open)));
    }

    /// <summary>The types a literal's elements join over: scalars, null, dyn, the open type and an error, nested in lists, maps, optionals and type values.</summary>
    private static readonly Gen<ExprType> JoinedTypes = Gen.Recursive<ExprType>((depth, type) =>
    {
        var leaf = Gen.OneOf(new[] { ExprType.Int, ExprType.String, ExprType.Null, ExprType.Dyn, ExprType.Open, ExprType.Error }.Select(Gen.Const).ToArray());
        return depth > 3 ? leaf : Gen.OneOf(
            leaf,
            type.Select(ExprType.ListOf),
            Gen.Select(type, type, ExprType.MapOf),
            type.Select(ExprType.OptionalOf),
            type.Select(ExprType.TypeOf));
    });

    [Fact]
    public void Unify_is_commutative_and_associative_with_optionals_null_and_the_open_type() => Gen.Select(JoinedTypes, JoinedTypes, JoinedTypes).Sample(
        static (a, b, c) =>
        {
            Assert.Equal(Types.Unify(a, b), Types.Unify(b, a));
            Assert.Equal(Types.Unify(Types.Unify(a, b), c), Types.Unify(a, Types.Unify(b, c)));
        },
        iter: 2000);

    [Fact]
    public void Optional_elements_and_entries_are_part_of_the_tree()
    {
        var a = new IdentifierExpr("a");
        var list = new ListExpr([a, a], optionalIndices: [1, 1, 5, -1]);
        Assert.Equal(1, Assert.Single(list.OptionalIndices));
        Assert.True(list.IsOptional(1));
        Assert.False(list.IsOptional(0));
        Assert.Empty(new ListExpr([a], optionalIndices: []).OptionalIndices);
        Assert.NotEqual<Expr>(list, new ListExpr([a, a]));
        Assert.NotEqual<Expr>(new ListExpr([a, a]), list);
        Assert.NotEqual<Expr>(list, new ListExpr([a, a], optionalIndices: [0]));
        Assert.False(list.IsOptional(-1));
        Assert.False(list.IsOptional(2));
        Assert.NotEqual<Expr>(list, new ListExpr([a, new IdentifierExpr("b")], optionalIndices: [1]));
        Assert.Equal<Expr>(list, new ListExpr([a, a], optionalIndices: [1]));
        var entry = new MapEntry(a, a) { IsOptional = true };
        Assert.True(entry.IsOptional);
        Assert.NotEqual<Expr>(new MapExpr([entry]), new MapExpr([new MapEntry(a, a)]));
        Assert.Equal("_?._ _[?_]", $"{Operators.OptionalSelect} {Operators.OptionalIndex}");
    }

    [Fact]
    public void Odd_optional_trees_built_in_code_still_print_check_and_run()
    {
        var a = new IdentifierExpr("a");
        var one = new ConstantExpr(Value.Of(1L));
        var select = new CallExpr(null, Operators.OptionalSelect, [a, one]);
        Assert.Equal("_?._(a, 1)", Printer.Print(select));
        Assert.Equal("_?._(a, 1, 1)", Printer.Print(new CallExpr(null, Operators.OptionalSelect, [a, one, one])));
        Assert.Equal("a._?._(1, 1)", Printer.Print(new CallExpr(a, Operators.OptionalSelect, [one, one])));
        Assert.Equal("_[?_](a)", Printer.Print(new CallExpr(null, Operators.OptionalIndex, [a])));
        Assert.Equal("optional.of(1)", Printer.Print(new ConstantExpr(Value.OptionalOf(Value.Of(1L)))));
        var shape = Shape.Empty.WithVariable("a", ExprType.MapOf(ExprType.String, ExprType.Int));
        Assert.Equal("PM0203 there is no function '_?._'", Checker.Check(select, new Source("x"), shape).Diagnostics[0].ToString());
        Assert.Equal("PM0203 there is no function '_?._'", Checker.Check(new CallExpr(null, Operators.OptionalSelect, [a, one, one]), new Source("x"), shape).Diagnostics[0].ToString());
        Assert.Equal(
            "PM0203 a map has no function '_?._'",
            Checker.Check(new CallExpr(a, Operators.OptionalSelect, [new ConstantExpr(Value.Of("b")), one]), new Source("x"), shape).Diagnostics[0].ToString());
        var bindings = new Dictionary<string, Value>(StringComparer.Ordinal) { ["a"] = Value.Map([]) };
        Assert.Equal("error(PM0313 there is no function '_?._')", Evaluator.Evaluate(select, bindings).ToString());
        Assert.Equal("optional.of(1) : optional_type(int)", $"{Evaluator.Evaluate(new ConstantExpr(Value.OptionalOf(Value.Of(1L))), bindings)} : {Checker.Check(new ConstantExpr(Value.OptionalOf(Value.Of(1L))), new Source("x"), shape).Type}");
    }
}
