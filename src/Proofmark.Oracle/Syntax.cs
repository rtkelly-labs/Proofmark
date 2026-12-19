using Proofmark.Claims;
using Proofmark.Expressions;
using Proofmark.Values;
namespace Proofmark.Oracle;

internal enum Mode { Strict, Spec, Definition }
internal sealed record Fault(string Code, Span Span, Position Position);
internal sealed record ParseOutcome(Expr? Expression, IReadOnlyList<Fault> Diagnostics)
{
    public bool Succeeded => Expression != null;
    public static ParseOutcome From(Expr? expression, IEnumerable<Diagnostic> errors) =>
        new(expression, [.. errors.Select(static d => new Fault(d.Code, d.Span, d.Position))]);
}
internal interface ISyntaxParser
{
    ParseOutcome Parse(Source source, Mode mode);
}
internal sealed class ProductionSyntax : ISyntaxParser
{
    public ParseOutcome Parse(Source source, Mode mode)
    {
        var result = mode switch
        {
            Mode.Strict => Parser.Parse(source),
            Mode.Spec => SpecParser.Parse(source),
            Mode.Definition => SpecParser.ParseDefinitionValue(source),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        return ParseOutcome.From(result.Expression, result.Diagnostics);
    }
}
internal sealed class CelOracle(ISyntaxParser left, ISyntaxParser right)
{
    public int Trees { get; private set; }
    public int Refusals { get; private set; }
    public ParseOutcome Check(string text) => Check(new Source(text));
    public ParseOutcome Check(Source source, Mode mode = Mode.Strict)
    {
        var a = left.Parse(source, mode);
        var b = right.Parse(source, mode);
        if (a.Succeeded != b.Succeeded || !a.Diagnostics.SequenceEqual(b.Diagnostics) ||
            !Exact(a.Expression, b.Expression))
        {
            throw new InvalidOperationException($"{mode} {source.Line}:{source.Column} [{source.Text}] " +
                $"{left.GetType().Name} {Describe(a)} vs {right.GetType().Name} {Describe(b)}");
        }
        if (a.Succeeded)
        {
            Trees++;
        }
        else
        {
            Refusals++;
        }
        return a;
    }
    private static string Describe(ParseOutcome o) =>
        o.Expression is Expr e ? $"{e} {e.Span}" : string.Join(", ", o.Diagnostics.Select(static d => $"{d.Code} {d.Span}"));
    internal static bool Exact(Expr? a, Expr? b) => Equals(a, b) && Locations(a).SequenceEqual(Locations(b));
    private static IEnumerable<(Span, Span, ValueKind?, long)> Locations(Expr? root)
    {
        if (root == null)
        {
            yield break;
        }
        var work = new Stack<Expr>(); work.Push(root);
        while (work.TryPop(out var e))
        {
            var value = (e as ConstantExpr)?.Value;
            yield return (e.Span, (e as CallExpr)?.OperatorSpan ?? default, value?.Kind,
                value is DoubleValue d ? BitConverter.DoubleToInt64Bits(d.Number) : 0);
            switch (e)
            {
                case IdentifierExpr or ConstantExpr: break;
                case SelectExpr s: work.Push(s.Operand); break;
                case LambdaExpr l: work.Push(l.Body); break;
                case ListExpr l: foreach (var item in l.Elements) { work.Push(item); } break;
                case MapExpr m:
                    foreach (var item in m.Entries) { work.Push(item.Key); work.Push(item.Value); }
                    break;
                case CallExpr c:
                    if (c.Target != null)
                    {
                        work.Push(c.Target);
                    }
                    foreach (var arg in c.Arguments)
                    {
                        work.Push(arg);
                    }
                    break;
                case ComprehensionExpr c:
                    work.Push(c.Range);
                    work.Push(c.Initial);
                    work.Push(c.Condition);
                    work.Push(c.Step);
                    work.Push(c.Result);
                    work.Push(c.Macro);
                    break;
            }
        }
    }
}
