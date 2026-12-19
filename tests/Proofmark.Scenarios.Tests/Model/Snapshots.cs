using Proofmark.Expressions;
using Proofmark.Scenarios.Common;
using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests.Model;

/// <summary>Claim and Gherkin values copy collection inputs, directly and through <c>with</c>.</summary>
public sealed class Snapshots
{
    private static ClaimText Text(string text) => new(text, default, new Position(1, 1), null);

    [Fact]
    public void Claims_copy_every_collection_they_are_given()
    {
        var tags = new List<Tag> { new(new Position(1, 1), "@slow") };
        var origin = new ClaimOrigin(new Position(1, 1), "Feature", "Rule", "Scenario", tags, tags, tags);
        var given = new List<IClaimGiven> { new GivenCondition(Text("g"), null) };
        var inputs = new List<ClaimInput> { new(null, Text("1")) };
        var when = new ClaimWhen(inputs, Text("f()"));
        var then = new List<IClaimOutcome> { new ThenValue(Text("1")) };
        var notes = new List<IClaimNote> { new ProseNote(Text("note")) };
        var columns = new List<string> { "x" };
        var row = new List<ClaimText> { Text("1") };
        var rows = new List<IReadOnlyList<ClaimText>> { row };
        var examples = new List<ClaimExamples> { new(new Position(1, 1), "e", tags, columns, rows) };
        var claim = new Claim(origin, given, when, then, notes, examples);

        tags.Clear();
        given.Clear();
        inputs.Clear();
        then.Clear();
        notes.Clear();
        columns.Clear();
        row.Clear();
        rows.Clear();
        examples.Clear();

        Assert.Equal(["@slow"], claim.Origin.FeatureTags.Select(static tag => tag.Name));
        Assert.Equal(["@slow"], claim.Origin.RuleTags.Select(static tag => tag.Name));
        Assert.Equal(["@slow"], claim.Origin.ScenarioTags.Select(static tag => tag.Name));
        Assert.Equal(["g"], claim.Given.Select(static step => step.Text.Text));
        Assert.Equal(["1"], claim.When.Inputs.Select(static input => input.Value.Text));
        Assert.Equal(["1"], claim.Then.Select(static outcome => outcome.Text.Text));
        Assert.Equal(["note"], claim.Notes.Select(static note => note.Text.Text));
        Assert.Equal(["@slow"], claim.Examples[0].Tags.Select(static tag => tag.Name));
        Assert.Equal(["x"], claim.Examples[0].Columns);
        Assert.Equal("1", claim.Examples[0].Rows[0][0].Text);
    }

    [Fact]
    public void Replacements_through_with_copy_their_collections_too()
    {
        var origin = new ClaimOrigin(new Position(1, 1), null, null, null, [], [], []);
        var when = new ClaimWhen([], Text("f()"));
        var examples = new ClaimExamples(new Position(1, 1), "e", [], [], []);
        var claim = new Claim(origin, [], when, [], [], []);

        var tags = new List<Tag> { new(new Position(1, 1), "@new") };
        var given = new List<IClaimGiven> { new GivenCondition(Text("g"), null) };
        var inputs = new List<ClaimInput> { new(null, Text("1")) };
        var then = new List<IClaimOutcome> { new ThenValue(Text("1")) };
        var notes = new List<IClaimNote> { new ProseNote(Text("note")) };
        var columns = new List<string> { "x" };
        var rows = new List<IReadOnlyList<ClaimText>> { new List<ClaimText> { Text("1") } };

        var replacedOrigin = origin with { FeatureTags = tags, RuleTags = tags, ScenarioTags = tags };
        var replacedWhen = when with { Inputs = inputs };
        var replacedExamples = examples with { Tags = tags, Columns = columns, Rows = rows };
        var replaced = claim with { Given = given, Then = then, Notes = notes, Examples = [replacedExamples] };

        tags.Clear();
        given.Clear();
        inputs.Clear();
        then.Clear();
        notes.Clear();
        columns.Clear();
        rows[0] = [];
        rows.Clear();

        Assert.Equal(["@new"], replacedOrigin.FeatureTags.Select(static tag => tag.Name));
        Assert.Equal(["@new"], replacedOrigin.RuleTags.Select(static tag => tag.Name));
        Assert.Equal(["@new"], replacedOrigin.ScenarioTags.Select(static tag => tag.Name));
        Assert.Equal(["1"], replacedWhen.Inputs.Select(static input => input.Value.Text));
        Assert.Equal(["@new"], replacedExamples.Tags.Select(static tag => tag.Name));
        Assert.Equal(["x"], replacedExamples.Columns);
        Assert.Equal("1", replacedExamples.Rows[0][0].Text);
        Assert.Equal(["g"], replaced.Given.Select(static step => step.Text.Text));
        Assert.Equal(["1"], replaced.Then.Select(static outcome => outcome.Text.Text));
        Assert.Equal(["note"], replaced.Notes.Select(static note => note.Text.Text));
        Assert.Equal(["@new"], Assert.Single(replaced.Examples).Tags.Select(static tag => tag.Name));
    }

    [Fact]
    public void Equatable_lists_copy_items_and_reuse_an_existing_snapshot()
    {
        var items = new List<string> { "a" };
        var list = EquatableList.Of(items);
        items.Add("b");

        Assert.Equal(["a"], list);
        Assert.Same(list, EquatableList.Of(list));
    }

    [Fact]
    public void Parsed_results_expose_their_recorded_diagnostics()
    {
        List<Diagnostic> diagnostics = [new Diagnostic("PM0620", "message", new Source("x"), new Span(0, 1))];
        var result = new ClaimLineResult(null, diagnostics);
        diagnostics.Clear();

        Assert.Equal("PM0620", Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void Gherkin_trees_copy_their_collection_arguments()
    {
        var comments = new List<Comment> { new(new Position(1, 1), "# note") };
        var tags = new List<Tag> { new(new Position(1, 1), "@tag") };
        var steps = new List<Step>();
        var children = new List<IFeatureChild>();
        var document = new GherkinDocument(null, comments);
        var feature = new Feature(new Position(1, 1), tags, "en", "Feature", "name", "", children);
        var background = new Background(new Position(1, 1), "Background", "", "", steps);
        comments.Clear();
        tags.Clear();
        steps.Clear();
        children.Clear();

        Assert.Equal(["# note"], document.Comments.Select(static comment => comment.Text));
        Assert.Equal(["@tag"], feature.Tags.Select(static tag => tag.Name));
        Assert.Empty(feature.Children);
        Assert.Empty(background.Steps);
    }
}
