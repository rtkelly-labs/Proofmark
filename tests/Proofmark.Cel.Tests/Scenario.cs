using System.Text;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>The rows of <see cref="Scenario"/>, read by the spec surface: for the named arguments and lambdas strict CEL refuses.</summary>
internal static class SpecScenario
{
    public static void Holds(string expression, string expected, Shape? shape = null, IReadOnlyDictionary<string, Value>? bindings = null)
        => Scenario.Holds(expression, expected, shape, bindings, spec: true);

    public static Value Runs(string expression, IReadOnlyDictionary<string, Value>? bindings = null) => Scenario.Runs(expression, bindings, spec: true);

    public static void Refused(string expression, string diagnostic) => Scenario.Refused(expression, diagnostic, spec: true);

    public static void Rejected(string expression, string diagnostic, Shape? shape = null) => Scenario.Rejected(expression, diagnostic, shape, spec: true);

    public static string Tree(string expression) => Scenario.Tree(expression, spec: true);

    public static string Prefix(Expr expression) => Scenario.Prefix(expression);
}

/// <summary>Given/When/Then as the shape of a row: an expression, and what it gives or why it is refused.</summary>
internal static class Scenario
{
    /// <summary>The expression parses, checks against the shape, and evaluates to the expected value (as written).</summary>
    public static void Holds(string expression, string expected, Shape? shape = null, IReadOnlyDictionary<string, Value>? bindings = null, bool spec = false)
    {
        var parsed = Parse(expression, spec);
        Assert.True(parsed.Succeeded, string.Join("\n", parsed.Diagnostics));
        var checkedResult = Checker.Check(parsed, shape ?? Shape.Empty);
        Assert.True(checkedResult.Succeeded, string.Join("\n", checkedResult.Diagnostics));
        Assert.Equal(expected, Evaluator.Evaluate(parsed.Expression!, bindings ?? new Dictionary<string, Value>()).ToString());
    }

    /// <summary>The expression parses and evaluates without checking (the runtime alone decides).</summary>
    public static Value Runs(string expression, IReadOnlyDictionary<string, Value>? bindings = null, bool spec = false)
    {
        var parsed = Parse(expression, spec);
        Assert.True(parsed.Succeeded, string.Join("\n", parsed.Diagnostics));
        return Evaluator.Evaluate(parsed.Expression!, bindings ?? new Dictionary<string, Value>());
    }

    /// <summary>The parser refuses the expression with exactly this diagnostic (code and message).</summary>
    public static void Refused(string expression, string diagnostic, bool spec = false)
    {
        var parsed = Parse(expression, spec);
        Assert.False(parsed.Succeeded);
        Assert.Equal(diagnostic, parsed.Diagnostics[0].ToString());
    }

    /// <summary>The checker refuses the expression with exactly these diagnostics.</summary>
    public static void Rejected(string expression, string diagnostic, Shape? shape = null, bool spec = false)
    {
        var parsed = Parse(expression, spec);
        Assert.True(parsed.Succeeded, string.Join("\n", parsed.Diagnostics));
        var result = Checker.Check(parsed, shape ?? Shape.Empty);
        Assert.Equal(diagnostic, string.Join("\n", result.Diagnostics));
        Assert.Equal(ExprType.Error, result.Type);
    }

    /// <summary>The tree as a fully parenthesised prefix form, so nesting can be read off: <c>(_+_ 1 (_*_ 2 3))</c>.</summary>
    public static string Tree(string expression, bool spec = false)
    {
        var parsed = Parse(expression, spec);
        Assert.True(parsed.Succeeded, string.Join("\n", parsed.Diagnostics));
        return Prefix(parsed.Expression!);
    }

    /// <summary>Strict CEL's reading of the text, or the spec surface's.</summary>
    public static ParseResult Parse(string expression, bool spec) => spec ? Spec.Parse(expression) : Parser.Parse(expression);

    public static string Prefix(Expr expression)
    {
        var text = new StringBuilder();
        Write(text, expression);
        return text.ToString();
    }

    private static void Write(StringBuilder text, Expr expression)
    {
        switch (expression)
        {
            case ConstantExpr c:
                _ = text.Append(c.Value);
                break;
            case IdentifierExpr i:
                _ = text.Append(i.Name);
                break;
            case SelectExpr s:
                _ = text.Append(s.IsTest ? "(has " : "(. ");
                Write(text, s.Operand);
                _ = text.Append(' ').Append(s.Field).Append(')');
                break;
            case CallExpr c:
                _ = text.Append('(');
                if (c.Target is not null)
                {
                    Write(text, c.Target);
                    _ = text.Append('.');
                }

                _ = text.Append(c.Function);
                for (var i = 0; i < c.Arguments.Count; i++)
                {
                    _ = text.Append(' ');
                    var named = i - (c.Arguments.Count - c.Names.Count);
                    _ = text.Append(named >= 0 ? c.Names[named] + ":" : string.Empty);
                    Write(text, c.Arguments[i]);
                }

                _ = text.Append(')');
                break;
            case ListExpr l:
                _ = text.Append('[');
                _ = text.Append(string.Join(" ", l.Elements.Select((e, i) => (l.IsOptional(i) ? "?" : string.Empty) + Prefix(e))));
                _ = text.Append(']');
                break;
            case MapExpr m:
                _ = text.Append('{');
                _ = text.Append(string.Join(" ", m.Entries.Select(e => (e.IsOptional ? "?" : string.Empty) + Prefix(e.Key) + ":" + Prefix(e.Value))));
                _ = text.Append('}');
                break;
            case ComprehensionExpr c:
                _ = text.Append("(loop ").Append(c.Variable).Append(' ');
                Write(text, c.Range);
                _ = text.Append(')');
                break;
            case LambdaExpr l:
                _ = text.Append("(=> (").Append(string.Join(" ", l.Parameters)).Append(") ");
                Write(text, l.Body);
                _ = text.Append(')');
                break;
        }
    }
}
