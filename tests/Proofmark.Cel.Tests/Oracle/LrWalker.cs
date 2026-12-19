using Proofmark.Expressions;

namespace Proofmark.Cel.Tests.Oracle;

/// <summary>Walks SLR(1) parse-table transitions over concrete token strings. For every automaton edge it constructs a
/// full strict-CEL expression that traverses the edge, completing prefixes with a bounded BFS over parser stacks.</summary>
internal sealed class LrWalker
{
    private readonly CelGrammar _grammar;
    private readonly LrAutomaton _lr;

    public Dictionary<int, (int[] Stack, List<TokenKind> Consumed)> Witnesses { get; } = [];
    public Dictionary<string, string> TransitionWitnesses { get; } = new(StringComparer.Ordinal);

    public LrWalker(CelGrammar grammar, LrAutomaton lr)
    {
        _grammar = grammar;
        _lr = lr;
    }

    public static string Sample(TokenKind kind) => kind switch
    {
        TokenKind.Identifier => "x",
        TokenKind.IntLiteral => "1",
        TokenKind.UintLiteral => "1u",
        TokenKind.DoubleLiteral => "1.5",
        TokenKind.StringLiteral => "\"s\"",
        TokenKind.BytesLiteral => "b\"s\"",
        TokenKind.True => "true",
        TokenKind.False => "false",
        TokenKind.Null => "null",
        TokenKind.In => "in",
        TokenKind.Plus => "+",
        TokenKind.Minus => "-",
        TokenKind.Star => "*",
        TokenKind.Slash => "/",
        TokenKind.Percent => "%",
        TokenKind.Bang => "!",
        TokenKind.EqualEqual => "==",
        TokenKind.BangEqual => "!=",
        TokenKind.Less => "<",
        TokenKind.LessEqual => "<=",
        TokenKind.Greater => ">",
        TokenKind.GreaterEqual => ">=",
        TokenKind.AndAnd => "&&",
        TokenKind.OrOr => "||",
        TokenKind.Question => "?",
        TokenKind.Colon => ":",
        TokenKind.Dot => ".",
        TokenKind.Comma => ",",
        TokenKind.OpenParen => "(",
        TokenKind.CloseParen => ")",
        TokenKind.OpenBracket => "[",
        TokenKind.CloseBracket => "]",
        TokenKind.OpenBrace => "{",
        TokenKind.CloseBrace => "}",
        TokenKind.QuotedName => "`a-b`",
        TokenKind.Assign => "=",
        TokenKind.Arrow => "=>",
        TokenKind.Unknown => "#",
        _ => string.Empty,
    };

    public static List<TokenKind> Kinds(string word)
        => Lexer.Tokenize(new Source(word)).Tokens.Where(static t => t.Kind != TokenKind.End).Select(static t => t.Kind).ToList();

    public static string Text(IEnumerable<TokenKind> tokens)
        => string.Join(" ", tokens.Where(static k => k != TokenKind.End).Select(Sample));

    private readonly record struct StepResult(int[] Stack, bool Shifted, bool Accepted, List<LrAutomaton.Transition> Events);

    private StepResult Step(int[] stack, TokenKind lookahead)
    {
        var list = new List<int>(stack);
        var events = new List<LrAutomaton.Transition>();
        for (var guard = 0; guard < 1000; guard++)
        {
            var top = list[^1];
            if (!_lr.Table.TryGetValue((top, lookahead), out var action))
            {
                return new StepResult([.. list], false, false, events);
            }

            switch (action.Kind)
            {
                case LrAutomaton.ActionKind.Accept:
                    return new StepResult([.. list], false, true, events);
                case LrAutomaton.ActionKind.Shift:
                    events.Add(new LrAutomaton.Transition(top, new LrAutomaton.LrSym(null, lookahead), action.Value));
                    list.Add(action.Value);
                    return new StepResult([.. list], true, false, events);
                case LrAutomaton.ActionKind.Reduce:
                    {
                        var rule = _lr.ProductionRule(action.Value);
                        var count = _lr.RhsCount(action.Value);
                        if (list.Count - 1 < count)
                        {
                            return new StepResult([.. list], false, false, events);
                        }

                        list.RemoveRange(list.Count - count, count);
                        var below = list[^1];
                        if (!_lr.Gotos.TryGetValue((below, rule), out var next))
                        {
                            return new StepResult([.. list], false, false, events);
                        }

                        events.Add(new LrAutomaton.Transition(below, new LrAutomaton.LrSym(rule, default), next));
                        list.Add(next);
                        break;
                    }
            }
        }

        return new StepResult([.. list], false, false, events);
    }

    private static readonly TokenKind[] Alphabet =
    [
        TokenKind.End,
        TokenKind.Identifier, TokenKind.IntLiteral, TokenKind.UintLiteral, TokenKind.DoubleLiteral,
        TokenKind.StringLiteral, TokenKind.BytesLiteral, TokenKind.True, TokenKind.False, TokenKind.Null,
        TokenKind.In, TokenKind.Plus, TokenKind.Minus, TokenKind.Star, TokenKind.Slash, TokenKind.Percent,
        TokenKind.Bang, TokenKind.EqualEqual, TokenKind.BangEqual, TokenKind.Less, TokenKind.LessEqual,
        TokenKind.Greater, TokenKind.GreaterEqual, TokenKind.AndAnd, TokenKind.OrOr, TokenKind.Question,
        TokenKind.Colon, TokenKind.Dot, TokenKind.Comma, TokenKind.OpenParen, TokenKind.CloseParen,
        TokenKind.OpenBracket, TokenKind.CloseBracket, TokenKind.OpenBrace, TokenKind.CloseBrace,
        TokenKind.QuotedName,
    ];

    private List<TokenKind>? Complete(int[] stack, int maxTokens = 24, int maxNodes = 60000)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { StackKey(stack) };
        var queue = new Queue<(int[] Stack, List<TokenKind> Suffix)>();
        queue.Enqueue((stack, []));
        var nodes = 0;
        while (queue.Count > 0 && nodes++ < maxNodes)
        {
            var (cur, suffix) = queue.Dequeue();
            if (suffix.Count >= maxTokens)
            {
                continue;
            }

            foreach (var kind in Alphabet)
            {
                var step = Step(cur, kind);
                if (step.Accepted)
                {
                    return suffix;
                }

                if (!step.Shifted)
                {
                    continue;
                }

                var nextKey = StackKey(step.Stack);
                if (!visited.Add(nextKey))
                {
                    continue;
                }

                List<TokenKind> nextSuffix = [.. suffix, kind];
                queue.Enqueue((step.Stack, nextSuffix));
            }
        }

        return null;
    }

    private static string StackKey(int[] stack) => string.Join(",", stack);

    private bool SimulateWithEvents(List<TokenKind> tokens, out HashSet<string> used, out bool accepted, out List<TokenKind>? witnessWord, bool recordWitnesses)
    {
        used = new HashSet<string>(StringComparer.Ordinal);
        var stack = new List<int> { 0 };
        var i = 0;
        var steps = 0;
        while (steps++ < 5000)
        {
            var look = i < tokens.Count ? tokens[i] : TokenKind.End;
            var top = stack[^1];
            if (recordWitnesses && !Witnesses.ContainsKey(top))
            {
                Witnesses[top] = ([.. stack], [.. tokens.Take(i)]);
            }

            if (!_lr.Table.TryGetValue((top, look), out var action))
            {
                accepted = false;
                witnessWord = null;
                return false;
            }

            switch (action.Kind)
            {
                case LrAutomaton.ActionKind.Accept:
                    accepted = true;
                    witnessWord = [.. tokens];
                    return true;
                case LrAutomaton.ActionKind.Shift:
                    used.Add(LrAutomaton.TransitionKey(top, new LrAutomaton.LrSym(null, look), action.Value));
                    stack.Add(action.Value);
                    i++;
                    break;
                case LrAutomaton.ActionKind.Reduce:
                    {
                        var rule = _lr.ProductionRule(action.Value);
                        var count = _lr.RhsCount(action.Value);
                        if (stack.Count - 1 < count)
                        {
                            accepted = false;
                            witnessWord = null;
                            return false;
                        }

                        stack.RemoveRange(stack.Count - count, count);
                        var below = stack[^1];
                        if (!_lr.Gotos.TryGetValue((below, rule), out var next))
                        {
                            accepted = false;
                            witnessWord = null;
                            return false;
                        }

                        used.Add(LrAutomaton.TransitionKey(below, new LrAutomaton.LrSym(rule, default), next));
                        stack.Add(next);
                        break;
                    }
            }
        }

        accepted = false;
        witnessWord = null;
        return false;
    }

    public sealed record WalkReport(
        int StatesTotal,
        int StatesWithWitness,
        int TransitionsTotal,
        int TransitionsCoveredBySeeds,
        int TransitionsCovered,
        int WitnessWords,
        int WitnessesParseAccepted,
        int WitnessesRoundTrip,
        long MaxAllocBytes,
        int MaxDepth,
        int MaxTokenLength,
        List<string> Failures);

    public WalkReport Walk(IEnumerable<string> seedWords, Func<string, ParseOutcome> verify)
    {
        var allUsed = new HashSet<string>(StringComparer.Ordinal);
        var acceptedWords = new HashSet<string>(StringComparer.Ordinal);
        var seedUsed = new HashSet<string>(StringComparer.Ordinal);
        var failures = new List<string>();

        void Seed(string word)
        {
            var kinds = Kinds(word);
            SimulateWithEvents(kinds, out var used, out var ok, out _, recordWitnesses: true);
            if (!ok)
            {
                failures.Add("seed SLR reject: " + word);
                return;
            }

            seedUsed.UnionWith(used);
            allUsed.UnionWith(used);
            acceptedWords.Add(word);
        }

        foreach (var word in seedWords)
        {
            Seed(word);
        }

        foreach (var tr in _lr.Transitions)
        {
            var key = LrAutomaton.TransitionKey(tr);
            if (allUsed.Contains(key))
            {
                continue;
            }

            var word = FindWitness(tr);
            if (word is null)
            {
                failures.Add($"uncovered transition {key}");
                continue;
            }

            var kinds = Kinds(word);
            SimulateWithEvents(kinds, out var used, out var ok, out _, recordWitnesses: true);
            if (!ok || !used.Contains(key))
            {
                failures.Add($"witness failed for {key}: {word}");
                continue;
            }

            acceptedWords.Add(word);
            allUsed.UnionWith(used);
            TransitionWitnesses[key] = word;
        }

        var parseAccepted = 0;
        var roundTrip = 0;
        long maxAlloc = 0;
        var maxDepth = 0;
        var maxTokens = 0;
        foreach (var word in acceptedWords)
        {
            maxTokens = Math.Max(maxTokens, Kinds(word).Count);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var parsed = verify(word);
            var after = GC.GetAllocatedBytesForCurrentThread();
            maxAlloc = Math.Max(maxAlloc, after - before);
            if (!parsed.Succeeded)
            {
                failures.Add("Parser rejected witness: " + word);
                continue;
            }

            parseAccepted++;
            maxDepth = Math.Max(maxDepth, parsed.Expression!.Depth);
            var printed = Printer.Print(parsed.Expression);
            var reparsed = verify(printed);
            if (reparsed.Succeeded && reparsed.Expression!.Equals(parsed.Expression))
            {
                roundTrip++;
            }
            else
            {
                failures.Add("witness round-trip failed: " + word + " -> " + printed);
            }
        }

        return new WalkReport(_lr.States.Count, Witnesses.Count, _lr.Transitions.Count, seedUsed.Count, allUsed.Count,
            acceptedWords.Count, parseAccepted, roundTrip, maxAlloc, maxDepth, maxTokens, failures);
    }

    private string? FindWitness(LrAutomaton.Transition tr)
    {
        if (!Witnesses.TryGetValue(tr.From, out var witness))
        {
            return null;
        }

        if (!tr.Symbol.IsRule)
        {
            var step = Step(witness.Stack, tr.Symbol.Kind);
            if (!step.Shifted)
            {
                return null;
            }

            if (!step.Events.Any(e => LrAutomaton.TransitionKey(e) == LrAutomaton.TransitionKey(tr)))
            {
                return null;
            }

            var suffix = Complete(step.Stack);
            if (suffix is null)
            {
                return null;
            }

            return Text([.. witness.Consumed, tr.Symbol.Kind, .. suffix]);
        }

        var rule = tr.Symbol.Rule!;
        if (!_grammar.ByRule.TryGetValue(rule, out var prods))
        {
            return null;
        }

        var candidates = new List<List<string>>();
        foreach (var p in prods)
        {
            candidates.Add(_grammar.MinimalTokensForProduction(p));
        }

        var random = new SampleSequence(17 + tr.From * 31 + tr.To);
        for (var n = 0; n < 8; n++)
        {
            candidates.Add(_grammar.RandomRuleWord(rule, random, 16));
        }

        var targetKey = LrAutomaton.TransitionKey(tr);
        foreach (var candidateTokens in candidates)
        {
            foreach (var look in Alphabet)
            {
                var combined = new List<string>(candidateTokens) { Sample(look) };
                var kinds = Kinds(string.Join(" ", combined));
                var stack = (int[])witness.Stack.Clone();
                var consumed = new List<TokenKind>();
                var hit = false;
                var idx = 0;
                while (idx < kinds.Count && !hit)
                {
                    var lookahead = kinds[idx];
                    while (true)
                    {
                        var step = Step(stack, lookahead);
                        foreach (var e in step.Events)
                        {
                            if (LrAutomaton.TransitionKey(e) == targetKey)
                            {
                                hit = true;
                            }
                        }

                        stack = step.Stack;
                        if (hit)
                        {
                            break;
                        }

                        if (step.Shifted || step.Accepted)
                        {
                            if (step.Shifted)
                            {
                                consumed.Add(lookahead);
                                idx++;
                            }
                            else
                            {
                                idx = kinds.Count;
                            }

                            break;
                        }

                        // Error: no table action; stop this candidate.
                        idx = kinds.Count;
                        break;
                    }
                }

                if (hit)
                {
                    var suffix = Complete(stack);
                    if (suffix is not null)
                    {
                        return Text([.. witness.Consumed, .. consumed, .. suffix]);
                    }
                }
            }
        }

        return null;
    }
}
