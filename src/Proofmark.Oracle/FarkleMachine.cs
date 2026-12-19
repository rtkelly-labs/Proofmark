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
            List<ProductionBuilder> builders = [];
            foreach (var rule in group)
            {
                var builder = ProductionBuilder.Empty;
                foreach (var sym in rule.Rhs)
                {
                    builder = builder.Append(sym is string name ? nonterminals[name] : terminals[(TokenKind)sym]);
                }
                builders.Add(builder);
            }
            nonterminals[group.Key].SetProductions(builders.ToArray());
        }
        var grammar = nonterminals["Whole"].WithParserGenerationAlgorithm(ParserGenerationAlgorithm.Lalr1)
            .BuildSyntaxCheck(BuilderOutputs.GrammarLrStateMachine).Grammar!;
        return new FarkleMachine(grammar, rules);
    }
    private FarkleMachine(Grammar grammar, RuleDef[] rules)
    {
        Rules = rules;
        States = grammar.LrStateMachine!;
        List<ProductionInfo> productions = [];
        _byHandle = [];
        foreach (var production in grammar.Productions)
        {
            _byHandle.Add(production.Handle, productions.Count);
            productions.Add(new ProductionInfo(production.Head.Name, production.Members.Count));
        }
        Productions = productions;
        _actions = [];
        _gotos = [];
        List<Transition> transitions = [];
        for (var i = 0; i < States.Count; i++)
        {
            var state = States[i];
            var id = state.StateIndex;
            foreach (var (token, action) in state.Actions)
            {
                var kind = KindOf(token.Name);
                if (action.IsShift)
                {
                    _actions.Add((id, kind), new Step(StepKind.Shift, action.ShiftState));
                    transitions.Add(new Transition(id, new LrSym(null, kind), action.ShiftState));
                }
                else
                {
                    var production = _byHandle[action.ReduceProduction];
                    _actions.Add((id, kind), new Step(StepKind.Reduce, production));
                    _reductions.TryAdd(id, production);
                }
            }
            foreach (var action in state.EndOfFileActions)
            {
                if (action.IsAccept)
                {
                    _actions.Add((id, TokenKind.End), new Step(StepKind.Accept, 0));
                }
                else
                {
                    var production = _byHandle[action.ReduceProduction];
                    _actions.Add((id, TokenKind.End), new Step(StepKind.Reduce, production));
                    _reductions.TryAdd(id, production);
                }
            }
            foreach (var (nonterminal, target) in state.Gotos)
            {
                _gotos.Add((id, nonterminal.Name), target);
                transitions.Add(new Transition(id, new LrSym(nonterminal.Name, default), target));
            }
        }
        Transitions = transitions;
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
