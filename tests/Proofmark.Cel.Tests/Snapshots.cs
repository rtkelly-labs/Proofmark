using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>Values copy collections at their boundary, so a caller cannot change them after construction.</summary>
public sealed class Snapshots
{
    [Fact]
    public void Function_overloads_and_shapes_copy_their_collection_arguments()
    {
        var parameters = new List<ExprType> { ExprType.Int };
        var names = new List<string> { "count" };
        var overload = new FunctionOverload("f", null, parameters, ExprType.Bool) { ParameterNames = names };
        parameters.Clear();
        names.Clear();

        Assert.Equal([ExprType.Int], overload.Parameters);
        Assert.Equal(["count"], overload.ParameterNames);

        var shape = Shape.Empty.WithFunction(overload);
        var added = shape.WithFunction(new FunctionOverload("f", null, [ExprType.String], ExprType.String));
        Assert.Single(shape.Functions("f"));
        Assert.Equal(2, added.Functions("f").Count);
        Assert.True(shape.Functions("f") is ICollection<FunctionOverload> { IsReadOnly: true });
        Assert.True(OperatorRules.Overloads("size") is ICollection<FunctionOverload> { IsReadOnly: true });
    }

    [Fact]
    public void Function_overload_with_expressions_copy_replacement_collections()
    {
        var overload = new FunctionOverload("f", null, [ExprType.Int], ExprType.Bool);
        var parameters = new List<ExprType> { ExprType.String };
        var names = new List<string> { "text" };
        var replaced = overload with { Parameters = parameters, ParameterNames = names };
        parameters.Clear();
        names.Clear();

        Assert.Equal([ExprType.String], replaced.Parameters);
        Assert.Equal(["text"], replaced.ParameterNames);
        Assert.Equal([ExprType.Int], overload.Parameters);
    }

    [Fact]
    public void Lex_parse_check_and_type_results_are_read_only_snapshots()
    {
        var lexed = Lexer.Tokenize(new Source("?"));
        var parsed = Parser.Parse("1 +");
        var checkedResult = Checker.Check(Parser.Parse("1"), Shape.Empty);
        var function = ExprType.FunctionOf(ExprType.Int, ExprType.String);

        Assert.True(lexed.Tokens is ICollection<Token> { IsReadOnly: true });
        Assert.True(lexed.Diagnostics is ICollection<Diagnostic> { IsReadOnly: true });
        Assert.True(parsed.Diagnostics is ICollection<Diagnostic> { IsReadOnly: true });
        Assert.True(checkedResult.Diagnostics is ICollection<Diagnostic> { IsReadOnly: true });
        Assert.True(function.Arguments is ICollection<ExprType> { IsReadOnly: true });
        Assert.Equal([ExprType.String, ExprType.Int], function.Arguments);
    }

    [Fact]
    public void Bytes_and_lists_copy_the_callers_items()
    {
        var bytes = new List<byte> { 1, 2 };
        var value = Value.OfBytes(bytes);
        bytes.Add(3);

        var bytesValue = Assert.IsType<BytesValue>(value);
        Assert.Equal([1, 2], bytesValue.Bytes);
        Assert.True(bytesValue.Bytes is ICollection<byte> { IsReadOnly: true });
        Assert.Same(Value.Null, Value.OfBytes(null));
    }
}
