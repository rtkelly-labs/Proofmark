using System.Text;
using Proofmark.Values;

namespace Proofmark.Expressions;

/// <summary>Writes canonical expression text. Parsed macros retain their original call syntax.</summary>
/// <example>
/// <code>
/// Printer.Print(Parser.Parse("(1 + 2) * 3").Expression) ──▶ "(1 + 2) * 3"
/// Printer.Print(Parser.Parse("xs.all(x, x > 0)").Expression) ──▶ "xs.all(x, x > 0)"
/// </code>
/// </example>
public static class Printer
{
    private const int Lowest = 0;
    private const int Ternary = 1;
    private const int OrLevel = 2;
    private const int Relation = 4;
    private const int UnaryLevel = 7;
    private const int Member = 8;

    /// <summary>Formats a tree with the parentheses required by operator precedence.</summary>
    /// <param name="expression">The tree.</param>
    /// <returns>Canonical text. Parse it in the original mode to round-trip a parsed expression.</returns>
    public static string Print(Expr expression)
    {
        var text = new StringBuilder();
        if (expression is not null)
        {
            Write(text, expression, Lowest);
        }

        return text.ToString();
    }

    private static void Write(StringBuilder text, Expr expression, int needed)
    {
        var own = Precedence(expression);
        var parenthesised = own < needed;
        _ = text.Append(parenthesised ? "(" : string.Empty);
        WriteBare(text, expression);
        _ = text.Append(parenthesised ? ")" : string.Empty);
    }

    private static void WriteBare(StringBuilder text, Expr expression)
    {
        switch (expression)
        {
            case ConstantExpr c:
                c.Value.Write(text);
                break;
            case IdentifierExpr i:
                _ = text.Append(i.Name);
                break;
            case SelectExpr { IsTest: true } s:
                _ = text.Append("has(");
                Write(text, s.Operand, Member);
                _ = Field(text.Append('.'), s.Field).Append(')');
                break;
            case SelectExpr s:
                Write(text, s.Operand, Member);
                _ = Field(text.Append('.'), s.Field);
                break;
            case ListExpr l:
                _ = text.Append('[');
                for (var i = 0; i < l.Elements.Count; i++)
                {
                    _ = text.Append(i == 0 ? string.Empty : ", ").Append(l.IsOptional(i) ? "?" : string.Empty);
                    Write(text, l.Elements[i], Lowest);
                }

                _ = text.Append(']');
                break;
            case MapExpr m:
                _ = text.Append('{');
                Join(text, m.Entries, static (t, e) =>
                {
                    Write(t.Append(e.IsOptional ? "?" : string.Empty), e.Key, Lowest);
                    _ = t.Append(": ");
                    Write(t, e.Value, Lowest);
                });
                _ = text.Append('}');
                break;
            case ComprehensionExpr { IsMacroExpansion: true } c:
                WriteBare(text, c.Macro);
                break;
            case ComprehensionExpr c:
                _ = text.Append("@loop(").Append(c.Variable).Append(", ").Append(c.Range)
                    .Append(", ").Append(c.Accumulator).Append(", ").Append(c.Initial)
                    .Append(", ").Append(c.Condition).Append(", ").Append(c.Step)
                    .Append(", ").Append(c.Result).Append(')');
                break;
            case LambdaExpr l:
                _ = text.Append(l.Parameters.Count == 1 ? l.Parameters[0] : $"({string.Join(", ", l.Parameters)})").Append(" => ");
                Write(text, l.Body, Lowest);
                break;
            default:
                WriteCall(text, (CallExpr)expression);
                break;
        }
    }

    private static void WriteCall(StringBuilder text, CallExpr call)
    {
        var args = call.Arguments;

        // An operator is written as one only as the parser reads one: no receiver and no named arguments.
        var plain = call.Target is null && call.Names.Count == 0;
        if (plain && Binary(call.Function) is { } binary && args.Count == 2)
        {
            Write(text, args[0], binary.Level);
            _ = text.Append(' ').Append(binary.Symbol).Append(' ');
            Write(text, args[1], binary.Level + 1);
            return;
        }

        switch (call.Function)
        {
            case Operators.Conditional when plain && args.Count == 3:
                Write(text, args[0], OrLevel);
                _ = text.Append(" ? ");
                Write(text, args[1], OrLevel);
                _ = text.Append(" : ");
                Write(text, args[2], Ternary);
                return;
            case Operators.Not or Operators.Negate when plain && args.Count == 1:
                _ = text.Append(call.Function == Operators.Not ? '!' : '-');

                // A minus before a number literal would make it a negative literal: keep the call a call.
                var literal = call.Function == Operators.Negate && args[0] is ConstantExpr { Value: IntValue or DoubleValue } c && !Signed(c);
                Write(text, args[0], literal ? Member + 1 : UnaryLevel);
                return;
            case Operators.Index or Operators.OptionalIndex when plain && args.Count == 2:
                Write(text, args[0], Member);
                _ = text.Append(call.Function == Operators.Index ? "[" : "[?");
                Write(text, args[1], Lowest);
                _ = text.Append(']');
                return;
            case Operators.OptionalSelect when plain && args.Count == 2 && args[1] is ConstantExpr { Value: StringValue field }:
                Write(text, args[0], Member);
                _ = Field(text.Append(".?"), field.Text);
                return;
        }

        if (call.Target is not null)
        {
            Write(text, call.Target, Member);
            _ = text.Append('.');
        }

        _ = text.Append(call.Function).Append('(');
        var firstNamed = args.Count - call.Names.Count;
        for (var i = 0; i < args.Count; i++)
        {
            _ = text.Append(i == 0 ? string.Empty : ", ");
            _ = text.Append(i < firstNamed ? string.Empty : call.Names[i - firstNamed] + ": ");
            Write(text, args[i], Lowest);
        }

        _ = text.Append(')');
    }

    private static int Precedence(Expr expression) => expression switch
    {
        ConstantExpr c when Signed(c) => UnaryLevel,
        CallExpr { Target: null, Names.Count: 0, Function: var f, Arguments.Count: 2 } when Binary(f) is { } b => b.Level,
        CallExpr { Target: null, Names.Count: 0, Function: Operators.Conditional, Arguments.Count: 3 } => Ternary,
        CallExpr { Target: null, Names.Count: 0, Function: Operators.Not or Operators.Negate, Arguments.Count: 1 } => UnaryLevel,
        LambdaExpr => Lowest,
        _ => Member,
    };

    private static bool Signed(ConstantExpr constant) => constant.Value switch
    {
        IntValue i => i.Number < 0,
        DoubleValue d => BitConverter.DoubleToInt64Bits(d.Number) < 0,
        _ => false,
    };

    private static (string Symbol, int Level)? Binary(string function) => function switch
    {
        Operators.Or => ("||", OrLevel),
        Operators.And => ("&&", 3),
        Operators.Equal => ("==", Relation),
        Operators.NotEqual => ("!=", Relation),
        Operators.Less => ("<", Relation),
        Operators.LessOrEqual => ("<=", Relation),
        Operators.Greater => (">", Relation),
        Operators.GreaterOrEqual => (">=", Relation),
        Operators.In => ("in", Relation),
        Operators.Add => ("+", 5),
        Operators.Subtract => ("-", 5),
        Operators.Multiply => ("*", 6),
        Operators.Divide => ("/", 6),
        Operators.Remainder => ("%", 6),
        _ => null,
    };

    private static void Join<T>(StringBuilder text, IReadOnlyList<T> items, Action<StringBuilder, T> write)
    {
        for (var i = 0; i < items.Count; i++)
        {
            _ = text.Append(i == 0 ? string.Empty : ", ");
            write(text, items[i]);
        }
    }

    /// <summary>A field name, in backticks when it isn't a plain name (<c>`content-type`</c>).</summary>
    private static StringBuilder Field(StringBuilder text, string field)
        => Lexer.IsPlainName(field) ? text.Append(field) : text.Append('`').Append(field).Append('`');
}
