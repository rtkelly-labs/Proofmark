using System.Globalization;
using Proofmark.Expressions;
using static Proofmark.Expressions.TokenKind;
namespace Proofmark.Oracle;

internal sealed class FarkleParser : ISyntaxParser
{
    private static readonly Lazy<FarkleMachine[]> Machines = new(static () =>
        [.. Enum.GetValues<Mode>().Select(FarkleMachine.Build)]);
    private static readonly HashSet<string> Reserved = new(
        "as break const continue else for function if import let loop namespace package return var void while".Split(' '));
    private const TokenKind Label = FarkleMachine.Label;
    public static FarkleMachine Machine(Mode mode) => Machines.Value[(int)mode];
    public ParseOutcome Parse(Source source, Mode mode)
    {
        var lexed = Lexer.Tokenize(source);
        if (lexed.Diagnostics.Count > 0)
        {
            return ParseOutcome.From(null, lexed.Diagnostics);
        }
        try
        {
            return new(Read(lexed.Tokens, mode), []);
        }
        catch (Refused fault)
        {
            return new(null, [new(fault.Message, fault.Span, source.Locate(fault.Span.Start))]);
        }
    }
    private static Expr Read(IReadOnlyList<Token> tokens, Mode mode)
    {
        var machine = Machine(mode); var stack = new List<int> { 0 }; var values = new List<object>();
        var opens = new Stack<Token>(); int unary = 0;
        for (int at = 0; ;)
        {
            var t = tokens[at];
            var head = LambdaHead(tokens, at, out var arrow);
            if (head != null && !CanShift(stack, machine, IntLiteral) &&
                !(tokens[at - 1].Kind == Dot && !CanShift(stack, machine, QuotedName)))
            {
                head = null;
            }
            var kind = head is null || mode == Mode.Strict ? t.Kind : Arrow;
            var prev = at > 0 ? tokens[at - 1].Kind : End; var next = t.Kind == End ? End : tokens[at + 1].Kind;
            if (kind == Identifier && next == Colon && CanShift(stack, machine, Label))
            {
                kind = Label;
            }
            bool argumentStart = prev is OpenParen or Comma && opens.TryPeek(out var owner) &&
                owner.Kind == OpenParen && IsArguments(values);
            if (kind == Identifier && next == Colon && mode == Mode.Strict && argumentStart)
            {
                throw new Refused(t.Span, "PM0409");
            }
            if (head != null && t.Kind == Identifier && Reserved.Contains(t.Text) && !argumentStart &&
                !(mode == Mode.Definition && at == 0) && !CanShift(stack, machine, Arrow))
            {
                throw new Refused(t.Span, ReservedCode(t.Text));
            }
            if (head != null && mode == Mode.Strict && CanShift(stack, machine, t.Kind))
            {
                throw new Refused(head.Span, "PM0410");
            }
            if (opens.Count + unary >= 250)
            {
                throw new Refused(t.Span, "PM0109");
            }
            while (true)
            {
                if ((head == null && kind == Arrow) || !machine.TryAction(stack[^1], kind, out var action))
                {
                    ThrowEagerSemanticError(machine, stack, values, tokens, at);
                    var anchor = head?.Span ?? t.Span;
                    if (kind == End && opens.TryPeek(out var open) && prev != Comma)
                    {
                        var close = open.Kind switch { OpenBrace => CloseBrace, OpenBracket => CloseBracket, _ => CloseParen };
                        if (CanShift(stack, machine, close) && prev != open.Kind)
                        {
                            anchor = open.Span;
                        }
                    }
                    bool wantsValue = CanShift(stack, machine, IntLiteral); bool fieldName = CanShift(stack, machine, QuotedName);
                    string code = kind switch
                    {
                        _ when head != null => "PM0407",
                        End when anchor != t.Span => "PM0104",
                        _ when fieldName => "PM0112",
                        _ when !wantsValue && prev == Dot => "PM0114",
                        Unknown => "PM0101",
                        Assign => "PM0110",
                        OpenBrace when prev == Identifier && values.Count > 0 &&
                            values[^1] is Token { Kind: Identifier } && !fieldName &&
                            !(at >= 3 && tokens[at - 3].Kind == Dot) &&
                            (at < 2 || tokens[at - 2].Kind != Dot || values.Count < 3 || values[^3] is not Expr) => "PM0113",
                        Identifier when Reserved.Contains(t.Text) => ReservedCode(t.Text),
                        _ => wantsValue ? "PM0103" : "PM0105",
                    };
                    throw new Refused(anchor, code);
                }
                if (action.Kind == StepKind.Accept)
                {
                    return (Expr)values.Single();
                }
                if (action.Kind == StepKind.Shift)
                {
                    var field = prev == Dot && at >= 2 && values[^2] is Expr ||
                        prev == Question && at >= 2 && tokens[at - 2].Kind == Dot;
                    if (head != null)
                    {
                        var names = new HashSet<string>();
                        foreach (var parameter in head.Parameters)
                        {
                            if (!names.Add(parameter.Text))
                            {
                                throw new Refused(parameter.Span, "PM0408");
                            }
                        }
                    }
                    else if (field && next == OpenParen && (prev == Question || kind == QuotedName))
                    {
                        throw new Refused(t.Span, kind == QuotedName ? "PM0112" : "PM0116");
                    }
                    else if (kind == Identifier && !field && Reserved.Contains(t.Text))
                    {
                        throw new Refused(t.Span, ReservedCode(t.Text));
                    }
                    else if (kind == IntLiteral && t.Literal == null &&
                        !(prev == Minus && (values.Count < 2 || values[^2] is not Expr) &&
                          next is not (Dot or OpenParen or OpenBracket) && IsMinimumMagnitude(t.Text)))
                    {
                        throw new Refused(t.Span, "PM0106");
                    }
                    if (kind == Bang || kind == Minus && CanShift(stack, machine, IntLiteral))
                    {
                        unary++;
                        if (opens.Count + unary >= 250)
                        {
                            throw new Refused(t.Span, "PM0109");
                        }
                    }
                    if (kind is OpenParen or OpenBracket or OpenBrace)
                    {
                        opens.Push(t);
                    }
                    if (kind is CloseParen or CloseBracket or CloseBrace)
                    {
                        opens.Pop();
                    }
                    stack.Add(action.Value);
                    values.Add(head is null ? t : head);
                    at = head is null ? at + 1 : arrow + 1;
                    break;
                }
                var rule = machine.Rule(action.Value);
                int n = machine.Arity(action.Value);
                var args = values.GetRange(values.Count - n, n).ToArray();
                values.RemoveRange(values.Count - n, n);
                stack.RemoveRange(stack.Count - n, n);
                if (rule == "Unary" && n == 2)
                {
                    unary--;
                }
                var value = Reductions.Apply(rule, args, tokens, at);
                if (value is Expr { Depth: > 250 })
                {
                    throw new Refused(args.OfType<Token>().First().Span, "PM0109");
                }
                values.Add(value);
                stack.Add(machine.Goto(stack[^1], rule));
            }
        }
    }
    private static void ThrowEagerSemanticError(
        FarkleMachine machine, List<int> stack, List<object> values, IReadOnlyList<Token> tokens, int at)
    {
        var states = new List<int>(stack);
        var semantic = new List<object>(values);
        while (machine.TryReduction(states[^1], out var production))
        {
            var rule = machine.Rule(production);
            int n = machine.Arity(production);
            var args = semantic.GetRange(semantic.Count - n, n).ToArray();
            var reduced = Reductions.Apply(rule, args, tokens, at);
            semantic.RemoveRange(semantic.Count - n, n);
            states.RemoveRange(states.Count - n, n);
            semantic.Add(reduced);
            states.Add(machine.Goto(states[^1], rule));
        }
    }
    private static string ReservedCode(string text) =>
        text is "for" or "while" or "loop" or "break" or "continue" ? "PM0111" : "PM0108";
    private static bool IsArguments(List<object> values)
    {
        int open = values.FindLastIndex(static x => x is Token { Kind: OpenParen });
        return open > 0 && values[open - 1] is Token { Kind: Identifier };
    }
    private static bool IsMinimumMagnitude(string text) =>
        text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? ulong.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) && hex == 1UL << 63
            : text.TrimStart('0') == "9223372036854775808";
    private static bool CanShift(List<int> stack, FarkleMachine machine, TokenKind kind) => Advance([.. stack], machine, kind);
    private static bool Advance(List<int> stack, FarkleMachine machine, TokenKind kind)
    {
        while (machine.TryAction(stack[^1], kind, out var action))
        {
            if (action.Kind == StepKind.Shift)
            {
                stack.Add(action.Value);
                return true;
            }
            int n = machine.Arity(action.Value);
            stack.RemoveRange(stack.Count - n, n);
            stack.Add(machine.Goto(stack[^1], machine.Rule(action.Value)));
        }
        return false;
    }
    private static Reductions.Head? LambdaHead(IReadOnlyList<Token> tokens, int start, out int arrow)
    {
        arrow = start + 1;
        if (tokens[start].Kind == Identifier && tokens[arrow].Kind == Arrow)
        {
            return new([tokens[start]], Span.Cover(tokens[start].Span, tokens[arrow].Span));
        }
        if (tokens[start].Kind != OpenParen)
        {
            return null;
        }
        var parameters = new List<Token>();
        if (tokens[arrow].Kind != CloseParen)
        {
            while (true)
            {
                if (tokens[arrow].Kind != Identifier)
                {
                    return null;
                }
                parameters.Add(tokens[arrow++]);
                if (tokens[arrow].Kind != Comma)
                {
                    break;
                }
                arrow++;
            }
        }
        if (tokens[arrow].Kind != CloseParen || tokens[++arrow].Kind != Arrow)
        {
            return null;
        }
        return new([.. parameters], Span.Cover(tokens[start].Span, tokens[arrow].Span));
    }
}
