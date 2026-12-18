using Proofmark.Expressions;
using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Regression.Tests.Surface;

/// <summary>
/// The kinds a host switches on, each named where it is produced: every token kind from the lexer, every node kind from
/// the parser, every type kind from ExprType, and every step keyword type from the Gherkin parser. The suites compare
/// printed trees, so the public API gate found these enum members and Kind properties unbound.
/// </summary>
public sealed class ExpressionSurface
{
    public static TheoryData<string, TokenKind> Tokens => new()
    {
        { "&&", TokenKind.AndAnd }, { "||", TokenKind.OrOr }, { "!", TokenKind.Bang }, { "!=", TokenKind.BangEqual },
        { "==", TokenKind.EqualEqual }, { "=", TokenKind.Assign }, { "=>", TokenKind.Arrow }, { "<", TokenKind.Less },
        { "<=", TokenKind.LessEqual }, { ">", TokenKind.Greater }, { ">=", TokenKind.GreaterEqual }, { "+", TokenKind.Plus },
        { "-", TokenKind.Minus }, { "*", TokenKind.Star }, { "/", TokenKind.Slash }, { "%", TokenKind.Percent },
        { "?", TokenKind.Question }, { ":", TokenKind.Colon }, { ",", TokenKind.Comma }, { ".", TokenKind.Dot },
        { "(", TokenKind.OpenParen }, { ")", TokenKind.CloseParen }, { "[", TokenKind.OpenBracket }, { "]", TokenKind.CloseBracket },
        { "{", TokenKind.OpenBrace }, { "}", TokenKind.CloseBrace }, { "#", TokenKind.Unknown },
    };

    [Theory]
    [MemberData(nameof(Tokens))]
    public void Each_punctuator_lexes_to_its_token_kind(string text, TokenKind kind)
    {
        var token = Lexer.Tokenize(new Source(text)).Tokens[0];

        Assert.Equal((kind, text), (token.Kind, token.Text));
    }

    [Fact]
    public void Each_node_reports_its_kind()
    {
        var call = Assert.IsType<CallExpr>(Parse("f(x, [1], {'k': 1}, a.b, y => y, [1].all(z, z > 0))"));
        var identifier = Assert.IsType<IdentifierExpr>(call.Arguments[0]);
        var list = Assert.IsType<ListExpr>(call.Arguments[1]);
        var constant = Assert.IsType<ConstantExpr>(list.Elements[0]);
        var map = Assert.IsType<MapExpr>(call.Arguments[2]);
        var select = Assert.IsType<SelectExpr>(call.Arguments[3]);
        var lambda = Assert.IsType<LambdaExpr>(call.Arguments[4]);
        var comprehension = Assert.IsType<ComprehensionExpr>(call.Arguments[5]);

        Assert.Equal(
            [ExprKind.Call, ExprKind.Identifier, ExprKind.List, ExprKind.Constant, ExprKind.Map, ExprKind.Select, ExprKind.Lambda, ExprKind.Comprehension],
            [call.Kind, identifier.Kind, list.Kind, constant.Kind, map.Kind, select.Kind, lambda.Kind, comprehension.Kind]);
    }

    public static TheoryData<string, Func<ExprType>, TypeKind, int> Types => new()
    {
        { "dyn", static () => ExprType.Dyn, TypeKind.Dyn, 0 },
        { "null_type", static () => ExprType.Null, TypeKind.Null, 0 },
        { "bool", static () => ExprType.Bool, TypeKind.Bool, 0 },
        { "int", static () => ExprType.Int, TypeKind.Int, 0 },
        { "uint", static () => ExprType.Uint, TypeKind.Uint, 0 },
        { "double", static () => ExprType.Double, TypeKind.Double, 0 },
        { "string", static () => ExprType.String, TypeKind.String, 0 },
        { "bytes", static () => ExprType.Bytes, TypeKind.Bytes, 0 },
        { "list(int)", static () => ExprType.ListOf(ExprType.Int), TypeKind.List, 1 },
        { "map(string, int)", static () => ExprType.MapOf(ExprType.String, ExprType.Int), TypeKind.Map, 2 },
        { "(int) -> bool", static () => ExprType.FunctionOf(ExprType.Bool, ExprType.Int), TypeKind.Function, 2 },
        { "T", static () => ExprType.ParameterOf("T"), TypeKind.Parameter, 0 },
        { "error", static () => ExprType.Error, TypeKind.Error, 0 },
    };

    [Theory]
    [MemberData(nameof(Types))]
    public void Each_type_reports_its_kind_and_arguments_and_only_a_parameter_has_a_name(string text, Func<ExprType> type, TypeKind kind, int arguments)
    {
        var made = type();

        Assert.Equal((text, kind, arguments, kind == TypeKind.Parameter ? "T" : ""), (made.ToString(), made.Kind, made.Arguments.Count, made.Name));
    }

    [Fact]
    public void A_shape_built_with_Shape_and_one_a_host_writes_read_and_check_alike()
    {
        var overload = new FunctionOverload("double", ExprType.Int, [], ExprType.Int);
        var built = Shape.Empty.WithVariable("x", ExprType.Int).WithFunction(overload);

        Assert.Equal(["x"], built.VariableNames);
        Assert.Equal("int int", Read(built) + " " + Read(new HostShape(overload)));
    }

    /// <summary>The checker sees a shape only as an IShape: this reads one as it does, then checks <c>x.double() + 1</c>.</summary>
    private static string Read(IShape shape)
    {
        var found = Assert.Single(shape.Functions("double"));
        Assert.Equal((ExprType.Int, "x"), (shape.Variable("x"), Assert.Single(shape.VariableNames)));
        Assert.Null(shape.Variable("y"));
        Assert.Empty(shape.Functions("triple"));
        Assert.Equal(("double", ExprType.Int, 0, ExprType.Int), (found.Name, found.Receiver, found.Parameters.Count, found.Result));

        var source = new Source("x.double() + 1");
        var checkedType = Checker.Check(Parser.Parse(source).Expression!, source, shape);
        Assert.Empty(checkedType.Diagnostics);
        return checkedType.Type.ToString();
    }

    /// <summary>A host's own shape: one variable, x, and the overloads it is given.</summary>
    private sealed class HostShape(FunctionOverload overload) : IShape
    {
        public IEnumerable<string> VariableNames => ["x"];

        public ExprType? Variable(string name) => name == "x" ? ExprType.Int : null;

        public IReadOnlyList<FunctionOverload> Functions(string name) => name == overload.Name ? [overload] : [];
    }

    [Fact]
    public void A_source_keeps_its_text_and_start_and_a_parse_keeps_its_source()
    {
        var source = new Source("1 + ", 3, 5);
        var result = Parser.Parse(source);

        Assert.Equal(("1 + ", 3, 5), (source.Text, source.Line, source.Column));
        Assert.Same(source, result.Source);
    }

    [Fact]
    public void Each_step_keyword_has_its_keyword_type()
    {
        var feature = GherkinParser.Parse("Feature: f\n  Scenario: s\n    Given a\n    When b\n    Then c\n    And d\n    * e\n", TestContext.Current.CancellationToken).Document.Feature;
        Assert.NotNull(feature);
        IFeatureChild child = Assert.Single(feature.Children);
        var scenario = Assert.IsType<Scenario>(child);

        Assert.Equal(new Proofmark.Expressions.Position(2, 3), child.Location);
        Assert.Equal(
            [StepKeywordType.Context, StepKeywordType.Action, StepKeywordType.Outcome, StepKeywordType.Conjunction, StepKeywordType.Unknown],
            scenario.Steps.Select(static s => s.KeywordType));
    }

    private static Expr Parse(string text) => Proofmark.Scenarios.SpecParser.Parse(new Source(text)).Expression!;
}
