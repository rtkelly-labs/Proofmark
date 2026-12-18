using Proofmark.Claims;
using Proofmark.Expressions;

namespace Proofmark.Generator.Binding;

/// <summary>
/// Named steps: a definition that holds an unapplied call, applied by naming it as a claim's operation. The input takes
/// the call's first place, as the arrow already gives it, or the place one <c>_</c> marks.
/// <code>
/// (batch3 = Batch(3))               [1, 2] -- batch3 --> [[1, 2]]   ──▶ [1, 2] -- Batch(3) --> [[1, 2]]
/// (since10 = Between(10, _))        15 -- since10 --> 5              ──▶ b: 15 -- Between(10) --> 5
/// </code>
/// </summary>
internal static class ClaimSteps
{
    /// <summary>The placeholder that marks where a step's input goes.</summary>
    public const string Hole = "_";

    /// <summary>
    /// Why a definition can't be a step, when it has a <c>_</c> anywhere: more than one, or one that isn't an argument of
    /// the definition's own call; null for any other definition.
    /// </summary>
    public static string? Refusal(Expr value)
    {
        var all = Holes(value);
        if (all == 0)
        {
            return null;
        }

        var direct = value is CallExpr call ? call.Arguments.Count(IsHole) : 0;
        return all > 1 ? "a step takes one input, so it has one '_'; make another step for the other"
            : direct == 0 ? "'_' marks where a step's input goes only as an argument of the step's own call, such as Between(10, _)"
            : null;
    }

    /// <summary>Whether the definition is a step with a <c>_</c>, which has no value of its own.</summary>
    public static bool Holed(Expr value) => value is CallExpr call && call.Arguments.Any(IsHole);

    /// <summary>
    /// The claim with the step its operation names applied, the hole's input named after the parameter
    /// <paramref name="parameter"/> gives for the hole's place; the claim itself when its operation names no step. A
    /// step applied to no input, or a holed one to more than one, is <paramref name="refusal"/>.
    /// </summary>
    public static Claim Apply(Claim claim, IReadOnlyDictionary<string, ClaimText> definitions, Func<CallExpr, int, string?> parameter, out string? step, out string? refusal)
    {
        step = null;
        refusal = null;
        if (claim.When.Operation.Expression is IdentifierExpr { Name: var written } && definitions.TryGetValue(written, out var defined)
            && Refusal(defined.Expression!) is not null)
        {
            refusal = $"'{written}' is a step whose definition is refused, so the claim is not run; fix the definition";
            return claim;
        }

        if (Named(claim, definitions) is not { } named)
        {
            return claim;
        }

        var (name, value, call) = named;
        step = $"{name} is {value.Text}";
        var inputs = claim.When.Inputs;
        if (inputs.Count == 0)
        {
            refusal = $"'{name}' is a step, which takes its input from the claim: give it one, such as x -- {name}";
            return claim;
        }

        if (!call.Arguments.Any(IsHole))
        {
            return With(claim, claim.When.Inputs, value);
        }

        var at = Index(call);
        if (inputs.Count > 1 || inputs[0].Name is not null || parameter(call, at) is not { } hole)
        {
            refusal = inputs.Count > 1 || inputs[0].Name is not null
                ? $"'{name}' takes one input, at its '_'; give it one, such as x -- {name}"
                : $"'{name}' puts its input at '_' in {call.Function}, which is not the member the block documents; a step's '_' is an argument of that member";
            return claim;
        }

        var operation = new ClaimText(value.Text, value.Span, value.Position, Without(call, at));
        var input = new ClaimInput(new ClaimText(hole, inputs[0].Value.Span, inputs[0].Value.Position, new IdentifierExpr(hole)), inputs[0].Value);
        return With(claim, [input], operation);
    }

    /// <summary>
    /// The claim as a header fits it to an overload: a step's call in its operation's place, the input in the place its
    /// <c>_</c> marks, so the arguments count as the call takes them.
    /// </summary>
    public static Claim Fitted(Claim claim, IReadOnlyDictionary<string, ClaimText> definitions)
    {
        if (Named(claim, definitions) is not { } named)
        {
            return claim;
        }

        var call = named.Call;
        if (!call.Arguments.Any(IsHole) || claim.When.Inputs.Count != 1)
        {
            return With(claim, claim.When.Inputs, named.Value);
        }

        var at = Index(call);
        var filled = new CallExpr(call.Target, call.Function, [.. call.Arguments.Select((argument, i) => i == at ? claim.When.Inputs[0].Value.Expression! : argument)], call.Span, call.Names);
        return With(claim, [], new ClaimText(named.Value.Text, named.Value.Span, named.Value.Position, filled));
    }

    /// <summary>The step the claim's operation names, a definition of a call; null when it names none.</summary>
    private static (string Name, ClaimText Value, CallExpr Call)? Named(Claim claim, IReadOnlyDictionary<string, ClaimText> definitions) =>
        claim.When.Operation.Expression is IdentifierExpr { Name: var name } && definitions.TryGetValue(name, out var value)
            && value.Expression is CallExpr call
            ? (name, value, call)
            : null;

    // Built with constructors, not 'with': Claims' init setters carry its own IsExternalInit, which netstandard2.0
    // builds of the generator can't bind across assemblies.
    private static Claim With(Claim claim, IReadOnlyList<ClaimInput> inputs, ClaimText operation) =>
        new(claim.Origin, claim.Given, new ClaimWhen(inputs, operation), claim.Then, claim.Notes, claim.Examples);

    private static int Index(CallExpr call) => call.Arguments.ToList().FindIndex(IsHole);

    /// <summary>The call without the argument at <paramref name="at"/>, a positional one, so the named input takes its place.</summary>
    private static CallExpr Without(CallExpr call, int at) =>
        new(call.Target, call.Function, [.. call.Arguments.Where((_, i) => i != at)], call.Span, call.Names);

    private static bool IsHole(Expr argument) => argument is IdentifierExpr { Name: Hole };

    private static int Holes(Expr? expression) => expression switch
    {
        IdentifierExpr { Name: Hole } => 1,
        CallExpr call => Holes(call.Target) + call.Arguments.Sum(Holes),
        SelectExpr select => Holes(select.Operand),
        ListExpr list => list.Elements.Sum(Holes),
        MapExpr map => map.Entries.Sum(entry => Holes(entry.Key) + Holes(entry.Value)),
        _ => 0,
    };
}
