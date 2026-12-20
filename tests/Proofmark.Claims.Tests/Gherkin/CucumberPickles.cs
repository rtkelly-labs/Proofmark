using System.Text.Json;
using System.Text.Json.Serialization;
using Proofmark.Claims.Gherkin;
using Proofmark.Expressions;

namespace Proofmark.Claims.Tests.Gherkin;

/// <summary>One pickle: a scenario, or one Examples row of an outline, as Cucumber runs it.</summary>
/// <param name="Location">The scenario keyword, or the Examples row.</param>
/// <param name="Name">The title, with each <c>&lt;column&gt;</c> replaced by the row's cell.</param>
/// <param name="Steps">The Backgrounds' steps (the feature's, then the rule's), then the scenario's.</param>
/// <param name="Tags">The feature's, rule's, scenario's and Examples block's tags, in that order, repeats kept.</param>
internal sealed record Pickle(Position Location, string Name, IReadOnlyList<PickleStep> Steps, IReadOnlyList<string> Tags);

/// <summary>One step of a pickle.</summary>
/// <param name="Text">The text, with each <c>&lt;column&gt;</c> replaced; a Background step's is never replaced.</param>
/// <param name="Type">Context, Action, Outcome or Unknown: And and But take the type before them, and <c>*</c> is Unknown.</param>
/// <param name="DocString">The doc string's content and media type, replaced as the text is.</param>
/// <param name="Table">The data table's cells, replaced as the text is.</param>
/// <param name="TableFirst">With both a table and a doc string, whether the table is written first; otherwise null.</param>
internal sealed record PickleStep(string Text, string Type, (string Content, string? MediaType)? DocString, IReadOnlyList<IReadOnlyList<string>>? Table, bool? TableFirst);

/// <summary>
/// Cucumber's pickle compiler (cucumber/gherkin <c>javascript/src/pickles/compile.ts</c>), written over Proofmark's
/// <see cref="GherkinDocument"/>. Matching Cucumber's own pickles proves that the tree carries what Cucumber runs, and
/// gives the scenario layer a reference: where <see cref="ScenarioParser"/> differs, <see cref="GherkinPickles"/> lists
/// why.
/// </summary>
internal static class CucumberPickles
{
    public static IReadOnlyList<Pickle> Compile(GherkinDocument document)
    {
        List<Pickle> pickles = [];
        if (document.Feature is not { } feature)
        {
            return pickles;
        }

        var featureTags = Names(feature.Tags);
        IReadOnlyList<Step> background = [];
        foreach (var child in feature.Children)
        {
            switch (child)
            {
                case Background own:
                    background = [.. background, .. own.Steps];
                    break;
                case Rule rule:
                    var ruleTags = featureTags.Concat(Names(rule.Tags)).ToList();
                    var ruleBackground = background;
                    foreach (var inner in rule.Children)
                    {
                        if (inner is Background ruleOwn)
                        {
                            ruleBackground = [.. ruleBackground, .. ruleOwn.Steps];
                        }
                        else
                        {
                            Scenario(pickles, ruleTags, ruleBackground, (Scenario)inner);
                        }
                    }

                    break;
                default:
                    Scenario(pickles, featureTags, background, (Scenario)child);
                    break;
            }
        }

        return pickles;
    }

    /// <summary>Cucumber's <c>pickle</c> messages in a file, without ids, ast node ids and uri, as compared text.</summary>
    public static IReadOnlyList<string> Expected(string file) =>
        [.. File.ReadLines(Path.Combine(CucumberData.Folder("good"), file + ".pickles.ndjson"))
            .Where(line => line.Length > 0)
            .Select(line => Format(JsonSerializer.Deserialize(line, PickleJsonContext.Default.PickleEnvelope)!.Pickle!))];

    /// <summary>A pickle in Cucumber's message shape, as compared text.</summary>
    public static string Message(Pickle pickle) => Format(new PickleMessage
    {
        Language = "en",
        Location = new LocationMessage { Column = pickle.Location.Column, Line = pickle.Location.Line },
        Name = pickle.Name,
        Steps = [.. pickle.Steps.Select(Message)],
        Tags = [.. pickle.Tags.Select(tag => new PickleTagMessage { Name = tag })],
    });

    /// <summary>
    /// Replaces each <c>&lt;column&gt;</c> with the row's cell, a column at a time from the left, so the first of two
    /// columns with one name wins and an unknown placeholder stays as written.
    /// </summary>
    public static string Interpolate(string text, IReadOnlyList<string> columns, IReadOnlyList<string> cells)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            text = text.Replace("<" + columns[i] + ">", cells[i], StringComparison.Ordinal);
        }

        return text;
    }

    private static void Scenario(List<Pickle> pickles, IReadOnlyList<string> tags, IReadOnlyList<Step> background, Scenario scenario)
    {
        // Cucumber adds the Backgrounds only to a scenario with steps of its own.
        var setup = scenario.Steps.Count == 0 ? [] : Steps(background, [], []);
        var scenarioTags = tags.Concat(Names(scenario.Tags)).ToList();
        if (scenario.Examples.Count == 0)
        {
            pickles.Add(new Pickle(scenario.Location, scenario.Name, [.. setup, .. Steps(scenario.Steps, [], [])], scenarioTags));
            return;
        }

        foreach (var examples in scenario.Examples)
        {
            if (examples.TableHeader is not { } header)
            {
                continue;
            }

            var columns = header.Cells.Select(cell => cell.Value).ToList();
            foreach (var row in examples.TableBody)
            {
                var cells = row.Cells.Select(cell => cell.Value).ToList();
                pickles.Add(new Pickle(
                    row.Location,
                    Interpolate(scenario.Name, columns, cells),
                    [.. setup, .. Steps(scenario.Steps, columns, cells)],
                    [.. scenarioTags, .. Names(examples.Tags)]));
            }
        }
    }

    private static List<PickleStep> Steps(IReadOnlyList<Step> steps, IReadOnlyList<string> columns, IReadOnlyList<string> cells)
    {
        List<PickleStep> pickled = [];
        var last = StepKeywordType.Unknown;
        foreach (var step in steps)
        {
            if (step.KeywordType != StepKeywordType.Conjunction)
            {
                last = step.KeywordType;
            }

            string Replace(string text) => Interpolate(text, columns, cells);
            pickled.Add(new PickleStep(
                Replace(step.Text),
                last == StepKeywordType.Unknown ? "Unknown" : last.ToString(),
                step.DocString is { } doc ? (Replace(doc.Content), doc.MediaType is { } media ? Replace(media) : null) : null,
                step.DataTable?.Rows.Select(r => (IReadOnlyList<string>)[.. r.Cells.Select(c => Replace(c.Value))]).ToList(),
                step is { DataTable: { } table, DocString: { } both } ? table.Location.Line < both.Location.Line : null));
        }

        return pickled;
    }

    private static PickleStepMessage Message(PickleStep step)
    {
        int? tableIndex = null;
        int? docIndex = null;
        if (step.TableFirst is { } tableFirst)
        {
            tableIndex = tableFirst ? 1 : 2;
            docIndex = tableFirst ? 2 : 1;
        }

        var docString = step.DocString is { } doc
            ? new PickleDocStringMessage { ArgumentIndex = docIndex, Content = doc.Content, MediaType = doc.MediaType }
            : null;
        var dataTable = step.Table is { } table
            ? new PickleDataTableMessage
            {
                ArgumentIndex = tableIndex,
                Rows = [.. table.Select(row => new PickleRowMessage
                {
                    Cells = [.. row.Select(cell => new PickleCellMessage { Value = cell })],
                })],
            }
            : null;
        var argument = docString is null && dataTable is null ? null : new PickleArgumentMessage { DataTable = dataTable, DocString = docString };
        return new PickleStepMessage { Argument = argument, Text = step.Text, Type = step.Type };
    }

    private static List<string> Names(IReadOnlyList<Tag> tags) => [.. tags.Select(tag => tag.Name)];

    private static string Format(PickleMessage pickle) =>
        JsonSerializer.Serialize(pickle, PickleJsonContext.Default.PickleMessage);
}

/// <summary>Cucumber's pickle message envelope in <c>.pickles.ndjson</c>.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PickleEnvelope : BookkeepingMessage
{
    public PickleMessage? Pickle { get; init; }
}

/// <summary>Cucumber's <c>pickle</c> message, projected to the fields Proofmark compares.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PickleMessage : BookkeepingMessage
{
    public string Language { get; init; } = string.Empty;

    public LocationMessage Location { get; init; } = new();

    public string Name { get; init; } = string.Empty;

    public List<PickleStepMessage> Steps { get; init; } = [];

    public List<PickleTagMessage> Tags { get; init; } = [];
}

/// <summary>One step of Cucumber's <c>pickle</c> message.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PickleStepMessage : BookkeepingMessage
{
    public PickleArgumentMessage? Argument { get; init; }

    public string Text { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;
}

/// <summary>The data table or doc string attached to a pickle step.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PickleArgumentMessage : BookkeepingMessage
{
    public PickleDataTableMessage? DataTable { get; init; }

    public PickleDocStringMessage? DocString { get; init; }
}

/// <summary>A pickle step's data table, with Cucumber's argument index when both arguments exist.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PickleDataTableMessage : BookkeepingMessage
{
    public int? ArgumentIndex { get; init; }

    public List<PickleRowMessage> Rows { get; init; } = [];
}

/// <summary>A pickle step's doc string, with Cucumber's argument index when both arguments exist.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PickleDocStringMessage : BookkeepingMessage
{
    public int? ArgumentIndex { get; init; }

    public string Content { get; init; } = string.Empty;

    public string? MediaType { get; init; }
}

/// <summary>One row of a pickle step's data table.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PickleRowMessage : BookkeepingMessage
{
    public List<PickleCellMessage> Cells { get; init; } = [];
}

/// <summary>One cell of a pickle step's data table.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PickleCellMessage : BookkeepingMessage
{
    public string Value { get; init; } = string.Empty;
}

/// <summary>One tag of a pickle.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PickleTagMessage : BookkeepingMessage
{
    public string Name { get; init; } = string.Empty;
}

/// <summary>Source-generated JSON for Cucumber's pickle messages, without per-call options.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(PickleEnvelope))]
[JsonSerializable(typeof(PickleMessage))]
internal sealed partial class PickleJsonContext : JsonSerializerContext
{
}
