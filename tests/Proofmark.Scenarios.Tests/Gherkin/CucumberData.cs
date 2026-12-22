using System.Text.Json;
using System.Text.Json.Serialization;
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
        var envelope = JsonSerializer.Deserialize(line, CucumberJsonContext.Default.GherkinDocumentEnvelope)
            ?? throw new JsonException("The expected tree is empty");
        return Format(envelope.GherkinDocument ?? throw new JsonException("The expected tree has no gherkinDocument"));
    }

    /// <summary>The expected errors, as Cucumber words them: <c>(2:1): expected: …, got '…'</c>.</summary>
    public static IReadOnlyList<string> ExpectedErrors(string file) =>
        [.. Read("bad", file + ".errors.ndjson")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize(line, CucumberJsonContext.Default.ParseErrorEnvelope)!
                .ParseError!.Message)];

    public static string Tree(GherkinDocument document) => Format(new GherkinDocumentMessage
    {
        Comments = [.. document.Comments.Select(ToComment)],
        Feature = document.Feature is { } feature ? ToFeature(feature) : null,
    });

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

    private static FeatureMessage ToFeature(Feature feature) => new()
    {
        Children = [.. feature.Children.Select(ToChild)],
        Description = feature.Description,
        Keyword = feature.Keyword,
        Language = feature.Language,
        Location = ToLocation(feature.Location),
        Name = feature.Name,
        Tags = [.. feature.Tags.Select(ToTag)],
    };

    private static FeatureChildMessage ToChild(IFeatureChild child) => child switch
    {
        Rule rule => new FeatureChildMessage { Rule = ToRule(rule) },
        Background background => new FeatureChildMessage { Background = ToBackground(background) },
        Scenario scenario => new FeatureChildMessage { Scenario = ToScenario(scenario) },
        _ => throw new ArgumentOutOfRangeException(nameof(child)),
    };

    private static RuleMessage ToRule(Rule rule) => new()
    {
        Children = [.. rule.Children.Select(ToChild)],
        Description = rule.Description,
        Keyword = rule.Keyword,
        Location = ToLocation(rule.Location),
        Name = rule.Name,
        Tags = [.. rule.Tags.Select(ToTag)],
    };

    private static BackgroundMessage ToBackground(Background background) => new()
    {
        Description = background.Description,
        Keyword = background.Keyword,
        Location = ToLocation(background.Location),
        Name = background.Name,
        Steps = [.. background.Steps.Select(ToStep)],
    };

    private static ScenarioMessage ToScenario(Scenario scenario) => new()
    {
        Description = scenario.Description,
        Examples = [.. scenario.Examples.Select(ToExamples)],
        Keyword = scenario.Keyword,
        Location = ToLocation(scenario.Location),
        Name = scenario.Name,
        Steps = [.. scenario.Steps.Select(ToStep)],
        Tags = [.. scenario.Tags.Select(ToTag)],
    };

    private static ExamplesMessage ToExamples(Examples examples) => new()
    {
        Description = examples.Description,
        Keyword = examples.Keyword,
        Location = ToLocation(examples.Location),
        Name = examples.Name,
        TableBody = [.. examples.TableBody.Select(ToRow)],
        TableHeader = examples.TableHeader is { } header ? ToRow(header) : null,
        Tags = [.. examples.Tags.Select(ToTag)],
    };

    private static StepMessage ToStep(Step step) => new()
    {
        DataTable = step.DataTable is { } table
            ? new DataTableMessage
            {
                Location = ToLocation(table.Location),
                Rows = [.. table.Rows.Select(ToRow)],
            }
            : null,
        DocString = step.DocString is { } docString
            ? new DocStringMessage
            {
                Content = docString.Content,
                Delimiter = docString.Delimiter,
                Location = ToLocation(docString.Location),
                MediaType = docString.MediaType,
            }
            : null,
        Keyword = step.Keyword,
        KeywordType = step.KeywordType.ToString(),
        Location = ToLocation(step.Location),
        Text = step.Text,
    };

    private static TableRowMessage ToRow(TableRow row) => new()
    {
        Cells = [.. row.Cells.Select(cell => new TableCellMessage { Location = ToLocation(cell.Location), Value = cell.Value })],
        Location = ToLocation(row.Location),
    };

    private static TagMessage ToTag(Tag tag) => new() { Location = ToLocation(tag.Location), Name = tag.Name };

    private static CommentMessage ToComment(Comment comment) =>
        new() { Location = ToLocation(comment.Location), Text = comment.Text };

    private static LocationMessage ToLocation(Position location) =>
        new() { Column = location.Column, Line = location.Line };

    private static string Format(GherkinDocumentMessage document) =>
        JsonSerializer.Serialize(document, CucumberJsonContext.Default.GherkinDocumentMessage);
}

/// <summary>
/// Cucumber's bookkeeping fields (ids, ast node ids and uris) are accepted on any message but ignored in comparison.
/// Every other unknown member is refused by each DTO's <see cref="JsonUnmappedMemberHandlingAttribute"/>.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal abstract record BookkeepingMessage
{
    private string? _bookkeeping;
    private string[]? _bookkeepingList;

    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get => _bookkeeping; set => _bookkeeping = null; }

    [JsonPropertyName("uri")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Uri { get => _bookkeeping; set => _bookkeeping = null; }

    [JsonPropertyName("astNodeIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? AstNodeIds { get => _bookkeepingList; set => _bookkeepingList = null; }

    [JsonPropertyName("astNodeId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AstNodeId { get => _bookkeeping; set => _bookkeeping = null; }
}

/// <summary>Cucumber's <c>gherkinDocument</c> envelope in <c>.ast.ndjson</c>.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GherkinDocumentEnvelope : BookkeepingMessage
{
    public GherkinDocumentMessage? GherkinDocument { get; init; }
}

/// <summary>Cucumber's <c>gherkinDocument</c> message, projected to the fields Proofmark compares.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GherkinDocumentMessage : BookkeepingMessage
{
    public List<CommentMessage> Comments { get; init; } = [];

    public FeatureMessage? Feature { get; init; }
}

/// <summary>One comment in Cucumber's <c>gherkinDocument</c> message.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CommentMessage : BookkeepingMessage
{
    public LocationMessage Location { get; init; } = new();

    public string Text { get; init; } = string.Empty;
}

/// <summary>Cucumber's <c>feature</c> node.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record FeatureMessage : BookkeepingMessage
{
    public List<FeatureChildMessage> Children { get; init; } = [];

    public string Description { get; init; } = string.Empty;

    public string Keyword { get; init; } = string.Empty;

    public string Language { get; init; } = string.Empty;

    public LocationMessage Location { get; init; } = new();

    public string Name { get; init; } = string.Empty;

    public List<TagMessage> Tags { get; init; } = [];
}

/// <summary>One child of a feature or rule: exactly one of background, rule or scenario is set.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record FeatureChildMessage : BookkeepingMessage
{
    public BackgroundMessage? Background { get; init; }

    public RuleMessage? Rule { get; init; }

    public ScenarioMessage? Scenario { get; init; }
}

/// <summary>Cucumber's <c>rule</c> node.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record RuleMessage : BookkeepingMessage
{
    public List<FeatureChildMessage> Children { get; init; } = [];

    public string Description { get; init; } = string.Empty;

    public string Keyword { get; init; } = string.Empty;

    public LocationMessage Location { get; init; } = new();

    public string Name { get; init; } = string.Empty;

    public List<TagMessage> Tags { get; init; } = [];
}

/// <summary>Cucumber's <c>background</c> node.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record BackgroundMessage : BookkeepingMessage
{
    public string Description { get; init; } = string.Empty;

    public string Keyword { get; init; } = string.Empty;

    public LocationMessage Location { get; init; } = new();

    public string Name { get; init; } = string.Empty;

    public List<StepMessage> Steps { get; init; } = [];
}

/// <summary>Cucumber's <c>scenario</c> node.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ScenarioMessage : BookkeepingMessage
{
    public string Description { get; init; } = string.Empty;

    public List<ExamplesMessage> Examples { get; init; } = [];

    public string Keyword { get; init; } = string.Empty;

    public LocationMessage Location { get; init; } = new();

    public string Name { get; init; } = string.Empty;

    public List<StepMessage> Steps { get; init; } = [];

    public List<TagMessage> Tags { get; init; } = [];
}

/// <summary>Cucumber's <c>examples</c> block.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ExamplesMessage : BookkeepingMessage
{
    public string Description { get; init; } = string.Empty;

    public string Keyword { get; init; } = string.Empty;

    public LocationMessage Location { get; init; } = new();

    public string Name { get; init; } = string.Empty;

    public List<TableRowMessage> TableBody { get; init; } = [];

    public TableRowMessage? TableHeader { get; init; }

    public List<TagMessage> Tags { get; init; } = [];
}

/// <summary>One step in Cucumber's <c>gherkinDocument</c> message.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record StepMessage : BookkeepingMessage
{
    public DataTableMessage? DataTable { get; init; }

    public DocStringMessage? DocString { get; init; }

    public string Keyword { get; init; } = string.Empty;

    public string KeywordType { get; init; } = string.Empty;

    public LocationMessage Location { get; init; } = new();

    public string Text { get; init; } = string.Empty;
}

/// <summary>A step's data table.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record DataTableMessage : BookkeepingMessage
{
    public LocationMessage Location { get; init; } = new();

    public List<TableRowMessage> Rows { get; init; } = [];
}

/// <summary>A step's doc string.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record DocStringMessage : BookkeepingMessage
{
    public string Content { get; init; } = string.Empty;

    public string Delimiter { get; init; } = string.Empty;

    public LocationMessage Location { get; init; } = new();

    public string? MediaType { get; init; }
}

/// <summary>A data table row or Examples header row.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TableRowMessage : BookkeepingMessage
{
    public List<TableCellMessage> Cells { get; init; } = [];

    public LocationMessage Location { get; init; } = new();
}

/// <summary>One cell of a data table row.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TableCellMessage : BookkeepingMessage
{
    public LocationMessage Location { get; init; } = new();

    public string Value { get; init; } = string.Empty;
}

/// <summary>A tag on a feature, rule, scenario or Examples block.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TagMessage : BookkeepingMessage
{
    public LocationMessage Location { get; init; } = new();

    public string Name { get; init; } = string.Empty;
}

/// <summary>Cucumber's <c>location</c> message.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record LocationMessage : BookkeepingMessage
{
    public int Column { get; init; }

    public int Line { get; init; }
}

/// <summary>Cucumber's <c>parseError</c> envelope in <c>.errors.ndjson</c>.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ParseErrorEnvelope : BookkeepingMessage
{
    public ParseErrorMessage? ParseError { get; init; }
}

/// <summary>Cucumber's <c>parseError</c> message.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ParseErrorMessage : BookkeepingMessage
{
    public string Message { get; init; } = string.Empty;

    public ParseErrorSourceMessage? Source { get; init; }
}

/// <summary>The source location Cucumber attaches to a parse error.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ParseErrorSourceMessage : BookkeepingMessage
{
    public LocationMessage Location { get; init; } = new();
}

/// <summary>Source-generated JSON for Cucumber's tree and error messages, without per-call options.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(GherkinDocumentEnvelope))]
[JsonSerializable(typeof(GherkinDocumentMessage))]
[JsonSerializable(typeof(ParseErrorEnvelope))]
internal sealed partial class CucumberJsonContext : JsonSerializerContext
{
}
