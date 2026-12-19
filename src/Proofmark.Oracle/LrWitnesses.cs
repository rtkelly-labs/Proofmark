using Proofmark.Expressions;
namespace Proofmark.Oracle;

internal sealed record WalkReport(int States, int StatesWithWitness, int Transitions, int TransitionsCovered, IReadOnlyList<string> Words);
internal sealed class LrWitnesses
{
    private static readonly string[] Samples =
    [
        "", "#", "x", "1", "1u", "1.5", "\"s\"", "b\"s\"", "true", "false", "null", "in",
        "+", "-", "*", "/", "%", "!", "==", "!=", "<", "<=", ">", ">=", "&&", "||",
        "?", ":", ".", ",", "(", ")", "[", "]", "{", "}", "=>", "=", "`a-b`",
    ];
    private static readonly TokenKind[] Alphabet =
    [
        TokenKind.End, TokenKind.Identifier, TokenKind.IntLiteral, TokenKind.UintLiteral, TokenKind.DoubleLiteral,
        TokenKind.StringLiteral, TokenKind.BytesLiteral, TokenKind.True, TokenKind.False, TokenKind.Null,
        TokenKind.In, TokenKind.Plus, TokenKind.Minus, TokenKind.Star, TokenKind.Slash, TokenKind.Percent,
        TokenKind.Bang, TokenKind.EqualEqual, TokenKind.BangEqual, TokenKind.Less, TokenKind.LessEqual,
        TokenKind.Greater, TokenKind.GreaterEqual, TokenKind.AndAnd, TokenKind.OrOr, TokenKind.Question,
        TokenKind.Colon, TokenKind.Dot, TokenKind.Comma, TokenKind.OpenParen, TokenKind.CloseParen,
        TokenKind.OpenBracket, TokenKind.CloseBracket, TokenKind.OpenBrace, TokenKind.CloseBrace,
        TokenKind.QuotedName,
    ];
    private enum Outcome { Error, Shifted, Accepted }
    private readonly record struct StepResult(int[] Stack, Outcome Outcome);
    private readonly FarkleMachine _machine;
    private readonly Dictionary<string, TokenKind[]> _minimal;
    private readonly Dictionary<int, (int[] Stack, List<TokenKind> Consumed)> _witnesses = [];
    private LrWitnesses(FarkleMachine machine)
    {
        _machine = machine;
        _minimal = Minimal();
    }
    public static WalkReport Walk(FarkleMachine machine) => new LrWitnesses(machine).Run();
    private WalkReport Run()
    {
        var used = new HashSet<Transition>();
        SortedSet<string> words = new(StringComparer.Ordinal);
        var seed = _minimal["Whole"];
        Simulate([.. seed], out var seedUsed);
        used.UnionWith(seedUsed);
        words.Add(Text(seed));
        bool progress = true;
        while (progress)
        {
            progress = false;
            foreach (var transition in _machine.Transitions)
            {
                if (transition.Symbol.IsRule || used.Contains(transition))
                {
                    continue;
                }
                var kinds = FindWitness(transition);
                Simulate(kinds, out var added);
                used.UnionWith(added);
                if (words.Add(Text(kinds)))
                {
                    progress = true;
                }
            }
        }
        return new WalkReport(_machine.Count, _witnesses.Count, _machine.Transitions.Count, used.Count, [.. words]);
    }
    private void Simulate(List<TokenKind> tokens, out HashSet<Transition> used)
    {
        used = [];
        var stack = new List<int> { 0 };
        for (int i = 0; ;)
        {
            var look = i < tokens.Count ? tokens[i] : TokenKind.End;
            var top = stack[^1];
            if (!_witnesses.ContainsKey(top))
            {
                _witnesses[top] = ([.. stack], [.. tokens.Take(i)]);
            }
            var action = _machine.Action(top, look);
            if (action.Kind == StepKind.Accept)
            {
                return;
            }
            if (action.Kind == StepKind.Shift)
            {
                used.Add(new Transition(top, new LrSym(null, look), action.Value));
                stack.Add(action.Value);
                i++;
                continue;
            }
            var rule = _machine.Rule(action.Value);
            int n = _machine.Arity(action.Value);
            stack.RemoveRange(stack.Count - n, n);
            var below = stack[^1];
            var target = _machine.Goto(below, rule);
            used.Add(new Transition(below, new LrSym(rule, default), target));
            stack.Add(target);
        }
    }
    private StepResult Step(int[] stack, TokenKind lookahead)
    {
        Span<int> initial = stackalloc int[512];
        var list = new StateStack(initial);
        foreach (var state in stack)
        {
            list.Push(state);
        }
        try
        {
            while (true)
            {
                var top = list.Top;
                if (!_machine.TryAction(top, lookahead, out var action))
                {
                    return new(list.ToArray(), Outcome.Error);
                }
                if (action.Kind == StepKind.Accept)
                {
                    return new(list.ToArray(), Outcome.Accepted);
                }
                if (action.Kind == StepKind.Shift)
                {
                    list.Push(action.Value);
                    return new(list.ToArray(), Outcome.Shifted);
                }
                var rule = _machine.Rule(action.Value);
                int n = _machine.Arity(action.Value);
                list.RemoveLast(n);
                var below = list.Top;
                var target = _machine.Goto(below, rule);
                list.Push(target);
            }
        }
        finally
        {
            list.Dispose();
        }
    }
    private List<TokenKind> Complete(int[] stack)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { StackKey(stack) };
        var queue = new Queue<(int[] Stack, List<TokenKind> Suffix)>();
        queue.Enqueue((stack, []));
        while (true)
        {
            var item = queue.Dequeue();
            foreach (var kind in Alphabet)
            {
                var step = Step(item.Stack, kind);
                if (step.Outcome == Outcome.Accepted)
                {
                    return item.Suffix;
                }
                if (step.Outcome != Outcome.Shifted || !seen.Add(StackKey(step.Stack)))
                {
                    continue;
                }
                queue.Enqueue((step.Stack, [.. item.Suffix, kind]));
            }
        }
    }
    private List<TokenKind> FindWitness(Transition transition)
    {
        var witness = _witnesses[transition.From];
        return [.. witness.Consumed, transition.Symbol.Kind, .. Complete(Step(witness.Stack, transition.Symbol.Kind).Stack)];
    }
    private Dictionary<string, TokenKind[]> Minimal()
    {
        var best = new Dictionary<string, TokenKind[]>(StringComparer.Ordinal);
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var rule in _machine.Rules)
            {
                List<TokenKind> yield = [];
                bool complete = true;
                foreach (var sym in rule.Rhs)
                {
                    if (sym is string name)
                    {
                        if (!best.TryGetValue(name, out var child))
                        {
                            complete = false;
                            break;
                        }
                        yield = [.. yield, .. child];
                    }
                    else
                    {
                        yield.Add((TokenKind)sym);
                    }
                }
                if (complete && (!best.TryGetValue(rule.Rule, out var current) || yield.Count < current.Length))
                {
                    best[rule.Rule] = [.. yield];
                    changed = true;
                }
            }
        }
        return best;
    }
    private static string Text(IEnumerable<TokenKind> kinds) =>
        string.Join(" ", kinds.Where(static k => k != TokenKind.End).Select(static k => Samples[(int)k]));
    private static string StackKey(int[] stack) => string.Join(",", stack);
}
