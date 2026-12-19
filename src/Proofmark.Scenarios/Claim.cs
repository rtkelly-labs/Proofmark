using Proofmark.Expressions;
using Proofmark.Scenarios.Common;
using Proofmark.Scenarios.Gherkin;

namespace Proofmark.Scenarios;

// The claim record: what a Gherkin scenario and a one-line claim both mean. Every variant is an interface plus sealed
// records, not a base record, so the public API is the same on netstandard2.0 and .NET. Every list compares by value.

/// <summary>A piece of spec text, where it is, and the expression it reads as.</summary>
/// <remarks><c>"f(1)" at 3:11 ──▶ ClaimText("f(1)", Span(20, 24), 3:11, f(1))</c>.</remarks>
/// <param name="Text">The text, trimmed.</param>
/// <param name="Span">Offsets into the text the parser was given: a whole <c>.feature</c> file, or one claim line.</param>
/// <param name="Position">The host line and column of the first character (UTF-16 columns).</param>
/// <param name="Expression">The expression the text reads as, or <see langword="null"/> for prose or a text that did not parse.</param>
public sealed record ClaimText(string Text, Span Span, Position Position, Expr? Expression);

/// <summary>
/// One claim: Given conditions and prior calls, When one call under test, Then its outcome, plus notes. A Gherkin
/// scenario and its one-line form give the same claim, apart from where each piece of text sits.
/// </summary>
/// <remarks>
/// <c>cart, card -- _orders.Place(cart, card) --&gt; Err(402)    given _payments.Charge(card, amount) == Err(Declined)</c>
/// ──▶ Given [condition], When (inputs [cart, card], operation _orders.Place(cart, card)), Then [value Err(402)].
/// </remarks>
/// <param name="Origin">Where the claim came from, with titles and tags for naming tests.</param>
/// <param name="Given">Conditions and prior calls, Background ones first, in source order.</param>
/// <param name="When">The one call under test.</param>
/// <param name="Then">The outcomes: one from a claim line, one or more from a scenario.</param>
/// <param name="Notes">Checked notes (<c>(f not called)</c>) and prose.</param>
/// <param name="Examples">A scenario outline's examples; empty otherwise.</param>
public sealed record Claim(
    ClaimOrigin Origin,
    IReadOnlyList<IClaimGiven> Given,
    ClaimWhen When,
    IReadOnlyList<IClaimOutcome> Then,
    IReadOnlyList<IClaimNote> Notes,
    IReadOnlyList<ClaimExamples> Examples) : IClaimLine
{
    /// <summary>Conditions and prior calls, Background ones first, in source order.</summary>
    public IReadOnlyList<IClaimGiven> Given { get => field; init => field = EquatableList.Of(value); } = EquatableList.Of(Given);

    /// <summary>The outcomes: one from a claim line, one or more from a scenario.</summary>
    public IReadOnlyList<IClaimOutcome> Then { get => field; init => field = EquatableList.Of(value); } = EquatableList.Of(Then);

    /// <summary>Checked notes (<c>(f not called)</c>) and prose.</summary>
    public IReadOnlyList<IClaimNote> Notes { get => field; init => field = EquatableList.Of(value); } = EquatableList.Of(Notes);

    /// <summary>A scenario outline's examples; empty otherwise.</summary>
    public IReadOnlyList<ClaimExamples> Examples { get => field; init => field = EquatableList.Of(value); } = EquatableList.Of(Examples);

    /// <summary>Where the claim starts: <see cref="ClaimOrigin.Location"/>.</summary>
    public Position Location => Origin.Location;
}

/// <summary>Where a claim came from: the titles and tags around it, for test names and traits.</summary>
/// <param name="Location">Where the scenario keyword or the claim line starts.</param>
/// <param name="Feature">The feature title, or <see langword="null"/> for a claim line.</param>
/// <param name="Rule">The rule title, or <see langword="null"/> outside a rule.</param>
/// <param name="Scenario">The scenario title (maybe empty), or <see langword="null"/> for a claim line.</param>
/// <param name="FeatureTags">The feature's tags.</param>
/// <param name="RuleTags">The rule's tags.</param>
/// <param name="ScenarioTags">The scenario's tags.</param>
public sealed record ClaimOrigin(
    Position Location,
    string? Feature,
    string? Rule,
    string? Scenario,
    IReadOnlyList<Tag> FeatureTags,
    IReadOnlyList<Tag> RuleTags,
    IReadOnlyList<Tag> ScenarioTags)
{
    /// <summary>The feature's tags.</summary>
    public IReadOnlyList<Tag> FeatureTags { get => field; init => field = EquatableList.Of(value); } = EquatableList.Of(FeatureTags);

    /// <summary>The rule's tags.</summary>
    public IReadOnlyList<Tag> RuleTags { get => field; init => field = EquatableList.Of(value); } = EquatableList.Of(RuleTags);

    /// <summary>The scenario's tags.</summary>
    public IReadOnlyList<Tag> ScenarioTags { get => field; init => field = EquatableList.Of(value); } = EquatableList.Of(ScenarioTags);
}

/// <summary>A Given: a <see cref="GivenCondition"/> or a <see cref="GivenPriorCall"/>.</summary>
public interface IClaimGiven
{
    /// <summary>The whole text of the Given, after its keyword.</summary>
    ClaimText Text { get; }
}

/// <summary>A condition on a collaborator: <c>given _payments.Charge(card, amount) == Err(Declined)</c>.</summary>
/// <param name="Text">The condition.</param>
/// <param name="Name">
/// Its name, or <see langword="null"/>: from a definition (<c>given declined</c> with <c>(declined = …)</c>), or written
/// inline as <c>given (declined = …)</c>, which is how a named condition prints.
/// </param>
public sealed record GivenCondition(ClaimText Text, string? Name) : IClaimGiven;

/// <summary>A prior call, run and checked first: <c>Given createPet(NewPet(name: "Rex")) --&gt; Created</c>.</summary>
/// <param name="Text">The whole Given.</param>
/// <param name="Call">The call, before <c>--&gt;</c>.</param>
/// <param name="Expected">Its expected outcome, after <c>--&gt;</c>.</param>
public sealed record GivenPriorCall(ClaimText Text, ClaimText Call, ClaimText Expected) : IClaimGiven;

/// <summary>The one call under test: <c>cart, card -- _orders.Place(cart, card)</c>, or <c>Parse("1")</c> with no inputs.</summary>
/// <param name="Inputs">The inputs before <c>--</c>, split at top-level commas; empty for the static form.</param>
/// <param name="Operation">The operation.</param>
public sealed record ClaimWhen(IReadOnlyList<ClaimInput> Inputs, ClaimText Operation)
{
    /// <summary>The inputs before <c>--</c>, split at top-level commas; empty for the static form.</summary>
    public IReadOnlyList<ClaimInput> Inputs { get => field; init => field = EquatableList.Of(value); } = EquatableList.Of(Inputs);
}

/// <summary>One input: a value that goes to the receiver or the next parameter, or a named slot <c>seed: 10</c>.</summary>
/// <param name="Name">The parameter a named slot goes to, or <see langword="null"/>.</param>
/// <param name="Value">The value.</param>
public sealed record ClaimInput(ClaimText? Name, ClaimText Value);

/// <summary>An outcome: <see cref="ThenValue"/>, <see cref="ThenThrows"/> or <see cref="ThenRuns"/>.</summary>
public interface IClaimOutcome
{
    /// <summary>The whole text of the outcome.</summary>
    ClaimText Text { get; }
}

/// <summary>
/// An expected value, <c>--&gt; Some(3)</c>, or a predicate, <c>Then response.total &gt; 0</c>. Which one it is depends on
/// its type, so the generator decides.
/// </summary>
/// <param name="Text">The expected value or predicate.</param>
public sealed record ThenValue(ClaimText Text) : IClaimOutcome;

/// <summary>An expected exception: <c>--&gt; throws ArgumentException</c>.</summary>
/// <param name="Text">The whole outcome.</param>
/// <param name="Exception">The exception type.</param>
public sealed record ThenThrows(ClaimText Text, ClaimText Exception) : IClaimOutcome;

/// <summary>An expected call: <c>--&gt; someFunc("SAVE10") runs</c>.</summary>
/// <param name="Text">The whole outcome.</param>
/// <param name="Call">The call that must run.</param>
public sealed record ThenRuns(ClaimText Text, ClaimText Call) : IClaimOutcome;

/// <summary>A note: <see cref="NotCalledNote"/> or <see cref="ProseNote"/>.</summary>
public interface IClaimNote
{
    /// <summary>The whole text of the note.</summary>
    ClaimText Text { get; }
}

/// <summary>A checked note: <c>(bindFunc not called)</c>.</summary>
/// <param name="Text">The whole note.</param>
/// <param name="Callee">What must not be called.</param>
public sealed record NotCalledNote(ClaimText Text, ClaimText Callee) : IClaimNote;

/// <summary>Prose for the reader, not checked: <c>every failure kept</c>.</summary>
/// <param name="Text">The prose.</param>
public sealed record ProseNote(ClaimText Text) : IClaimNote;

/// <summary>A scenario outline's examples block: each row is one claim, each cell an expression.</summary>
/// <param name="Location">Where the <c>Examples:</c> keyword is.</param>
/// <param name="Name">The block's title.</param>
/// <param name="Tags">The block's own tags.</param>
/// <param name="Columns">The header cells: the placeholder names.</param>
/// <param name="Rows">The body rows, each cell parsed as an expression.</param>
public sealed record ClaimExamples(
    Position Location,
    string Name,
    IReadOnlyList<Tag> Tags,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<ClaimText>> Rows)
{
    /// <summary>The block's own tags.</summary>
    public IReadOnlyList<Tag> Tags { get => field; init => field = EquatableList.Of(value); } = EquatableList.Of(Tags);

    /// <summary>The header cells: the placeholder names.</summary>
    public IReadOnlyList<string> Columns { get => field; init => field = EquatableList.Of(value); } = EquatableList.Of(Columns);

    /// <summary>The body rows, each cell parsed as an expression.</summary>
    public IReadOnlyList<IReadOnlyList<ClaimText>> Rows { get => field; init => field = Freeze(value); } = Freeze(Rows);

    private static EquatableList<IReadOnlyList<ClaimText>> Freeze(IEnumerable<IReadOnlyList<ClaimText>> rows) =>
        EquatableList.Of(rows.Select(static row => (IReadOnlyList<ClaimText>)EquatableList.Of(row)));
}
