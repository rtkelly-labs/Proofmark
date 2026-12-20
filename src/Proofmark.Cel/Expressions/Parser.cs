using System.Globalization;
using Proofmark.Values;

namespace Proofmark.Expressions;

/// <summary>
/// The result of <see cref="Parser"/>. Use <c>Expression</c> when parsing succeeds, or inspect <c>Diagnostics</c> when it fails.
/// </summary>
public sealed class ParseResult
{
    internal ParseResult(Source source, Expr? expression, IReadOnlyList<Diagnostic> diagnostics)
    {
        Source = source;
        Expression = expression;
        Diagnostics = Frozen.Copy(diagnostics);
    }

    /// <summary>The text parsed.</summary>
    public Source Source { get; }

    /// <summary>The tree; <c>null</c> when the text was refused.</summary>
    public Expr? Expression { get; }

    /// <summary>Why the text was refused; empty when it parsed.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Whether the text parsed.</summary>
    public bool Succeeded => Expression is not null;
}

/// <summary>
/// A hand-written precedence-climbing parser for strict CEL, with CEL's grammar and precedence, from lowest to highest:
/// <c>?:</c>, <c>||</c>, <c>&amp;&amp;</c>, relations (<c>== != &lt; &lt;= &gt; &gt;= in</c>), <c>+ -</c>,
/// <c>* / %</c>, unary <c>! -</c>, then member access, indexing and calls. Macros expand into comprehensions.
/// It never throws: bad input gives a diagnostic. It reads CEL and nothing more: the spec surface's named arguments
/// and lambdas are refused, and Proofmark.Claims reads them over the same tree.
/// </summary>
/// <example>
/// <code>
/// Parser.Parse("1 + 2 * 3").Expression.ToString()   ──▶ "1 + 2 * 3"
/// Parser.Parse("(1 + 2").Diagnostics[0].ToString()  ──▶ "PM0104 '(' at 1:1 is never closed; expected ')'"
/// Parser.Parse("f(a: 1)").Diagnostics[0].ToString() ──▶ "PM0409 named arguments aren't CEL; pass 'a' by position"
/// </code>
/// </example>
public static class Parser
{
    private const string Accumulator = "@result";

    /// <summary>
    /// The step of <c>transformMap</c>: the running map with one more entry. No text can name it; the checker and the
    /// evaluator know it only inside a comprehension.
    /// </summary>
    internal const string MapInsert = "@mapInsert";

    private static readonly HashSet<string> ReservedWords = new(StringComparer.Ordinal)
    {
        "as", "break", "const", "continue", "else", "for", "function", "if", "import", "let", "loop", "package",
        "namespace", "return", "var", "void", "while",
    };

    /// <summary>Parses strict CEL text starting at line 1, column 1. Inspect <c>Expression</c> for the tree and <c>Diagnostics</c> for failures.</summary>
    /// <param name="text">The expression text.</param>
    /// <returns>The tree, or the diagnostics.</returns>
    /// <example>
    /// <code>
    /// "1 + 2 * 3" -- Parse() --> "1 + 2 * 3"
    /// "(1 + 2" -- Parse() --> "PM0104 '(' at 1:1 is never closed; expected ')'"
    /// "f(a: 1)" -- Parse() --> "PM0409 named arguments aren't CEL; pass 'a' by position"
    /// </code>
    /// </example>
    public static ParseResult Parse(string text) => Parse(new Source(text));

    /// <summary>Parses strict CEL text whose diagnostics point into its host document.</summary>
    /// <param name="source">The expression text and its host position.</param>
    /// <returns>The parse result with the tree or diagnostics that use the host position.</returns>
    public static ParseResult Parse(Source source) => Parse(source, spec: false, definition: false);

    /// <summary>
    /// Parses a text, reading the <see cref="SpecForm"/>s too when <paramref name="spec"/> is set. Only the spec surface's
    /// front end, in Proofmark.Claims, asks for them; a <paramref name="definition"/> value may be a lambda as a whole.
    /// </summary>
    /// <param name="source">The expression text and its host position.</param>
    /// <param name="spec">Whether to read the spec surface's forms, which strict CEL refuses.</param>
    /// <param name="definition">Whether the text is a named definition's value, which may be a lambda (spec only).</param>
    /// <returns>The tree, or the diagnostics.</returns>
    internal static ParseResult Parse(Source source, bool spec, bool definition)
    {
        source ??= new Source(string.Empty);
        var tokens = new PooledBuffer<Token>(Math.Min((source.Text.Length / 2) + 2, 64));
        try
        {
            var diagnostics = Lexer.Tokenize(source, ref tokens);
            if (diagnostics.Count > 0)
            {
                return new ParseResult(source, null, diagnostics);
            }

            try
            {
#if NET
                return new ParseResult(source, new Reader(source, tokens.AsSpan(), spec, spec && definition).Whole(), []);
#else
                return new ParseResult(source, new Reader(source, tokens.ToReadOnlyList(), spec, spec && definition).Whole(), []);
#endif
            }
            catch (Refusal refusal)
            {
                return new ParseResult(source, null, [refusal.Diagnostic]);
            }
        }
        finally
        {
            tokens.Dispose();
        }
    }

    private sealed class Refusal(Diagnostic diagnostic) : Exception(diagnostic.Message)
    {
        public Diagnostic Diagnostic { get; } = diagnostic;
    }

    /// <summary>
    /// Reads tokens into a tree: strict CEL, or with the spec surface's forms, where a definition value may be a
    /// lambda as a whole.
    /// </summary>
    private ref struct Reader
    {
#if NET
        private readonly ReadOnlySpan<Token> _tokens;

        public Reader(Source source, ReadOnlySpan<Token> tokens, bool spec, bool definition)
        {
            _source = source;
            _tokens = tokens;
            _spec = spec;
            _definition = definition;
        }
#else
        private readonly IReadOnlyList<Token> _tokens;

        public Reader(Source source, IReadOnlyList<Token> tokens, bool spec, bool definition)
        {
            _source = source;
            _tokens = tokens;
            _spec = spec;
            _definition = definition;
        }
#endif
        private readonly Source _source;
        private readonly bool _spec;
        private readonly bool _definition;
        private int _at;
        private int _depth;

        private readonly Token Current => _tokens[_at];

        private readonly Token Previous => _tokens[Math.Max(0, _at - 1)];

        public Expr Whole()
        {
            var expression = _definition && LambdaAhead() ? Lambda(SpecForm.DefinitionLambda) : Expression();
            return Current.Kind == TokenKind.End ? expression : throw Unexpected("the end of the expression");
        }

        private Expr Expression()
        {
            Enter();
            var condition = Binary(0);
            if (Current.Kind != TokenKind.Question)
            {
                _depth--;
                return condition;
            }

            var question = Take();
            var whenTrue = Binary(0);
            if (Current.Kind != TokenKind.Colon)
            {
                throw Unexpected(SyntaxErrors.Colon(_source, question, Current));
            }

            _ = Take();
            var whenFalse = Expression();
            _depth--;
            return Made(new CallExpr(null, Operators.Conditional, [condition, whenTrue, whenFalse], Span.Cover(condition.Span, whenFalse.Span)), question);
        }

        private Expr Binary(int level)
        {
            var left = level == 4 ? Unary() : Binary(level + 1);
            while (BinaryOperator(level, Current.Kind) is { } function)
            {
                var op = Take();
                var right = level == 4 ? Unary() : Binary(level + 1);
                left = Made(new CallExpr(null, function, [left, right], Span.Cover(left.Span, right.Span)) { OperatorSpan = op.Span }, op);
            }

            return left;
        }

        private static string? BinaryOperator(int level, TokenKind kind) => (level, kind) switch
        {
            (0, TokenKind.OrOr) => Operators.Or,
            (1, TokenKind.AndAnd) => Operators.And,
            (2, TokenKind.EqualEqual) => Operators.Equal,
            (2, TokenKind.BangEqual) => Operators.NotEqual,
            (2, TokenKind.Less) => Operators.Less,
            (2, TokenKind.LessEqual) => Operators.LessOrEqual,
            (2, TokenKind.Greater) => Operators.Greater,
            (2, TokenKind.GreaterEqual) => Operators.GreaterOrEqual,
            (2, TokenKind.In) => Operators.In,
            (3, TokenKind.Plus) => Operators.Add,
            (3, TokenKind.Minus) => Operators.Subtract,
            (4, TokenKind.Star) => Operators.Multiply,
            (4, TokenKind.Slash) => Operators.Divide,
            (4, TokenKind.Percent) => Operators.Remainder,
            _ => null,
        };

        private Expr Unary()
        {
            if (Current.Kind is not (TokenKind.Bang or TokenKind.Minus))
            {
                return Postfix(Primary());
            }

            Enter();
            var op = Take();
            Expr result;
            if (op.Kind == TokenKind.Minus && Current.Kind is TokenKind.IntLiteral or TokenKind.DoubleLiteral && !IsPostfix(_tokens[_at + 1].Kind))
            {
                var literal = Take();
                result = new ConstantExpr(Negative(literal), Span.Cover(op.Span, literal.Span));
            }
            else
            {
                var operand = Unary();
                var function = op.Kind == TokenKind.Bang ? Operators.Not : Operators.Negate;
                result = Made(new CallExpr(null, function, [operand], Span.Cover(op.Span, operand.Span)), op);
            }

            _depth--;
            return result;
        }

        private static bool IsPostfix(TokenKind kind) => kind is TokenKind.Dot or TokenKind.OpenBracket or TokenKind.OpenParen;

        // Parse the sign with the magnitude so long.MinValue is representable.
        private readonly Value Negative(Token literal)
        {
            if (literal.Literal is IntValue i)
            {
                return Value.Of(-i.Number);
            }

            if (literal.Literal is DoubleValue d)
            {
                return Value.Of(-d.Number);
            }

            var hex = literal.Text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            var digits = hex ? literal.Text.Substring(2) : literal.Text;
            var style = hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None;
            return ulong.TryParse(digits, style, CultureInfo.InvariantCulture, out var magnitude) && magnitude == 9223372036854775808UL
                ? Value.Of(long.MinValue)
                : throw new Refusal(SyntaxErrors.IntTooLarge(_source, literal, "int", "9223372036854775807"));
        }

        private Expr Postfix(Expr operand)
        {
            while (true)
            {
                switch (Current.Kind)
                {
                    case TokenKind.Dot when _tokens[_at + 1].Kind == TokenKind.Question:
                        _ = Take();
                        _ = Take();
                        var field = FieldName();
                        if (Current.Kind == TokenKind.OpenParen)
                        {
                            throw Refused(SyntaxErrors.OptionalCall(_source, field));
                        }

                        var name = new ConstantExpr(Value.Of(field.Text), field.Span);
                        operand = Made(new CallExpr(null, Operators.OptionalSelect, [operand, name], Span.Cover(operand.Span, field.Span)), field);
                        break;
                    case TokenKind.Dot:
                        _ = Take();
                        var member = FieldName();
                        if (Current.Kind == TokenKind.OpenParen)
                        {
                            var open = Take();
                            var (arguments, names) = Arguments(open);
                            operand = Made(ReceiverCall(operand, member.Text, arguments, names, Span.Cover(operand.Span, Previous.Span)), member);
                        }
                        else
                        {
                            operand = Made(new SelectExpr(operand, member.Text, false, Span.Cover(operand.Span, member.Span)), member);
                        }

                        break;
                    case TokenKind.OpenBracket:
                        var bracket = Take();
                        var optional = Optional();
                        var index = Expression();
                        Close(bracket, TokenKind.CloseBracket, "]", listed: false);
                        var function = optional ? Operators.OptionalIndex : Operators.Index;
                        operand = Made(new CallExpr(null, function, [operand, index], Span.Cover(operand.Span, Previous.Span)), bracket);
                        break;
                    default:
                        return operand;
                }
            }
        }

        /// <summary>A field name, plain or in backticks; a backticked name can't be called.</summary>
        private Token FieldName() => Current.Kind == TokenKind.Identifier || (Current.Kind == TokenKind.QuotedName && _tokens[_at + 1].Kind != TokenKind.OpenParen)
            ? Take()
            : throw Refused(SyntaxErrors.Field(_source, Current));

        private Expr Primary()
        {
            var token = Current;
            switch (token.Kind)
            {
                case TokenKind.IntLiteral when token.Literal is null:
                    throw new Refusal(SyntaxErrors.IntTooLarge(_source, token, "int", "9223372036854775807"));
                case TokenKind.IntLiteral or TokenKind.UintLiteral or TokenKind.DoubleLiteral or TokenKind.StringLiteral
                    or TokenKind.BytesLiteral or TokenKind.True or TokenKind.False or TokenKind.Null:
                    _ = Take();
                    return new ConstantExpr(token.Literal!, token.Span);
                case TokenKind.Identifier:
                    return Name();
                case TokenKind.OpenParen:
                    if (LambdaAhead())
                    {
                        throw Refused(MisplacedLambda());
                    }

                    var open = Take();
                    var inner = Expression();
                    Close(open, TokenKind.CloseParen, ")", listed: false);
                    return inner;
                case TokenKind.OpenBracket:
                    return List(Take());
                case TokenKind.OpenBrace:
                    var brace = Take();
                    var entries = MapEntries(brace);
                    return Made(new MapExpr(entries, Span.Cover(brace.Span, Previous.Span)), brace);
                case TokenKind.Dot when _tokens[_at + 1].Kind == TokenKind.Identifier:
                    _ = Take();
                    return Name(token);
                case TokenKind.Dot:
                    throw Refused(SyntaxErrors.Dot(_source, _tokens[_at + 1]));
                default:
                    throw Missing();
            }
        }

        /// <summary>A name, a call or a refused message construction; after <paramref name="dot"/>, a name from the root namespace.</summary>
        private Expr Name(Token? dot = null)
        {
            var token = Current;
            if (ReservedWords.Contains(token.Text))
            {
                throw Refused(SyntaxErrors.ReservedWord(_source, token));
            }

            if (_tokens[_at + 1].Kind == TokenKind.Arrow)
            {
                throw Refused(MisplacedLambda());
            }

            _ = Take();
            switch (Current.Kind)
            {
                case TokenKind.OpenParen:
                    var open = Take();
                    var (arguments, names) = Arguments(open);
                    // Functions have no namespaces here, so '.f(x)' calls the root f, as f(x) does.
                    return Made(GlobalCall(token, arguments, names, Span.Cover((dot ?? token).Span, Previous.Span)), token);
                case TokenKind.OpenBrace:
                    throw Refused(SyntaxErrors.Message(_source, Current));
                default:
                    return dot is { } root
                        ? new IdentifierExpr("." + token.Text, Span.Cover(root.Span, token.Span))
                        : new IdentifierExpr(token.Text, token.Span);
            }
        }

        /// <summary>A list after its <c>[</c>; an element written <c>?x</c> is optional, noted by its position.</summary>
        private ListExpr List(Token bracket)
        {
            var elements = new List<Expr>();
            List<int>? optionals = null;
            while (Current.Kind != TokenKind.CloseBracket)
            {
                if (Optional())
                {
                    (optionals ??= []).Add(elements.Count);
                }

                elements.Add(Expression());
                if (Current.Kind != TokenKind.Comma)
                {
                    break;
                }

                _ = Take();
            }

            Close(bracket, TokenKind.CloseBracket, "]");
            return Made(new ListExpr(elements, Span.Cover(bracket.Span, Previous.Span), optionals), bracket);
        }

        private MapEntry Entry()
        {
            var optional = Optional();
            var key = Expression();
            if (Current.Kind != TokenKind.Colon)
            {
                throw Unexpected("':' after the map key");
            }

            _ = Take();
            return new MapEntry(key, Expression()) { IsOptional = optional };
        }

        /// <summary>Whether a <c>?</c> marks what follows as optional (<c>[?x]</c>, <c>{?k: v}</c>, <c>a[?k]</c>); takes it if so.</summary>
        private bool Optional()
        {
            if (Current.Kind != TokenKind.Question)
            {
                return false;
            }

            _ = Take();
            return true;
        }

        private (List<Expr> Values, List<string> Names) Arguments(Token open)
        {
            var values = new List<Expr>();
            var names = new List<string>();
            Token? named = null;
            foreach (var (name, value) in ArgumentItems(open))
            {
                if (name is { } given)
                {
                    if (names.Contains(given.Text, StringComparer.Ordinal))
                    {
                        throw Refused(SyntaxErrors.NamedTwice(_source, given));
                    }

                    names.Add(given.Text);
                    named = given;
                }
                else if (named is { } last)
                {
                    throw Refused(SyntaxErrors.Positional(_source, value.Span, last.Text));
                }

                values.Add(value);
            }

            return (values, names);
        }

        private (Token? Name, Expr Value) Argument()
        {
            Token? name = null;
            if (Current.Kind == TokenKind.Identifier && _tokens[_at + 1].Kind == TokenKind.Colon)
            {
                name = Admit(SpecForm.NamedArgument, Take());
                _ = Take();
            }

            var zero = Current.Kind == TokenKind.OpenParen && _tokens[_at + 1].Kind == TokenKind.CloseParen;
            return (name, LambdaAhead() ? Lambda(zero ? SpecForm.ZeroArgumentLambda : SpecForm.Lambda) : Expression());
        }

        /// <summary>A spec surface form the reader has found: read on in spec mode, refused in strict CEL.</summary>
        private readonly Token Admit(SpecForm form, Token at) => _spec
            ? at
            : throw Refused(form == SpecForm.NamedArgument ? SyntaxErrors.NamedArgument(_source, at) : SyntaxErrors.StrictLambda(_source, LambdaSpan()));

        /// <summary>A lambda where none may stand: strict CEL has no lambdas, and the _spec surface takes one only as an argument or a definition.</summary>
        private readonly Diagnostic MisplacedLambda() => _spec ? SyntaxErrors.Lambda(_source, LambdaSpan()) : SyntaxErrors.StrictLambda(_source, LambdaSpan());

        private LambdaExpr Lambda(SpecForm form)
        {
            var start = Admit(form, Current).Span;
            var names = new List<string>();
            if (Current.Kind == TokenKind.Identifier)
            {
                names.Add(Take().Text);
            }
            else
            {
                _ = Take();
                while (Current.Kind == TokenKind.Identifier)
                {
                    var name = Take();
                    if (names.Contains(name.Text, StringComparer.Ordinal))
                    {
                        throw Refused(SyntaxErrors.LambdaName(_source, name));
                    }

                    names.Add(name.Text);
                    if (Current.Kind == TokenKind.Comma)
                    {
                        _ = Take();
                    }
                }

                _ = Take();
            }

            _ = Take();
            var body = Expression();
            return Made(new LambdaExpr(names, body, Span.Cover(start, body.Span)), Previous);
        }

        // Stryker disable once Equality : a lambda's arrow is never the first token
        private readonly bool LambdaAhead() => LambdaEnd() >= 0;

        private readonly int LambdaEnd()
        {
            if (Current.Kind == TokenKind.Identifier)
            {
                return _tokens[_at + 1].Kind == TokenKind.Arrow ? _at + 1 : -1;
            }

            if (Current.Kind != TokenKind.OpenParen)
            {
                return -1;
            }

            var i = _at + 1;
            if (_tokens[i].Kind == TokenKind.CloseParen)
            {
                return _tokens[i + 1].Kind == TokenKind.Arrow ? i + 1 : -1;
            }

            while (_tokens[i].Kind == TokenKind.Identifier)
            {
                if (_tokens[i + 1].Kind == TokenKind.CloseParen)
                {
                    return _tokens[i + 2].Kind == TokenKind.Arrow ? i + 2 : -1;
                }

                if (_tokens[i + 1].Kind != TokenKind.Comma)
                {
                    return -1;
                }

                i += 2;
            }

            return -1;
        }

        private readonly Span LambdaSpan() => Span.Cover(Current.Span, _tokens[LambdaEnd()].Span);

        private List<MapEntry> MapEntries(Token open)
        {
            var items = new List<MapEntry>();
            while (Current.Kind != TokenKind.CloseBrace)
            {
                items.Add(Entry());
                if (Current.Kind != TokenKind.Comma)
                {
                    break;
                }

                _ = Take();
            }

            Close(open, TokenKind.CloseBrace, "}");
            return items;
        }

        private List<(Token? Name, Expr Value)> ArgumentItems(Token open)
        {
            var items = new List<(Token? Name, Expr Value)>();
            while (Current.Kind != TokenKind.CloseParen)
            {
                items.Add(Argument());
                if (Current.Kind != TokenKind.Comma)
                {
                    break;
                }

                _ = Take();
            }

            Close(open, TokenKind.CloseParen, ")");
            return items;
        }

        private void Close(Token open, TokenKind close, string closeText, bool listed = true)
        {
            if (Current.Kind == close)
            {
                _ = Take();
                return;
            }

            throw Current.Kind == TokenKind.End
                ? Refused(SyntaxErrors.Never(_source, open, closeText))
                : Unexpected(listed ? $"',' or '{closeText}'" : $"'{closeText}'");
        }

        private readonly Expr GlobalCall(Token name, List<Expr> arguments, List<string> names, Span span)
        {
            if (!string.Equals(name.Text, "has", StringComparison.Ordinal))
            {
                return new CallExpr(null, name.Text, arguments, span, names);
            }

            return names.Count == 0 && arguments.Count == 1 && arguments[0] is SelectExpr { IsTest: false } select
                ? new SelectExpr(select.Operand, select.Field, true, span)
                : throw Refused(SyntaxErrors.Has(_source, span));
        }

        // A macro variable is a plain name: '.x' names the root, which a variable can't be.
        private static bool IsVariable(Expr argument) => argument is IdentifierExpr { Name: var name } && !QualifiedNames.Rooted(name);

        private readonly Expr ReceiverCall(Expr target, string name, List<Expr> arguments, List<string> names, Span span)
        {
            var call = new CallExpr(target, name, arguments, span, names);
            if (Optionals.IsMacro(name))
            {
                return OptionalMacro(target, call);
            }

            if (name is not ("all" or "exists" or "exists_one" or "map" or "filter" or "existsOne" or "transformList" or "transformMap"))
            {
                return call;
            }

            // Two variables (an index or key, and an item or value) when the first two arguments are names and there is
            // room for them: the two-variable comprehensions cel-go ships as an extension.
            var two = name is "existsOne" or "transformList" or "transformMap"
                || (name is "all" or "exists" && arguments.Count == 3 && arguments[1] is IdentifierExpr);
            var bodies = arguments.Count - (two ? 2 : 1);
            var shaped = bodies == 1 || (bodies == 2 && name is "map" or "transformList" or "transformMap");
            if (!shaped || names.Count > 0 || !IsVariable(arguments[0]) || (two && !IsVariable(arguments[1])))
            {
                throw Refused(SyntaxErrors.Macro(_source, span, name));
            }

            var variable = (IdentifierExpr)arguments[0];
            var second = two ? ((IdentifierExpr)arguments[1]).Name : string.Empty;
            if (string.Equals(second, variable.Name, StringComparison.Ordinal))
            {
                throw Refused(SyntaxErrors.MacroNames(_source, arguments[1].Span, name, second));
            }

            var result = new IdentifierExpr(Accumulator, span);
            Expr Op(string function, params Expr[] args) => new CallExpr(null, function, args, span);
            Expr Lit(Value value) => new ConstantExpr(value, span);
            var item = arguments[two ? 2 : 1];
            var last = arguments[arguments.Count - 1];
            return name switch
            {
                "all" => Loop(Lit(Value.True), Op(Operators.NotStrictlyFalse, result), Op(Operators.And, result, item), result),
                "exists" => Loop(Lit(Value.False), Op(Operators.NotStrictlyFalse, Op(Operators.Not, result)), Op(Operators.Or, result, item), result),
                "exists_one" or "existsOne" => Loop(
                    Lit(Value.Of(0L)),
                    Lit(Value.True),
                    Op(Operators.Conditional, item, Op(Operators.Add, result, Lit(Value.Of(1L))), result),
                    Op(Operators.Equal, result, Lit(Value.Of(1L)))),
                "map" or "transformList" => Loop(new ListExpr([], span), Lit(Value.True), Filtered(Op(Operators.Add, result, new ListExpr([last], span))), result),
                "transformMap" => Loop(new MapExpr([], span), Lit(Value.True), Filtered(Op(MapInsert, result, new IdentifierExpr(variable.Name, span), last)), result),
                _ => Loop(
                    new ListExpr([], span),
                    Lit(Value.True),
                    Op(Operators.Conditional, item, Op(Operators.Add, result, new ListExpr([variable], span)), result),
                    result),
            };

            // A transform with a filter before it adds only the items the filter keeps.
            Expr Filtered(Expr step) => bodies == 2 ? Op(Operators.Conditional, item, step, result) : step;

            ComprehensionExpr Loop(Expr initial, Expr condition, Expr step, Expr outcome)
                => new(variable.Name, target, Accumulator, initial, condition, step, outcome, call, span, second) { IsMacroExpansion = true };
        }

        /// <summary>
        /// <c>o.optMap(v, t)</c> or <c>o.optFlatMap(v, t)</c>, as cel-go defines them: a loop over the optional's value, if it
        /// has one, binding <paramref name="call"/>'s variable to it. <c>optMap</c> gives <c>optional.of(t)</c>,
        /// <c>optFlatMap</c> gives <c>t</c> (itself an optional); either gives <c>optional.none()</c> when there is no value.
        /// </summary>
        private readonly ComprehensionExpr OptionalMacro(Expr target, CallExpr call)
        {
            var span = call.Span;
            if (call.Arguments.Count != 2 || call.Names.Count > 0 || !IsVariable(call.Arguments[0]))
            {
                throw Refused(SyntaxErrors.Macro(_source, span, call.Function));
            }

            var transform = call.Arguments[1];
            var optional = new IdentifierExpr("optional", span);
            var step = call.Function == "optMap" ? new CallExpr(optional, "of", [transform], span) : transform;
            return new(
                ((IdentifierExpr)call.Arguments[0]).Name,
                target,
                Accumulator,
                new CallExpr(optional, "none", [], span),
                new ConstantExpr(Value.True, span),
                step,
                new IdentifierExpr(Accumulator, span),
                call,
                span)
            { IsMacroExpansion = true };
        }

        private void Enter()
        {
            if (++_depth > SyntaxErrors.DepthLimit)
            {
                throw Refused(SyntaxErrors.Deep(_source, Current));
            }
        }

        // Even shallow parsing can build a deep tree from a long chain of operators.
        private readonly T Made<T>(T node, Token at)
            where T : Expr
            => node.Depth > SyntaxErrors.DepthLimit ? throw Refused(SyntaxErrors.Deep(_source, at)) : node;

        private Token Take() => _tokens[_at++];

        private static Refusal Refused(Diagnostic diagnostic) => new(diagnostic);

        private readonly Refusal Missing()
        {
            var token = Current;
            return token.Kind switch
            {
                TokenKind.Unknown => Refused(SyntaxErrors.Character(_source, token)),
                TokenKind.Assign => Refused(SyntaxErrors.Assign(_source, token)),
                _ when _at == 0 => Refused(SyntaxErrors.Value(_source, token)),
                _ => Refused(SyntaxErrors.Value(_source, Previous, token)),
            };
        }

        /// <summary>Something else was needed here.</summary>
        private readonly Refusal Unexpected(string what) => Unexpected(SyntaxErrors.Want(_source, what, Current));

        private readonly Refusal Unexpected(Diagnostic wanted)
        {
            var token = Current;
            return token.Kind switch
            {
                TokenKind.Unknown => Refused(SyntaxErrors.Character(_source, token)),
                TokenKind.Assign => Refused(SyntaxErrors.Assign(_source, token)),
                TokenKind.Identifier when ReservedWords.Contains(token.Text) => Refused(SyntaxErrors.ReservedWord(_source, token)),
                _ => Refused(wanted),
            };
        }
    }
}
