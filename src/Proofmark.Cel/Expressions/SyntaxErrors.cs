using Proofmark.Values;

namespace Proofmark.Expressions;

/// <summary>The lexer's and parser's diagnostics (PM01xx, and PM04xx for macros, named arguments and lambdas).</summary>
internal static class SyntaxErrors
{
    public const string UnexpectedCharacter = "PM0101";
    public const string UnclosedString = "PM0102";
    public const string MissingValue = "PM0103";
    public const string Unclosed = "PM0104";
    public const string Expected = "PM0105";
    public const string IntRange = "PM0106";
    public const string BadEscape = "PM0107";
    public const string Reserved = "PM0108";
    public const string TooDeep = "PM0109";
    public const string Assignment = "PM0110";
    public const string Loop = "PM0111";
    public const string FieldName = "PM0112";
    public const string Construction = "PM0113";
    public const string LeadingDot = "PM0114";
    public const string DoubleRange = "PM0115";
    public const string OptionalCalled = "PM0116";
    public const string MacroShape = "PM0401";
    public const string MacroNameRepeat = "PM0411";
    public const string HasShape = "PM0402";
    public const string PositionalAfterNamed = "PM0403";
    public const string NameRepeat = "PM0404";
    public const string LambdaPlace = "PM0407";
    public const string LambdaRepeat = "PM0408";
    public const string NamedNotCel = "PM0409";
    public const string LambdaNotCel = "PM0410";

    /// <summary>How deep an expression may nest; deeper input is refused rather than risking the stack.</summary>
    public const int DepthLimit = 250;

    public static Diagnostic Character(Source source, Token token)
    {
        var hint = token.Text switch
        {
            "&" => " isn't an operator; did you mean '&&'?",
            "|" => " isn't an operator; did you mean '||'?",
            "#" => " can't start a comment; comments start with //",
            _ => " can't appear in an expression",
        };
        return new Diagnostic(UnexpectedCharacter, $"'{Quoting.Bounded(token.Text)}'{hint}", source, token.Span);
    }

    public static Diagnostic String(Source source, Span span, string quote)
        => new(UnclosedString, source, span, span, at => $"the string starting at {at} is never closed; expected {quote}");

    public static Diagnostic Value(Source source, Token after, Token found)
        => new(MissingValue, $"expected a value after '{after.Text}', but {Found(found)}", source, found.Span);

    public static Diagnostic Value(Source source, Token found)
        => new(MissingValue, $"expected a value, but {Found(found)}", source, found.Span);

    public static Diagnostic Never(Source source, Token open, string close)
        => new(Unclosed, source, open.Span, open.Span, at => $"'{open.Text}' at {at} is never closed; expected '{close}'");

    public static Diagnostic Want(Source source, string what, Token found)
        => new(Expected, $"expected {what}, but {Found(found)}", source, found.Span);

    public static Diagnostic Colon(Source source, Token question, Token found)
        => new(Expected, source, found.Span, question.Span, at => $"expected ':' after the '?' at {at}, but {Found(found)}");

    public static Diagnostic IntTooLarge(Source source, Token token, string kind, string largest)
        => new(IntRange, $"{Quoting.Bounded(token.Text)} is out of the {kind} range; the largest {kind} is {largest}", source, token.Span);

    public static Diagnostic DoubleTooLarge(Source source, Token token)
        => new(DoubleRange, $"{Quoting.Bounded(token.Text)} is out of the double range", source, token.Span);

    public static Diagnostic Escape(Source source, Span span, string escape)
        => new(BadEscape, $"'{Quoting.Bounded(escape)}' isn't an escape; write \\\\ for a backslash", source, span);

    public static Diagnostic ReservedWord(Source source, Token token) => token.Text switch
    {
        "for" or "while" or "loop" or "break" or "continue" => new(Loop, $"'{token.Text}' is reserved: Proofmark has no loops; use all(), exists(), map() or filter()", source, token.Span),
        "if" or "else" => new(Reserved, $"'{token.Text}' is reserved and can't be a name; for a choice write c ? a : b", source, token.Span),
        _ => new(Reserved, $"'{token.Text}' is reserved and can't be a name", source, token.Span),
    };

    public static Diagnostic Deep(Source source, Token token)
        => new(TooDeep, $"the expression nests more than {DepthLimit} levels deep", source, token.Span);

    public static Diagnostic Assign(Source source, Token token)
        => new(Assignment, "Proofmark has no assignment; did you mean '=='?", source, token.Span);

    public static Diagnostic Field(Source source, Token found)
        => new(FieldName, $"expected a field name after '.', but {Found(found)}", source, found.Span);

    public static Diagnostic Message(Source source, Token brace)
        => new(Construction, "Proofmark has no message construction; write a map, as in {\"name\": value}", source, brace.Span);

    public static Diagnostic OptionalCall(Source source, Token field)
        => new(OptionalCalled, $"'.?{Quoting.Bounded(field.Text)}' selects an optional field and can't be called; call it as .{Quoting.Bounded(field.Text)}(), or call a function of the optional, as in .?{Quoting.Bounded(field.Text)}.orValue(x)", source, field.Span);

    public static Diagnostic Dot(Source source, Token found)
        => new(LeadingDot, $"expected a name after a leading '.', as in .a, but {Found(found)}", source, found.Span);

    public static Diagnostic Macro(Source source, Span span, string macro) => new(MacroShape, macro switch
    {
        "map" => "map() takes a variable name and a transform, as in xs.map(x, x * 2), or a name, a filter and a transform",
        "all" or "exists" => $"{macro}() takes a variable name and a condition, as in xs.{macro}(x, x > 0), or two names and a condition, as in m.{macro}(k, v, v > 0)",
        "existsOne" => "existsOne() takes two variable names and a condition, as in m.existsOne(k, v, v > 0)",
        "transformList" or "transformMap" => $"{macro}() takes two variable names and a transform, as in xs.{macro}(i, x, x * i), or two names, a filter and a transform",
        "optMap" => "optMap() takes a variable name and a transform, as in m.?key.optMap(v, v + 1)",
        "optFlatMap" => "optFlatMap() takes a variable name and a transform that gives an optional, as in m.?key.optFlatMap(v, v.?sub)",
        _ => $"{macro}() takes a variable name and a condition, as in xs.{macro}(x, x > 0)",
    }, source, span);

    public static Diagnostic MacroNames(Source source, Span span, string macro, string name)
        => new(MacroNameRepeat, $"{macro}() names '{name}' twice; give each variable its own name", source, span);

    public static Diagnostic Has(Source source, Span span)
        => new(HasShape, "has() takes a field selection, as in has(order.discount)", source, span);

    public static Diagnostic Lambda(Source source, Span span)
        => new(LambdaPlace, "a lambda can only be an argument to a call or the value of a definition", source, span);

    /// <summary>Strict CEL met a named argument, which only the spec surface reads.</summary>
    public static Diagnostic NamedArgument(Source source, Token name)
        => new(NamedNotCel, $"named arguments aren't CEL; pass '{name.Text}' by position", source, name.Span);

    /// <summary>Strict CEL met a lambda, which only the spec surface reads.</summary>
    public static Diagnostic StrictLambda(Source source, Span span)
        => new(LambdaNotCel, "lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)", source, span);

    public static Diagnostic Positional(Source source, Span argument, string named)
        => new(PositionalAfterNamed, $"a positional argument can't follow the named argument '{Quoting.Bounded(named)}'; name it too, or move it before '{Quoting.Bounded(named)}'", source, argument);

    public static Diagnostic NamedTwice(Source source, Token name)
        => new(NameRepeat, $"the call names the argument '{Quoting.Bounded(name.Text)}' twice; pass each argument once", source, name.Span);

    public static Diagnostic LambdaName(Source source, Token token)
        => new(LambdaRepeat, $"the lambda names '{token.Text}' twice; give each parameter its own name", source, token.Span);

    private static string Found(Token token)
        => token.Kind == TokenKind.End ? "the expression ended" : $"found '{Quoting.Bounded(token.Text)}'";
}
