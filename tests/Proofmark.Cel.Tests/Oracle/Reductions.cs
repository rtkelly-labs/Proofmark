using Proofmark.Expressions;
using Proofmark.Values;
using static Proofmark.Expressions.TokenKind;

namespace Proofmark.Cel.Tests.Oracle;

internal sealed class Refused : Exception
{
    public Refused() { }
    public Refused(string message) : base(message) { }
    public Refused(string message, Exception innerException) : base(message, innerException) { }
    public Refused(Span span, string code) : base(code) => Span = span;

    public Span Span { get; }
}

/// <summary>Semantic values of completed productions. No calls to the subject parser or printer.</summary>
internal static class Reductions
{
    private sealed record Item(Expr Value, bool Optional);
    private sealed record Argument(Expr Value, Token? Label);
    internal sealed record Head(Token[] Parameters, Span Span);

    public static object Apply(string rule, object[] rhs, IReadOnlyList<Token> tokens, int end)
    {
        Token T(int i) => (Token)rhs[i];
        Expr E(int i) => (Expr)rhs[i];
        Span Through(Span from) => new(from.Start, tokens[end - 1].Span.End);
        var last = rhs.Length - 1;

        switch (rule)
        {
            case "Whole" or "Value" when rhs.Length == 2:
                var head = (Head)rhs[0];
                return new LambdaExpr(head.Parameters.Select(t => t.Text).ToArray(), E(1), Span.Cover(head.Span, E(1).Span));
            case "Expr" when rhs.Length == 5:
                return new CallExpr(null, "_?_:_", [E(0), E(2), E(4)], Span.Cover(E(0).Span, E(4).Span));
            case "Or" or "And" or "Rel" or "Add" or "Mul" when rhs.Length == 3:
                var op = T(1);
                return new CallExpr(null, op.Kind == In ? "@in" : $"_{op.Text}_", [E(0), E(2)],
                    Span.Cover(E(0).Span, E(2).Span))
                { OperatorSpan = op.Span };
            case "Unary" when rhs.Length == 2:
                var span = Span.Cover(T(0).Span, E(1).Span);
                if (T(0).Kind == Minus && end >= 2 && tokens[end - 2].Span == T(0).Span)
                {
                    var literal = tokens[end - 1];
                    if (literal.Kind == IntLiteral)
                    {
                        return new ConstantExpr(Value.Of(literal.Literal is IntValue n ? -n.Number : long.MinValue), span);
                    }

                    if (literal.Literal is DoubleValue d)
                    {
                        return new ConstantExpr(Value.Of(-d.Number), span);
                    }
                }
                return new CallExpr(null, T(0).Text + "_", [E(1)], span);
            case "Primary":
                if (T(0).Kind == OpenParen)
                {
                    return E(1);
                }

                var whole = Through(T(0).Span);
                if (T(0).Kind == OpenBracket)
                {
                    var items = rhs.Length == 2 ? [] : (List<Item>)rhs[1];
                    return new ListExpr(items.Select(x => x.Value).ToArray(), whole,
                        Enumerable.Range(0, items.Count).Where(i => items[i].Optional).ToArray());
                }
                if (T(0).Kind == OpenBrace)
                {
                    return new MapExpr(rhs.Length == 2 ? [] : (List<MapEntry>)rhs[1], whole);
                }

                if (T(0).Kind is Identifier or Dot)
                {
                    var name = T(T(0).Kind == Dot ? 1 : 0).Text;
                    if (rhs.Length > 2)
                    {
                        return Call(null, name, (List<Argument>)rhs[last - 1], whole);
                    }

                    return new IdentifierExpr(T(0).Kind == Dot ? "." + name : name, whole);
                }
                // Only the magnitude of long.MinValue can survive the shift guard without a value.
                return new ConstantExpr(T(0).Literal ?? Value.Of(long.MinValue), whole);
            case "Postfix" when rhs.Length > 1:
                var receiver = E(0);
                var extent = Through(receiver.Span);
                if (T(1).Kind == OpenBracket)
                {
                    return new CallExpr(null, last == 4 ? "_[?_]" : "_[_]", [receiver, E(last - 1)], extent);
                }

                if (rhs.Length == 3)
                {
                    return new SelectExpr(receiver, T(2).Text, false, extent);
                }

                if (T(2).Kind == Question)
                {
                    return new CallExpr(null, "_?._", [receiver, new ConstantExpr(Value.Of(T(3).Text), T(3).Span)], extent);
                }

                return Call(receiver, T(2).Text, (List<Argument>)rhs[4], extent);
            case "ListItem":
                return new Item(E(last), last == 1);
            case "MapEntry":
                return new MapEntry(E(last - 2), E(last)) { IsOptional = last == 3 };
            case "MapEntries":
                return Append<MapEntry>(rhs);
            case "ListItems":
                return Append<Item>(rhs);
            case "Argument":
                return new Argument(E(last), last == 0 ? null : T(0));
            case "ArgList":
                if (rhs[last] is Expr expression)
                {
                    rhs[last] = new Argument(expression, null);
                }

                return Append<Argument>(rhs);
            case "Args":
                return last < 0 ? new List<Argument>() : rhs[0];
            default:
                return rhs.Length == 1 ? rhs[0] : throw new InvalidOperationException(rule);
        }
    }

    private static List<T> Append<T>(object[] rhs)
    {
        var list = rhs.Length == 1 ? [] : (List<T>)rhs[0];
        list.Add((T)rhs[^1]);
        return list;
    }

    private static Expr Call(Expr? receiver, string function, List<Argument> args, Span span)
    {
        var labels = new List<string>();
        foreach (var arg in args)
        {
            if (arg.Label is Token token)
            {
                if (labels.Contains(token.Text))
                {
                    throw new Refused(token.Span, "PM0404");
                }

                labels.Add(token.Text);
            }
            else if (labels.Count > 0)
            {
                throw new Refused(arg.Value.Span, "PM0403");
            }
        }
        var values = args.Select(arg => arg.Value).ToArray();
        var call = new CallExpr(receiver, function, values, span, labels);
        if (receiver is null && function == "has")
        {
            if (labels.Count == 0 && values is [SelectExpr { IsTest: false } field])
            {
                return new SelectExpr(field.Operand, field.Field, true, span);
            }

            throw new Refused(span, "PM0402");
        }
        if (receiver is null)
        {
            return call;
        }

        // Each signature lists the number of bound variables and allowed number of bodies.
        var (variables, maxBodies) = function switch
        {
            "transformList" or "transformMap" => (2, 2),
            "existsOne" => (2, 1),
            "exists" or "all" => (values.Length == 3 ? 2 : 1, 1),
            "map" => (1, 2),
            "filter" or "exists_one" or "optMap" or "optFlatMap" => (1, 1),
            _ => (0, 0),
        };
        if (variables == 0)
        {
            return call;
        }

        var bodies = values.Length - variables;
        if (labels.Count != 0 || bodies < 1 || bodies > maxBodies ||
            values.Take(variables).Any(v => v is not IdentifierExpr id || id.Name[0] == '.'))
        {
            throw new Refused(span, "PM0401");
        }

        var first = (IdentifierExpr)values[0];
        var second = variables == 2 ? ((IdentifierExpr)values[1]).Name : "";
        if (second == first.Name)
        {
            throw new Refused(values[1].Span, "PM0411");
        }

        var acc = new IdentifierExpr("@result", span);
        Expr Lit(Value v) => new ConstantExpr(v, span);
        Expr Op(string name, params Expr[] children) => new CallExpr(null, name, children, span);
        Expr Optional(string name, params Expr[] children) => new CallExpr(new IdentifierExpr("optional", span), name, children, span);
        Expr If(Expr test, Expr yes) => Op("_?_:_", test, yes, acc);
        Expr Add(Expr item) => Op("_+_", acc, new ListExpr([item], span));
        var body = values[variables];
        var tail = values[^1];
        var yes = Lit(Value.True);
        var no = Lit(Value.False);
        var one = Lit(Value.Of(1L));
        Expr Filter(Expr step) => bodies == 2 ? If(body, step) : step;
        Expr Loop(Expr init, Expr guard, Expr step, Expr? final = null) =>
            new ComprehensionExpr(first.Name, receiver, "@result", init, guard, step, final ?? acc, call, span, second);
        return function switch
        {
            "all" => Loop(yes, Op("@not_strictly_false", acc), Op("_&&_", acc, body)),
            "exists" => Loop(no, Op("@not_strictly_false", Op("!_", acc)), Op("_||_", acc, body)),
            "existsOne" or "exists_one" => Loop(Lit(Value.Of(0L)), yes, If(body, Op("_+_", acc, one)), Op("_==_", acc, one)),
            "filter" => Loop(new ListExpr([], span), yes, If(body, Add(first))),
            "map" or "transformList" => Loop(new ListExpr([], span), yes, Filter(Add(tail))),
            "transformMap" => Loop(new MapExpr([], span), yes, Filter(Op("@mapInsert", acc, new IdentifierExpr(first.Name, span), tail))),
            "optMap" => Loop(Optional("none"), yes, Optional("of", body)),
            "optFlatMap" => Loop(Optional("none"), yes, body),
            _ => throw new InvalidOperationException(function),
        };
    }
}
