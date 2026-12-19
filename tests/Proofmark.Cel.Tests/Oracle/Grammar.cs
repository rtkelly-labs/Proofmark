using Proofmark.Expressions;

namespace Proofmark.Cel.Tests.Oracle;

/// <summary>
/// A small, hand-written grammar model of strict CEL's surface syntax. Paths through
/// the productions (Tribble-style production k-paths) synthesize CEL texts, and the same grammar builds an SLR(1)
/// automaton used to measure token/token-kind state transition reachability of the independent grammar.
/// </summary>
internal sealed class CelGrammar
{
    internal readonly record struct Sym(string? Rule, TokenKind Kind, string Sample)
    {
        public bool IsRule => Rule is not null;
        public override string ToString() => IsRule ? "<" + Rule + ">" : Kind + ":'" + Sample + "'";
    }

    internal sealed class Production(int id, string rule, Sym[] rhs)
    {
        public int Id { get; } = id;
        public string Rule { get; } = rule;
        public Sym[] Rhs { get; } = rhs;
        public override string ToString() => $"{Rule} -> {(Rhs.Length == 0 ? "ε" : string.Join(" ", Rhs))}";
    }

    public List<Production> Productions { get; } = [];
    public Dictionary<string, List<Production>> ByRule { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Nonterminals { get; } = new(StringComparer.Ordinal);

    private static Sym N(string rule) => new(rule, default, string.Empty);
    private static Sym T(TokenKind kind, string sample) => new(null, kind, sample);

    private Production Add(string rule, params Sym[] rhs)
    {
        var p = new Production(Productions.Count, rule, rhs);
        Productions.Add(p);
        Nonterminals.Add(rule);
        if (!ByRule.TryGetValue(rule, out var list))
        {
            ByRule[rule] = list = [];
        }

        list.Add(p);
        return p;
    }

    // Private grammar terminal, never emitted by the CEL lexer.
    public const TokenKind Label = (TokenKind)100;

    public static CelGrammar Build(bool rooted = true, bool spec = false, bool definition = false)
    {
        var g = new CelGrammar();
        var ident = T(TokenKind.Identifier, "x");
        var field = T(TokenKind.Identifier, "f");
        var fn = T(TokenKind.Identifier, "fn");

        // Whole expression; the parser's EOF check is the augmented rule's accept action.
        g.Add("Whole", N("Expr"));

        g.Add("Expr", N("Or"));
        g.Add("Expr", N("Or"), T(TokenKind.Question, "?"), N("Or"), T(TokenKind.Colon, ":"), N("Expr"));

        g.Add("Or", N("And"));
        g.Add("Or", N("Or"), T(TokenKind.OrOr, "||"), N("And"));
        g.Add("And", N("Rel"));
        g.Add("And", N("And"), T(TokenKind.AndAnd, "&&"), N("Rel"));

        g.Add("Rel", N("Add"));
        g.Add("Rel", N("Rel"), T(TokenKind.EqualEqual, "=="), N("Add"));
        g.Add("Rel", N("Rel"), T(TokenKind.BangEqual, "!="), N("Add"));
        g.Add("Rel", N("Rel"), T(TokenKind.Less, "<"), N("Add"));
        g.Add("Rel", N("Rel"), T(TokenKind.LessEqual, "<="), N("Add"));
        g.Add("Rel", N("Rel"), T(TokenKind.Greater, ">"), N("Add"));
        g.Add("Rel", N("Rel"), T(TokenKind.GreaterEqual, ">="), N("Add"));
        g.Add("Rel", N("Rel"), T(TokenKind.In, "in"), N("Add"));

        g.Add("Add", N("Mul"));
        g.Add("Add", N("Add"), T(TokenKind.Plus, "+"), N("Mul"));
        g.Add("Add", N("Add"), T(TokenKind.Minus, "-"), N("Mul"));
        g.Add("Mul", N("Unary"));
        g.Add("Mul", N("Mul"), T(TokenKind.Star, "*"), N("Unary"));
        g.Add("Mul", N("Mul"), T(TokenKind.Slash, "/"), N("Unary"));
        g.Add("Mul", N("Mul"), T(TokenKind.Percent, "%"), N("Unary"));
        g.Add("Unary", N("Postfix"));
        g.Add("Unary", T(TokenKind.Bang, "!"), N("Unary"));
        g.Add("Unary", T(TokenKind.Minus, "-"), N("Unary"));

        g.Add("Postfix", N("Primary"));
        g.Add("Postfix", N("Postfix"), T(TokenKind.Dot, "."), N("Field"));
        g.Add("Postfix", N("Postfix"), T(TokenKind.Dot, "."), T(TokenKind.Question, "?"), N("Field"));
        g.Add("Postfix", N("Postfix"), T(TokenKind.Dot, "."), fn, T(TokenKind.OpenParen, "("), N("Args"), T(TokenKind.CloseParen, ")"));
        g.Add("Postfix", N("Postfix"), T(TokenKind.OpenBracket, "["), N("Expr"), T(TokenKind.CloseBracket, "]"));
        g.Add("Postfix", N("Postfix"), T(TokenKind.OpenBracket, "["), T(TokenKind.Question, "?"), N("Expr"), T(TokenKind.CloseBracket, "]"));

        g.Add("Field", field);
        g.Add("Field", T(TokenKind.QuotedName, "`a-b`"));

        g.Add("Primary", T(TokenKind.IntLiteral, "1"));
        g.Add("Primary", T(TokenKind.UintLiteral, "1u"));
        g.Add("Primary", T(TokenKind.DoubleLiteral, "1.5"));
        g.Add("Primary", T(TokenKind.StringLiteral, "\"s\""));
        g.Add("Primary", T(TokenKind.BytesLiteral, "b\"s\""));
        g.Add("Primary", T(TokenKind.True, "true"));
        g.Add("Primary", T(TokenKind.False, "false"));
        g.Add("Primary", T(TokenKind.Null, "null"));
        g.Add("Primary", ident);
        g.Add("Primary", fn, T(TokenKind.OpenParen, "("), N("Args"), T(TokenKind.CloseParen, ")"));
        g.Add("Primary", T(TokenKind.Dot, "."), ident);
        if (rooted)
        {
            g.Add("Primary", T(TokenKind.Dot, "."), fn, T(TokenKind.OpenParen, "("), N("Args"), T(TokenKind.CloseParen, ")"));
        }
        g.Add("Primary", T(TokenKind.OpenParen, "("), N("Expr"), T(TokenKind.CloseParen, ")"));
        g.Add("Primary", T(TokenKind.OpenBracket, "["), T(TokenKind.CloseBracket, "]"));
        g.Add("Primary", T(TokenKind.OpenBracket, "["), N("ListItems"), T(TokenKind.CloseBracket, "]"));
        g.Add("Primary", T(TokenKind.OpenBracket, "["), N("ListItems"), T(TokenKind.Comma, ","), T(TokenKind.CloseBracket, "]"));
        g.Add("Primary", T(TokenKind.OpenBrace, "{"), T(TokenKind.CloseBrace, "}"));
        g.Add("Primary", T(TokenKind.OpenBrace, "{"), N("MapEntries"), T(TokenKind.CloseBrace, "}"));
        g.Add("Primary", T(TokenKind.OpenBrace, "{"), N("MapEntries"), T(TokenKind.Comma, ","), T(TokenKind.CloseBrace, "}"));

        g.Add("ListItems", N("ListItem"));
        g.Add("ListItems", N("ListItems"), T(TokenKind.Comma, ","), N("ListItem"));
        g.Add("ListItem", N("Expr"));
        g.Add("ListItem", T(TokenKind.Question, "?"), N("Expr"));

        g.Add("MapEntries", N("MapEntry"));
        g.Add("MapEntries", N("MapEntries"), T(TokenKind.Comma, ","), N("MapEntry"));
        g.Add("MapEntry", N("Expr"), T(TokenKind.Colon, ":"), N("Expr"));
        g.Add("MapEntry", T(TokenKind.Question, "?"), N("Expr"), T(TokenKind.Colon, ":"), N("Expr"));

        g.Add("Args");
        g.Add("Args", N("ArgList"));
        g.Add("Args", N("ArgList"), T(TokenKind.Comma, ","));
        var argument = N(spec ? "Argument" : "Expr");
        g.Add("ArgList", argument);
        g.Add("ArgList", N("ArgList"), T(TokenKind.Comma, ","), argument);
        if (spec)
        {
            // The spec scanner collapses a complete parameter head through => into one terminal.
            g.Add("Argument", N("Value"));
            g.Add("Argument", T(Label, "key"), T(TokenKind.Colon, ":"), N("Value"));
            g.Add("Value", N("Expr"));
            g.Add("Value", T(TokenKind.Arrow, "x =>"), N("Expr"));
            if (definition)
            {
                g.Add("Whole", T(TokenKind.Arrow, "x =>"), N("Expr"));
            }
        }

        return g;
    }

    public bool IsRule(Sym sym) => sym.IsRule && Nonterminals.Contains(sym.Rule!);

    // Production adjacency used for k-paths: parent production p has an edge to each alternative q of every
    // nonterminal that appears in p's right-hand side.
    public List<Production> Children(Production p)
    {
        var result = new List<Production>();
        var seen = new HashSet<int>();
        foreach (var sym in p.Rhs)
        {
            if (sym.IsRule && ByRule.TryGetValue(sym.Rule!, out var alts))
            {
                foreach (var q in alts)
                {
                    if (seen.Add(q.Id))
                    {
                        result.Add(q);
                    }
                }
            }
        }

        return result;
    }

    // ---------------------------------------------------------------------
    // Minimal terminal yields and forced-chain materialization for k-paths
    // ---------------------------------------------------------------------

    private Dictionary<string, Production>? _minimalChoice;
    private Dictionary<string, List<string>>? _minimalTokens;

    private void BuildMinimal()
    {
        if (_minimalChoice is not null)
        {
            return;
        }

        var costs = Nonterminals.ToDictionary(static r => r, static _ => int.MaxValue, StringComparer.Ordinal);
        var choices = new Dictionary<string, Production>(StringComparer.Ordinal);
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var p in Productions)
            {
                var cost = 0;
                var ok = true;
                foreach (var sym in p.Rhs)
                {
                    if (sym.IsRule)
                    {
                        if (!costs.TryGetValue(sym.Rule!, out var child) || child == int.MaxValue)
                        {
                            ok = false;
                            break;
                        }

                        cost += child;
                    }
                    else
                    {
                        cost += 1;
                    }
                }

                if (ok && cost < costs[p.Rule])
                {
                    costs[p.Rule] = cost;
                    choices[p.Rule] = p;
                    changed = true;
                }
            }
        }

        _minimalChoice = choices;
        _minimalTokens = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var rule in Nonterminals)
        {
            var tokens = new List<string>();
            if (choices.TryGetValue(rule, out var chosen))
            {
                EmitMinimal(chosen, tokens);
            }

            _minimalTokens[rule] = tokens;
        }
    }

    private void EmitMinimal(Production p, List<string> tokens)
    {
        foreach (var sym in p.Rhs)
        {
            if (sym.IsRule)
            {
                if (_minimalChoice!.TryGetValue(sym.Rule!, out var chosen))
                {
                    EmitMinimal(chosen, tokens);
                }
            }
            else
            {
                tokens.Add(sym.Sample);
            }
        }
    }

    public List<string> MinimalTokens(string rule)
    {
        BuildMinimal();
        return [.. _minimalTokens![rule]];
    }

    public List<string> MinimalTokensForProduction(Production p)
    {
        BuildMinimal();
        var tokens = new List<string>();
        foreach (var sym in p.Rhs)
        {
            if (sym.IsRule)
            {
                foreach (var word in _minimalTokens![sym.Rule!]) { tokens.Add(word); }
            }
            else
            {
                tokens.Add(sym.Sample);
            }
        }

        return tokens;
    }

    private void EmitForced(Production p, IReadOnlyList<Production> chain, int at, List<string> tokens)
    {
        var nextRule = at + 1 < chain.Count ? chain[at + 1].Rule : null;
        var forced = false;
        foreach (var sym in p.Rhs)
        {
            if (sym.IsRule)
            {
                if (!forced && nextRule is not null && string.Equals(sym.Rule, nextRule, StringComparison.Ordinal))
                {
                    forced = true;
                    EmitForced(chain[at + 1], chain, at + 1, tokens);
                }
                else
                {
                    foreach (var word in MinimalTokens(sym.Rule!)) { tokens.Add(word); }
                }
            }
            else
            {
                tokens.Add(sym.Sample);
            }
        }

        if (nextRule is not null && !forced)
        {
            throw new InvalidOperationException($"production {p} does not contain {nextRule}");
        }
    }

    public List<string> MaterializeChain(IReadOnlyList<Production> chain)
    {
        var tokens = new List<string>();
        EmitForced(chain[0], chain, 0, tokens);
        return tokens;
    }

    // BFS through production adjacency from Whole productions to target, returning the chain.
    public List<Production> ContextTo(Production target)
    {
        var start = ByRule["Whole"];
        var queue = new Queue<Production>();
        var parent = new Dictionary<int, Production?>();
        foreach (var p in start)
        {
            if (!parent.ContainsKey(p.Id))
            {
                parent[p.Id] = null;
                queue.Enqueue(p);
            }
        }

        if (parent.ContainsKey(target.Id))
        {
            return [target];
        }

        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            foreach (var q in Children(p))
            {
                if (parent.ContainsKey(q.Id))
                {
                    continue;
                }

                parent[q.Id] = p;
                if (q.Id == target.Id)
                {
                    var chain = new List<Production>();
                    Production? cur = q;
                    while (cur is not null)
                    {
                        chain.Add(cur);
                        cur = parent[cur.Id];
                    }

                    chain.Reverse();
                    return chain;
                }

                queue.Enqueue(q);
            }
        }

        throw new InvalidOperationException($"no context for production {target}");
    }

    public readonly record struct KPathReport(
        int K,
        int PathCount,
        int CoveredProductions,
        List<(string Word, List<string> Tokens)> Words);

    public KPathReport WalkKPaths(int k)
    {
        var words = new LinkedHashSet<string>();
        var wordTokens = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var pathCount = 0;
        var covered = new HashSet<int>();

        void Visit(List<Production> prefix)
        {
            if (prefix.Count == k)
            {
                pathCount++;
                var context = ContextTo(prefix[0]);
                var chain = new List<Production>(context);
                for (var i = 1; i < prefix.Count; i++)
                {
                    chain.Add(prefix[i]);
                }

                var tokens = MaterializeChain(chain);
                foreach (var p in prefix)
                {
                    covered.Add(p.Id);
                }

                var word = string.Join(" ", tokens);
                if (words.Add(word))
                {
                    wordTokens[word] = tokens;
                }

                return;
            }

            var tail = prefix[^1];
            foreach (var child in Children(tail))
            {
                List<Production> next = [.. prefix, child];
                Visit(next);
            }
        }

        foreach (var p in Productions)
        {
            Visit([p]);
        }

        return new KPathReport(k, pathCount, covered.Count, words.Select(word => (word, wordTokens[word])).ToList());
    }

    public List<string> RandomRuleWord(string rule, SampleSequence random, int maxExpansions = 12)
    {
        var tokens = new List<string>();
        var budget = maxExpansions;
        void Expand(string r, int depth)
        {
            if (budget <= 0 || depth > 8)
            {
                foreach (var word in MinimalTokens(r)) { tokens.Add(word); }
                return;
            }

            var alts = ByRule[r];
            var p = alts[random.Next(alts.Count)];
            if (depth >= 5 && alts.Any(a => a.Rhs.All(s => !s.IsRule)))
            {
                var flat = alts.Where(a => a.Rhs.All(s => !s.IsRule)).ToArray();
                p = flat[random.Next(flat.Length)];
            }

            budget--;
            foreach (var sym in p.Rhs)
            {
                if (sym.IsRule)
                {
                    Expand(sym.Rule!, depth + 1);
                }
                else
                {
                    tokens.Add(sym.Sample);
                }
            }
        }

        Expand(rule, 0);
        return tokens;
    }

    private sealed class LinkedHashSet<T> : IEnumerable<T>
        where T : notnull
    {
        private readonly HashSet<T> _seen = [];
        private readonly List<T> _order = [];
        public int Count => _order.Count;

        public bool Add(T item)
        {
            if (!_seen.Add(item))
            {
                return false;
            }

            _order.Add(item);
            return true;
        }

        public IEnumerator<T> GetEnumerator() => _order.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
