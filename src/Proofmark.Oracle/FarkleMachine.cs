using Farkle.Builder;
using Farkle.Grammars;
using Farkle.Grammars.StateMachines;
using Proofmark.Expressions;
namespace Proofmark.Oracle;

internal enum StepKind { Shift, Reduce, Accept }
internal readonly record struct Step(StepKind Kind, int Value);
internal readonly record struct LrSym(string? Rule, TokenKind Kind)
{
    public bool IsRule => Rule is not null;
}
internal readonly record struct Transition(int From, LrSym Symbol, int To);
internal sealed record ProductionInfo(string Rule, int Arity);
internal sealed class FarkleMachine
{
    public const TokenKind Label = CelGrammar.Label;
    private readonly Dictionary<(int State, TokenKind Kind), Step> _actions;
    private readonly Dictionary<(int State, string Rule), int> _gotos;
    private readonly Dictionary<ProductionHandle, int> _byHandle;
    private readonly Dictionary<int, int> _reductions = [];
    public LrStateMachine States { get; }
    public RuleDef[] Rules { get; }
    public IReadOnlyList<ProductionInfo> Productions { get; }
    public IReadOnlyList<Transition> Transitions { get; }
    public int Count => States.Count;
    public bool HasConflicts => States.HasConflicts;
    public static FarkleMachine Build(Mode mode)
    {
        var rules = CelGrammar.Build(mode != Mode.Strict, mode == Mode.Definition);
        var terminals = rules.SelectMany(static r => r.Rhs).OfType<TokenKind>().Distinct()
            .ToDictionary(static kind => kind, static kind => Terminal.Virtual(kind == Label ? "Label" : kind.ToString()));
        var nonterminals = rules.Select(static r => r.Rule).Distinct(StringComparer.Ordinal)
            .ToDictionary(static name => name, static name => Nonterminal.CreateUntyped(name), StringComparer.Ordinal);
        foreach (var group in rules.GroupBy(static r => r.Rule, StringComparer.Ordinal))
        {
            nonterminals[group.Key].SetProductions(
            [
                .. group.Select(rule => rule.Rhs.Aggregate(
                    ProductionBuilder.Empty,
                    (builder, sym) => builder.Append(sym is string name ? nonterminals[name] : terminals[(TokenKind)sym]))),
            ]);
        }
        var grammar = nonterminals["Whole"].WithParserGenerationAlgorithm(ParserGenerationAlgorithm.Lalr1)
            .BuildSyntaxCheck(BuilderOutputs.GrammarLrStateMachine).Grammar!;
        return new FarkleMachine(grammar, rules);
    }
    private FarkleMachine(Grammar grammar, RuleDef[] rules)
    {
        Rules = rules;
        States = grammar.LrStateMachine!;
        var productions = grammar.Productions
            .Select(static (production, at) => (
                production.Handle,
                At: at,
                Info: new ProductionInfo(production.Head.Name, production.Members.Count)))
            .ToArray();
        _byHandle = productions.ToDictionary(static entry => entry.Handle, static entry => entry.At);
        Productions = [.. productions.Select(static entry => entry.Info)];
        var states = Enumerable.Range(0, States.Count).Select(i => States[i]).ToArray();
        _actions = states
            .SelectMany(state =>
            {
                var id = state.StateIndex;
                return state.Actions
                    .Select(pair =>
                    {
                        var kind = KindOf(pair.Key.Name);
                        var action = pair.Value;
                        return (Key: (id, kind), Step: action.IsShift
                            ? new Step(StepKind.Shift, action.ShiftState)
                            : new Step(StepKind.Reduce, _byHandle[action.ReduceProduction]));
                    })
                    .Concat(state.EndOfFileActions.Select(action => (Key: (id, TokenKind.End), Step: action.IsAccept
                        ? new Step(StepKind.Accept, 0)
                        : new Step(StepKind.Reduce, _byHandle[action.ReduceProduction]))));
            })
            .ToDictionary(static entry => entry.Key, static entry => entry.Step);
        _reductions = states
            .Select(state => (
                State: state.StateIndex,
                Reduced: state.Actions
                    .Where(static pair => !pair.Value.IsShift)
                    .Select(pair => _byHandle[pair.Value.ReduceProduction])
                    .Concat(state.EndOfFileActions
                        .Where(static action => !action.IsAccept)
                        .Select(action => _byHandle[action.ReduceProduction]))
                    .ToArray()))
            .Where(static state => state.Reduced.Length > 0)
            .ToDictionary(static state => state.State, static state => state.Reduced[0]);
        _gotos = states
            .SelectMany(state => state.Gotos.Select(pair => (Key: (state.StateIndex, pair.Key.Name), Target: pair.Value)))
            .ToDictionary(static entry => entry.Key, static entry => entry.Target);
        Transitions =
        [
            .. states.SelectMany(state => state.Actions
                .Where(static pair => pair.Value.IsShift)
                .Select(pair => new Transition(state.StateIndex, new LrSym(null, KindOf(pair.Key.Name)), pair.Value.ShiftState))
                .Concat(state.Gotos.Select(pair => new Transition(state.StateIndex, new LrSym(pair.Key.Name, default), pair.Value)))),
        ];
    }
    private static TokenKind KindOf(string name) =>
        name == "Label" ? Label : Enum.Parse<TokenKind>(name);
    public bool TryAction(int state, TokenKind kind, out Step action) => _actions.TryGetValue((state, kind), out action);
    public Step Action(int state, TokenKind kind) => _actions[(state, kind)];
    public int Goto(int state, string rule) => _gotos[(state, rule)];
    public bool TryReduction(int state, out int production) => _reductions.TryGetValue(state, out production);
    public string Rule(int production) => Productions[production].Rule;
    public int Arity(int production) => Productions[production].Arity;
}
