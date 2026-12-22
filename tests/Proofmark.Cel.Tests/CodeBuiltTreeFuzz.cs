using CsCheck;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

public sealed class CodeBuiltTreeFuzz
{
    private static readonly string[] Names = ["", "x", "y", "@r", "p", "size"];

    private static readonly string[] Fields = ["x", "y", "p", "size", "a-b"];

    private static readonly string[] Functions =
    [
        "", "f", "size", "any", "all", "exists", "exists_one", "filter", "map", "sum",
        Operators.Add, Operators.Subtract, Operators.Multiply, Operators.Divide, Operators.Remainder, Operators.Negate,
        Operators.Not, Operators.Equal, Operators.NotEqual, Operators.Less, Operators.LessOrEqual, Operators.Greater,
        Operators.GreaterOrEqual, Operators.And, Operators.Or, Operators.Conditional, Operators.Index, Operators.In,
        Operators.NotStrictlyFalse,
    ];

    private static readonly Gen<Value> Literals = Gen.OneOf(
        Gen.Const(Value.Null),
        Gen.Bool.Select(Value.Of),
        Gen.Long.Select(Value.Of),
        Gen.ULong.Select(Value.Of),
        Gen.Double.Where(static d => !double.IsNaN(d) && !double.IsInfinity(d)).Select(Value.Of),
        Gen.String.Select(Value.Of),
        Gen.Byte.Array[0, 4].Select(static b => Value.OfBytes(b)),
        Gen.Const<Value>(Value.Error("PM0302", "1 / 0 divides by zero")));

    private static readonly Gen<string> AnyName = Gen.OneOf(Names.Select(Gen.Const).ToArray());

    private static readonly Gen<string> AnyField = Gen.OneOf(Fields.Select(Gen.Const).ToArray());

    private static readonly Gen<string> AnyFunction = Gen.OneOf(Functions.Select(Gen.Const).ToArray());

    private static readonly Gen<Expr> Trees = Gen.Recursive<Expr>((depth, tree) =>
    {
        var leaf = Gen.OneOf<Expr>(
            Literals.Select(static value => (Expr)new ConstantExpr(value)),
            AnyName.Select(static name => (Expr)new IdentifierExpr(name)));
        if (depth > 3)
        {
            return leaf;
        }

        var call = Gen.Select(AnyFunction, tree.Array[0, 3], AnyName.Array[0, 3], static (function, args, names) =>
            (Expr)new CallExpr(null, function, args, names: names));
        var receiver = Gen.Select(tree, AnyFunction, tree.Array[0, 2], static (target, function, args) =>
            (Expr)new CallExpr(target, function, args));
        var select = Gen.Select(tree, AnyField, Gen.Bool, static (operand, field, test) =>
            (Expr)new SelectExpr(operand, field, test));
        var list = tree.Array[0, 3].Select(static items => (Expr)new ListExpr(items));
        var map = tree.Array[0, 2].Select(static items => (Expr)new MapExpr(items.Select(static item => new MapEntry(item, item)).ToArray()));
        var lambda = Gen.Select(AnyName.Array[0, 2].Select(static names => names.Distinct(StringComparer.Ordinal).ToArray()), tree,
            static (parameters, body) => (Expr)new LambdaExpr(parameters, body));
        var comprehension = Gen.Select(AnyFunction, tree, Gen.Int[0, 3], AnyName, static (macro, range, argCount, variable) =>
            (Expr)new ComprehensionExpr(
                variable,
                range,
                "@r",
                new ConstantExpr(Value.Of(0L)),
                new ConstantExpr(Value.True),
                new IdentifierExpr("@r"),
                new IdentifierExpr("@r"),
                new CallExpr(null, macro, Enumerable.Repeat<Expr>(new IdentifierExpr("@r"), argCount).ToArray())));
        return Gen.OneOf(leaf, call, receiver, select, list, map, lambda, comprehension);
    });

    [Fact]
    public void Arbitrary_code_built_trees_never_throw_in_print_check_evaluate_or_hash()
    {
        var shape = Shape.Empty
            .WithVariable("x", ExprType.Int)
            .WithVariable("y", ExprType.String)
            .WithFunction(new FunctionOverload("f", null, [ExprType.Int], ExprType.Int))
            .WithFunction(new FunctionOverload("sum", null, [ExprType.ListOf(ExprType.Int)], ExprType.Int));
        var bindings = new Dictionary<string, Value>(StringComparer.Ordinal)
        {
            ["x"] = Value.Of(1L),
            ["y"] = Value.Of("s"),
        };
        Trees.Sample(
            tree =>
            {
                var printed = Printer.Print(tree);
                Assert.NotNull(printed);
                _ = tree.GetHashCode();
                _ = Checker.Check(tree, new Source(printed), shape);
                var value = Evaluator.Evaluate(tree, bindings, 2_000);
                Assert.NotNull(value);
                _ = value.ToString();
                _ = Quoting.Bounded(value);
            },
            iter: 5000);
    }
}
