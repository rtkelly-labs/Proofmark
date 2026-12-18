using System.Text.Json;
using System.Text.Json.Nodes;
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
        [.. CucumberData.Read("good", file + ".pickles.ndjson")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => Normalise(JsonNode.Parse(line)!["pickle"]!))];

    /// <summary>A pickle in Cucumber's message shape, as compared text.</summary>
    public static string Message(Pickle pickle) => Normalise(new JsonObject
    {
        ["language"] = "en",
        ["location"] = new JsonObject { ["column"] = pickle.Location.Column, ["line"] = pickle.Location.Line },
        ["name"] = pickle.Name,
        ["steps"] = new JsonArray([.. pickle.Steps.Select(Message)]),
        ["tags"] = new JsonArray([.. pickle.Tags.Select(tag => (JsonNode)new JsonObject { ["name"] = tag })]),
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

    private static JsonNode Message(PickleStep step)
    {
        var json = new JsonObject { ["text"] = step.Text, ["type"] = step.Type };
        var argument = new JsonObject();
        if (step.DocString is { } doc)
        {
            var docString = new JsonObject { ["content"] = doc.Content };
            if (doc.MediaType is { } media)
            {
                docString["mediaType"] = media;
            }

            argument["docString"] = docString;
        }

        if (step.Table is { } table)
        {
            argument["dataTable"] = new JsonObject
            {
                ["rows"] = new JsonArray([.. table.Select(row => (JsonNode)new JsonObject
                {
                    ["cells"] = new JsonArray([.. row.Select(cell => (JsonNode)new JsonObject { ["value"] = cell })]),
                })]),
            };
        }

        // With both, Cucumber numbers them in the order they are written.
        if (step.TableFirst is { } tableFirst)
        {
            argument["dataTable"]!["argumentIndex"] = tableFirst ? 1 : 2;
            argument["docString"]!["argumentIndex"] = tableFirst ? 2 : 1;
        }

        if (argument.Count > 0)
        {
            json["argument"] = argument;
        }

        return json;
    }

    private static List<string> Names(IReadOnlyList<Tag> tags) => [.. tags.Select(tag => tag.Name)];

    private static string Normalise(JsonNode node) =>
        Sorted(node)!.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

    private static JsonNode? Sorted(JsonNode? node) => node switch
    {
        JsonObject obj => new JsonObject(obj
            .Where(pair => pair.Key is not ("id" or "uri" or "astNodeIds" or "astNodeId"))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => KeyValuePair.Create(pair.Key, Sorted(pair.Value)))),
        JsonArray array => new JsonArray([.. array.Select(Sorted)]),
        _ => node!.DeepClone(),
    };
}
