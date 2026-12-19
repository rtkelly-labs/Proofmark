using Proofmark.Expressions;

namespace Proofmark.Cel.Tests.Oracle;

/// <summary>
/// SLR(1) automaton built from <see cref="CelGrammar"/>. The oracle uses its canonical item-set collection to walk
/// LR state transitions, and its parse simulation to check that generated strings follow the table without conflicts.
/// </summary>
internal sealed class LrAutomaton
{
    internal readonly record struct LrSym(string? Rule, TokenKind Kind)
    {
        public bool IsRule => Rule is not null;
        public override string ToString() => Rule is not null ? "<" + Rule + ">" : Kind.ToString();
    }

    internal readonly record struct Item(int Prod, int Dot);

    internal enum ActionKind { Shift, Reduce, Accept }

    internal readonly record struct Action(ActionKind Kind, int Value)
    {
        public override string ToString() => Kind switch
        {
            ActionKind.Shift => "s" + Value,
            ActionKind.Reduce => "r" + Value,
            _ => "acc",
        };
    }

    internal sealed record Transition(int From, LrSym Symbol, int To);

    private readonly List<CelGrammar.Production> _all = [];
    private readonly Dictionary<string, CelGrammar.Production[]> _byRule = new(StringComparer.Ordinal);
    private readonly Dictionary<int, LrSym[]> _rhs = [];
    private readonly int _startProd;

    public List<HashSet<Item>> States { get; } = [];
    public List<Transition> Transitions { get; } = [];
    public Dictionary<(int State, TokenKind Kind), Action> Table { get; } = [];
    public Dictionary<(int State, string Rule), int> Gotos { get; } = [];
    public List<string> Conflicts { get; } = [];

    public LrAutomaton(CelGrammar grammar)
    {
        _all = [.. grammar.Productions];
        // Append the augmented production Whole' -> Whole.
        _all.Add(new CelGrammar.Production(_all.Count, "Whole'", [new CelGrammar.Sym("Whole", default, "")]));
        _startProd = _all.Count - 1;
        foreach (var p in _all)
        {
            if (!_byRule.TryGetValue(p.Rule, out var list))
            {
                _byRule[p.Rule] = list = [];
            }

            var copy = list.Append(p).ToArray();
            _byRule[p.Rule] = copy;
            _rhs[p.Id] = p.Rhs.Select(static s => s.IsRule ? new LrSym(s.Rule, default) : new LrSym(null, s.Kind)).ToArray();
        }

        BuildStates();
        BuildTable();
    }

    private static string Key(HashSet<Item> items)
        => string.Join(";", items.OrderBy(static i => i.Prod).ThenBy(static i => i.Dot).Select(static i => $"{i.Prod},{i.Dot}"));

    private HashSet<Item> Closure(IEnumerable<Item> seed)
    {
        var set = new HashSet<Item>(seed);
        var queue = new Queue<Item>(set);
        while (queue.Count > 0)
        {
            var item = queue.Dequeue();
            var rhs = _rhs[item.Prod];
            if (item.Dot < rhs.Length && rhs[item.Dot].IsRule)
            {
                var rule = rhs[item.Dot].Rule!;
                if (_byRule.TryGetValue(rule, out var prods))
                {
                    foreach (var p in prods)
                    {
                        var added = new Item(p.Id, 0);
                        if (set.Add(added))
                        {
                            queue.Enqueue(added);
                        }
                    }
                }
            }
        }

        return set;
    }

    private void BuildStates()
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var start = Closure([new Item(_startProd, 0)]);
        States.Add(start);
        index[Key(start)] = 0;
        var queue = new Queue<int>();
        queue.Enqueue(0);
        while (queue.Count > 0)
        {
            var state = queue.Dequeue();
            var items = States[state];
            var moves = new Dictionary<LrSym, List<Item>>();
            foreach (var item in items)
            {
                var rhs = _rhs[item.Prod];
                if (item.Dot >= rhs.Length)
                {
                    continue;
                }

                var sym = rhs[item.Dot];
                if (!moves.TryGetValue(sym, out var list))
                {
                    moves[sym] = list = [];
                }

                list.Add(new Item(item.Prod, item.Dot + 1));
            }

            foreach (var (sym, nextItems) in moves)
            {
                var closure = Closure(nextItems);
                var key = Key(closure);
                if (!index.TryGetValue(key, out var target))
                {
                    target = States.Count;
                    States.Add(closure);
                    index[key] = target;
                    queue.Enqueue(target);
                }

                Transitions.Add(new Transition(state, sym, target));
            }
        }
    }

    private void BuildTable()
    {
        // FIRST, nullable, FOLLOW over TokenKind terminals.
        var nullable = new HashSet<string>(StringComparer.Ordinal);
        var first = new Dictionary<string, HashSet<TokenKind>>(StringComparer.Ordinal);
        foreach (var rule in _byRule.Keys)
        {
            first[rule] = [];
        }

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var p in _all)
            {
                var allNullable = true;
                foreach (var sym in p.Rhs)
                {
                    if (sym.IsRule)
                    {
                        if (first.TryGetValue(sym.Rule!, out var f))
                        {
                            var beforeFirst = first[p.Rule].Count;
                            first[p.Rule].UnionWith(f);
                            if (first[p.Rule].Count != beforeFirst)
                            {
                                changed = true;
                            }
                        }

                        if (!nullable.Contains(sym.Rule!))
                        {
                            allNullable = false;
                            break;
                        }
                    }
                    else
                    {
                        if (first[p.Rule].Add(sym.Kind))
                        {
                            changed = true;
                        }

                        allNullable = false;
                        break;
                    }
                }

                if (allNullable && nullable.Add(p.Rule))
                {
                    changed = true;
                }
            }
        }

        var follow = new Dictionary<string, HashSet<TokenKind>>(StringComparer.Ordinal);
        foreach (var rule in _byRule.Keys)
        {
            follow[rule] = [];
        }

        follow["Whole'"].Add(TokenKind.End);
        changed = true;
        while (changed)
        {
            changed = false;
            foreach (var p in _all)
            {
                for (var i = 0; i < p.Rhs.Length; i++)
                {
                    var sym = p.Rhs[i];
                    if (!sym.IsRule)
                    {
                        continue;
                    }

                    var suffixNullable = true;
                    for (var j = i + 1; j < p.Rhs.Length; j++)
                    {
                        var next = p.Rhs[j];
                        if (next.IsRule)
                        {
                            if (first.TryGetValue(next.Rule!, out var f))
                            {
                                var beforeFollow = follow[sym.Rule!].Count;
                                follow[sym.Rule!].UnionWith(f);
                                if (follow[sym.Rule!].Count != beforeFollow)
                                {
                                    changed = true;
                                }
                            }

                            if (!nullable.Contains(next.Rule!))
                            {
                                suffixNullable = false;
                                break;
                            }
                        }
                        else
                        {
                            if (follow[sym.Rule!].Add(next.Kind))
                            {
                                changed = true;
                            }

                            suffixNullable = false;
                            break;
                        }
                    }

                    if (suffixNullable)
                    {
                        var beforeFollow = follow[sym.Rule!].Count;
                        follow[sym.Rule!].UnionWith(follow[p.Rule]);
                        if (follow[sym.Rule!].Count != beforeFollow)
                        {
                            changed = true;
                        }
                    }
                }
            }
        }

        var actions = new Dictionary<(int, TokenKind), List<Action>>();
        void AddAction(int state, TokenKind kind, Action action)
        {
            var key = (state, kind);
            if (!actions.TryGetValue(key, out var list))
            {
                actions[key] = list = [];
            }

            if (!list.Contains(action))
            {
                list.Add(action);
            }
        }

        foreach (var tr in Transitions)
        {
            if (!tr.Symbol.IsRule)
            {
                AddAction(tr.From, tr.Symbol.Kind, new Action(ActionKind.Shift, tr.To));
            }
            else
            {
                Gotos[(tr.From, tr.Symbol.Rule!)] = tr.To;
            }
        }

        for (var state = 0; state < States.Count; state++)
        {
            foreach (var item in States[state])
            {
                var rhs = _rhs[item.Prod];
                if (item.Dot != rhs.Length)
                {
                    continue;
                }

                var p = _all[item.Prod];
                if (item.Prod == _startProd)
                {
                    AddAction(state, TokenKind.End, new Action(ActionKind.Accept, 0));
                }
                else if (follow.TryGetValue(p.Rule, out var look))
                {
                    foreach (var kind in look)
                    {
                        AddAction(state, kind, new Action(ActionKind.Reduce, item.Prod));
                    }
                }
            }
        }

        foreach (var (key, list) in actions)
        {
            if (list.Count > 1)
            {
                Conflicts.Add($"state {key.Item1} on {key.Item2}: {string.Join("/", list)}");
                throw new InvalidOperationException(Conflicts[^1] + " items: " + Key(States[key.Item1]));
            }
            else
            {
                Table[key] = list[0];
            }
        }
    }

    public static string TransitionKey(int from, LrSym symbol, int to)
        => $"{from} --{(symbol.IsRule ? "<" + symbol.Rule + ">" : symbol.Kind.ToString())}--> {to}";

    public static string TransitionKey(Transition t) => TransitionKey(t.From, t.Symbol, t.To);

    public string ProductionRule(int productionId) => _all[productionId].Rule;

    public int RhsCount(int productionId) => _rhs[productionId].Length;

}
