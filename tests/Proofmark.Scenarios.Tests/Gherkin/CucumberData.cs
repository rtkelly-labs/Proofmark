using System.Text.Json;
using System.Text.Json.Nodes;
using Proofmark.Expressions;
using Proofmark.Scenarios.Gherkin;

namespace Proofmark.Scenarios.Tests.Gherkin;

/// <summary>
/// Reads the pinned Cucumber test data (restored into git-deps/cucumber-gherkin from git-pins.json), and writes
/// Proofmark's tree and errors in Cucumber's message shapes so the two can be compared as text. Ids and uris are
/// Cucumber's bookkeeping, not Gherkin, and are left out.
/// </summary>
internal static class CucumberData
{
    private static readonly string Root = FindRoot();

    public static string Folder(string name)
    {
        var path = Path.Combine(Root, "git-deps", "cucumber-gherkin", "testdata", name);
        if (!Directory.Exists(path))
        {
            throw new DirectoryNotFoundException(
                $"Pinned cucumber/gherkin fixtures not found at '{path}'. Run: dotnet run paket-files/build/github.com/rtkelly-labs/foundations/dotnet/scripts/git-restore.cs -- --manifest git-pins.json");
        }

        return path;
    }

    private static string FindRoot()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "global.json")))
        {
            directory = Path.GetDirectoryName(directory)!;
        }

        return directory;
    }

    public static string Read(string folder, string file) => File.ReadAllText(Path.Combine(Folder(folder), file));

    public static IEnumerable<string> Features(string folder) =>
        Directory.GetFiles(Folder(folder), "*.feature").Select(Path.GetFileName).Order(StringComparer.Ordinal)!;

    /// <summary>The expected tree, normalised: ids and uri removed, keys sorted, indented.</summary>
    public static string ExpectedTree(string file)
    {
        var line = Read("good", file + ".ast.ndjson").Split('\n')[0];
        return Normalise(JsonNode.Parse(line)!["gherkinDocument"]!);
    }

    /// <summary>The expected errors, as Cucumber words them: <c>(2:1): expected: …, got '…'</c>.</summary>
    public static IReadOnlyList<string> ExpectedErrors(string file) =>
        [.. Read("bad", file + ".errors.ndjson")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonNode.Parse(line)!["parseError"]!["message"]!.GetValue<string>())];

    public static string Tree(GherkinDocument document)
    {
        var json = new JsonObject { ["comments"] = Array(document.Comments, Comment) };
        if (document.Feature is { } feature)
        {
            json["feature"] = Feature(feature);
        }

        return Normalise(json);
    }

    /// <summary>Proofmark's diagnostics in Cucumber's words, from their structured parts.</summary>
    public static IReadOnlyList<string> CucumberMessages(GherkinParseResult result, string text)
    {
        // Cucumber puts an early end on the line after the last.
        var lines = text.Split('\n').Length - (text.Length > 0 && text[^1] == '\n' ? 1 : 0);
        var details = new Queue<GherkinErrorDetail>(result.Details);
        return [.. result.Diagnostics.Select(error => error.Code switch
        {
            "PM0610" => Unexpected(error, details.Dequeue()),
            "PM0611" => $"({lines + 1}:0): unexpected end of file, expected: {Kinds(details.Dequeue().Expected)}",
            "PM0612" => $"({error.Position}): inconsistent cell count within the table",
            "PM0613" => $"({error.Position}): A tag may not contain whitespace",
            _ => $"({error.Position}): Language not supported: {error.Message.Split('\'')[1]}",
        })];
    }

    private static string Unexpected(Diagnostic error, GherkinErrorDetail detail) =>
        $"({error.Position}): expected: {Kinds(detail.Expected)}, got '{detail.Found}'";

    private static string Kinds(IReadOnlyList<GherkinLineKind> kinds) => string.Join(", ", kinds.Select(kind => kind switch
    {
        GherkinLineKind.EndOfFile => "#EOF",
        GherkinLineKind.LanguageLine => "#Language",
        GherkinLineKind.DocStringDelimiter => "#DocStringSeparator",
        GherkinLineKind.TableRowLine => "#TableRow",
        GherkinLineKind.CommentLine => "#Comment",
        GherkinLineKind.EmptyLine => "#Empty",
        GherkinLineKind.OtherLine => "#Other",
        _ => "#" + kind,
    }));

    private static JsonObject Feature(Feature feature) => new()
    {
        ["children"] = Array(feature.Children, Child),
        ["description"] = feature.Description,
        ["keyword"] = feature.Keyword,
        ["language"] = feature.Language,
        ["location"] = Location(feature.Location),
        ["name"] = feature.Name,
        ["tags"] = Array(feature.Tags, Tag),
    };

    private static JsonObject Child(IFeatureChild child) => child switch
    {
        Rule rule => new JsonObject
        {
            ["rule"] = new JsonObject
            {
                ["children"] = Array(rule.Children, Child),
                ["description"] = rule.Description,
                ["keyword"] = rule.Keyword,
                ["location"] = Location(rule.Location),
                ["name"] = rule.Name,
                ["tags"] = Array(rule.Tags, Tag),
            },
        },
        Background background => new JsonObject
        {
            ["background"] = new JsonObject
            {
                ["description"] = background.Description,
                ["keyword"] = background.Keyword,
                ["location"] = Location(background.Location),
                ["name"] = background.Name,
                ["steps"] = Array(background.Steps, Step),
            },
        },
        Scenario scenario => new JsonObject
        {
            ["scenario"] = new JsonObject
            {
                ["description"] = scenario.Description,
                ["examples"] = Array(scenario.Examples, Examples),
                ["keyword"] = scenario.Keyword,
                ["location"] = Location(scenario.Location),
                ["name"] = scenario.Name,
                ["steps"] = Array(scenario.Steps, Step),
                ["tags"] = Array(scenario.Tags, Tag),
            },
        },
        _ => throw new ArgumentOutOfRangeException(nameof(child)),
    };

    private static JsonObject Examples(Examples examples)
    {
        var json = new JsonObject
        {
            ["description"] = examples.Description,
            ["keyword"] = examples.Keyword,
            ["location"] = Location(examples.Location),
            ["name"] = examples.Name,
            ["tableBody"] = Array(examples.TableBody, Row),
            ["tags"] = Array(examples.Tags, Tag),
        };
        if (examples.TableHeader is { } header)
        {
            json["tableHeader"] = Row(header);
        }

        return json;
    }

    private static JsonObject Step(Step step)
    {
        var json = new JsonObject
        {
            ["keyword"] = step.Keyword,
            ["keywordType"] = step.KeywordType.ToString(),
            ["location"] = Location(step.Location),
            ["text"] = step.Text,
        };
        if (step.DataTable is { } table)
        {
            json["dataTable"] = new JsonObject { ["location"] = Location(table.Location), ["rows"] = Array(table.Rows, Row) };
        }

        if (step.DocString is { } docString)
        {
            var doc = new JsonObject
            {
                ["content"] = docString.Content,
                ["delimiter"] = docString.Delimiter,
                ["location"] = Location(docString.Location),
            };
            if (docString.MediaType is { } mediaType)
            {
                doc["mediaType"] = mediaType;
            }

            json["docString"] = doc;
        }

        return json;
    }

    private static JsonObject Row(TableRow row) => new()
    {
        ["cells"] = Array(row.Cells, cell => new JsonObject { ["location"] = Location(cell.Location), ["value"] = cell.Value }),
        ["location"] = Location(row.Location),
    };

    private static JsonObject Tag(Tag tag) => new() { ["location"] = Location(tag.Location), ["name"] = tag.Name };

    private static JsonObject Comment(Comment comment) =>
        new() { ["location"] = Location(comment.Location), ["text"] = comment.Text };

    private static JsonObject Location(Position location) =>
        new() { ["column"] = location.Column, ["line"] = location.Line };

    private static JsonArray Array<T>(IEnumerable<T> items, Func<T, JsonNode> map) => [.. items.Select(map)];

    private static string Normalise(JsonNode node) =>
        Sorted(node)!.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

    private static JsonNode? Sorted(JsonNode? node) => node switch
    {
        JsonObject obj => new JsonObject(obj
            .Where(pair => pair.Key is not ("id" or "uri"))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => KeyValuePair.Create(pair.Key, Sorted(pair.Value)))),
        JsonArray array => new JsonArray([.. array.Select(Sorted)]),
        _ => node!.DeepClone(),
    };
}
