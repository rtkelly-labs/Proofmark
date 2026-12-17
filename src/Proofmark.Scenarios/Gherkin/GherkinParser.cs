using Proofmark.Expressions;
using Proofmark.Scenarios.Common;
using static Proofmark.Scenarios.Gherkin.GherkinLineKind;

namespace Proofmark.Scenarios.Gherkin;

/// <summary>
/// Reads Gherkin (English, plain <c>.feature</c> text) into a <see cref="GherkinDocument"/>. Proofmark adds nothing
/// to Gherkin: it reads exactly what Cucumber's parser reads, proven against Cucumber's own test data.
/// </summary>
public static class GherkinParser
{
    /// <summary>
    /// Parses a <c>.feature</c> text. Bad input gives errors, never an exception; the document keeps every line that
    /// could be read.
    /// </summary>
    /// <param name="text">The text, with <c>\n</c> or <c>\r\n</c> line breaks.</param>
    /// <param name="cancellationToken">Checked before each line.</param>
    /// <returns>
    /// <c>"Feature: Pay\n  Scenario: ok\n    Given x" ──▶ a document</c>;
    /// <c>"not gherkin" ──▶ PM0610 at 1:1</c>.
    /// </returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static GherkinParseResult Parse(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new GherkinReader(text).Read(cancellationToken);
    }
}

/// <summary>
/// The reader: a state machine over lines, one state per place in Cucumber's grammar (gherkin.berp). Each state lists
/// the line kinds it accepts, in Cucumber's order, so an unexpected line names exactly what Cucumber names. After an
/// unexpected line it stays in its state and reads on, so one pass reports every error.
/// </summary>
internal sealed class GherkinReader
{
    private static readonly string[] FeatureKeywords = ["Feature", "Business Need", "Ability"];
    private static readonly string[] RuleKeywords = ["Rule"];
    private static readonly string[] BackgroundKeywords = ["Background"];
    private static readonly string[] ScenarioKeywords = ["Example", "Scenario", "Scenario Outline", "Scenario Template"];
    private static readonly string[] ExamplesKeywords = ["Examples", "Scenarios"];

    // Longest first, so no keyword is read as a prefix of another.
    private static readonly (string Keyword, StepKeywordType Type)[] StepKeywords =
    [
        ("Given ", StepKeywordType.Context),
        ("When ", StepKeywordType.Action),
        ("Then ", StepKeywordType.Outcome),
        ("And ", StepKeywordType.Conjunction),
        ("But ", StepKeywordType.Conjunction),
        ("* ", StepKeywordType.Unknown),
    ];

    // How errors name each kind of line, indexed by GherkinLineKind.
    private static readonly string[] KindWords =
    [
        "a blank line",
        "a '# language:' line",
        "tags",
        "'Feature:'",
        "'Rule:'",
        "'Background:'",
        "'Scenario:'",
        "'Examples:'",
        "a step",
        "a doc string delimiter",
        "a table row",
        "a comment",
        "free text",
        "the end of the text",
    ];

    private static readonly GherkinLineKind[] FeatureNext = [BackgroundLine, TagLine, ScenarioLine, RuleLine];
    private static readonly GherkinLineKind[] BackgroundNext = [StepLine, TagLine, ScenarioLine, RuleLine];
    private static readonly GherkinLineKind[] ScenarioNext = [StepLine, TagLine, ExamplesLine, ScenarioLine, RuleLine];
    private static readonly GherkinLineKind[] ExamplesNext = [TableRowLine, TagLine, ExamplesLine, ScenarioLine, RuleLine];

    private static readonly GherkinLineKind[] StartKinds = [EndOfFile, LanguageLine, TagLine, FeatureLine, CommentLine, EmptyLine];
    private static readonly GherkinLineKind[] FeatureTagKinds = [TagLine, FeatureLine, CommentLine, EmptyLine];
    private static readonly GherkinLineKind[] RuleTagKinds = [TagLine, RuleLine, CommentLine, EmptyLine];
    private static readonly GherkinLineKind[] ScenarioTagKinds = [TagLine, ScenarioLine, CommentLine, EmptyLine];
    private static readonly GherkinLineKind[] ExamplesTagKinds = [TagLine, ExamplesLine, CommentLine, EmptyLine];
    private static readonly GherkinLineKind[] FeatureHeaderKinds = Header(FeatureNext);
    private static readonly GherkinLineKind[] FeatureDescriptionKinds = Description(FeatureNext);
    private static readonly GherkinLineKind[] BackgroundHeaderKinds = Header(BackgroundNext);
    private static readonly GherkinLineKind[] BackgroundDescriptionKinds = Description(BackgroundNext);
    private static readonly GherkinLineKind[] ScenarioHeaderKinds = Header(ScenarioNext);
    private static readonly GherkinLineKind[] ScenarioDescriptionKinds = Description(ScenarioNext);
    private static readonly GherkinLineKind[] ExamplesHeaderKinds = Header(ExamplesNext);
    private static readonly GherkinLineKind[] ExamplesDescriptionKinds = Description(ExamplesNext);
    private static readonly GherkinLineKind[] ExamplesTableKinds =
        [EndOfFile, TableRowLine, TagLine, ExamplesLine, ScenarioLine, RuleLine, CommentLine, EmptyLine];
    private static readonly GherkinLineKind[] DocStringKinds = [DocStringDelimiter, OtherLine];

    // What may follow a step, by whether a Background is open, then by what the step already has (nothing yet; a table
    // and a doc string; a doc string): fixed, so built once rather than for every line.
    private static readonly GherkinLineKind[][] ScenarioStepKinds = StepKindSets(ScenarioNext);
    private static readonly GherkinLineKind[][] BackgroundStepKinds = StepKindSets(BackgroundNext);

    private readonly List<GherkinLine> _lines = [];
    private readonly List<Diagnostic> _errors = [];
    private readonly List<GherkinErrorDetail> _details = [];
    private readonly Source _source;
    private readonly List<Comment> _comments = [];
    private readonly List<Position> _broken = [];

    private State _state;
    private int _index;
    private List<Tag> _tags = [];
    private FeatureBuilder? _feature;
    private NodeBuilder? _rule;
    private NodeBuilder? _background;
    private NodeBuilder? _scenario;
    private NodeBuilder? _examples;
    private StepBuilder? _step;
    private List<string> _description = [];
    private string? _docStringDelimiter;
    private int _docStringIndent;
    private int _docStringOffset;

    // An error read before the node it belongs to: on a bad tag line, or before the tags' node starts.
    private bool _breaksNext;

    public GherkinReader(string text)
    {
        _source = new Source(text);
        var raw = text.Split('\n');
        var offset = 0;
        var count = raw.Length;
        if (text.Length > 0 && text[text.Length - 1] == '\n')
        {
            count--;
        }

        for (var i = 0; i < count; i++)
        {
            var line = raw[i];
            var start = offset;
            offset += line.Length + 1;
            if (line.Length > 0 && line[line.Length - 1] == '\r')
            {
                line = line.Substring(0, line.Length - 1);
            }

            _lines.Add(new GherkinLine(line, i + 1, start));
        }
    }

    private enum NodeKind
    {
        Feature,
        Rule,
        Background,
        Scenario,
        Examples,
    }

    private enum State
    {
        Start,
        AfterLanguage,
        FeatureTags,
        FeatureHeader,
        FeatureDescription,
        RuleTags,
        RuleHeader,
        RuleDescription,
        BackgroundHeader,
        BackgroundDescription,
        ScenarioTags,
        ScenarioHeader,
        ScenarioDescription,
        ExamplesTags,
        ExamplesHeader,
        ExamplesDescription,
        ExamplesTable,

        // A step, then its argument: a table and maybe a doc string, or a doc string and maybe a table.
        Step,
        StepTable,
        StepTableDocString,
        StepTableDocStringDone,
        StepDocString,
        StepDocStringDone,
        StepDocStringTable,
    }

    public GherkinParseResult Read(CancellationToken cancellationToken)
    {
        for (_index = 0; _index < _lines.Count; _index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = _lines[_index];
            var expected = Expected();
            if (Match(expected, line) is { } kind)
            {
                Apply(kind, line);
            }
            else
            {
                Unexpected(expected, line);
            }
        }

        var atEnd = Expected();
        if (Array.IndexOf(atEnd, EndOfFile) < 0)
        {
            EndedEarly(atEnd);
        }

        return new GherkinParseResult(new GherkinDocument(_feature?.Build(), EquatableList.Of(_comments)), EquatableList.Of(_errors))
        {
            Details = EquatableList.Of(_details),
            Broken = EquatableList.Of(_broken),
        };
    }

    private static GherkinLineKind[] Header(GherkinLineKind[] next) => [EndOfFile, EmptyLine, CommentLine, .. next, OtherLine];

    private static GherkinLineKind[] Description(GherkinLineKind[] next) => [EndOfFile, CommentLine, .. next, OtherLine];

    private static GherkinLineKind[][] StepKindSets(GherkinLineKind[] next) =>
        [StepKinds(table: true, docString: true, next), StepKinds(table: false, docString: false, next), StepKinds(table: true, docString: false, next)];

    private static GherkinLineKind[] StepKinds(bool table, bool docString, GherkinLineKind[] next)
    {
        List<GherkinLineKind> kinds = [EndOfFile];
        if (table)
        {
            kinds.Add(TableRowLine);
        }

        if (docString)
        {
            kinds.Add(DocStringDelimiter);
        }

        foreach (var kind in next)
        {
            kinds.Add(kind);
        }

        kinds.Add(CommentLine);
        kinds.Add(EmptyLine);
        return [.. kinds];
    }

    private GherkinLineKind[] Expected()
    {
        var step = _background is null ? ScenarioStepKinds : BackgroundStepKinds;
        return _state switch
        {
            State.Start => StartKinds,
            State.AfterLanguage or State.FeatureTags => FeatureTagKinds,
            State.FeatureHeader or State.RuleHeader => FeatureHeaderKinds,
            State.FeatureDescription or State.RuleDescription => FeatureDescriptionKinds,
            State.RuleTags => RuleTagKinds,
            State.BackgroundHeader => BackgroundHeaderKinds,
            State.BackgroundDescription => BackgroundDescriptionKinds,
            State.ScenarioTags => ScenarioTagKinds,
            State.ScenarioHeader => ScenarioHeaderKinds,
            State.ScenarioDescription => ScenarioDescriptionKinds,
            State.ExamplesTags => ExamplesTagKinds,
            State.ExamplesHeader => ExamplesHeaderKinds,
            State.ExamplesDescription => ExamplesDescriptionKinds,
            State.ExamplesTable => ExamplesTableKinds,
            State.Step or State.StepTable => step[0],
            State.StepTableDocStringDone => step[1],
            State.StepDocStringDone or State.StepDocStringTable => step[2],
            _ => DocStringKinds,
        };
    }

    private GherkinLineKind? Match(GherkinLineKind[] expected, GherkinLine line)
    {
        foreach (var kind in expected)
        {
            if (Matches(kind, line))
            {
                return kind;
            }
        }

        return null;
    }

    private bool Matches(GherkinLineKind kind, GherkinLine line) => kind switch
    {
        LanguageLine => MatchesLanguage(line),
        TagLine => line.StartsWith("@"),
        FeatureLine => TitleKeyword(line, FeatureKeywords) is not null,
        RuleLine => TitleKeyword(line, RuleKeywords) is not null,
        BackgroundLine => TitleKeyword(line, BackgroundKeywords) is not null,
        ScenarioLine => TitleKeyword(line, ScenarioKeywords) is not null,
        ExamplesLine => TitleKeyword(line, ExamplesKeywords) is not null,
        StepLine => StepKeyword(line) is not null,
        DocStringDelimiter => DelimiterOf(line) is not null,
        TableRowLine => line.StartsWith("|"),
        CommentLine => line.StartsWith("#"),
        EmptyLine => line.IsEmpty,
        OtherLine => true,
        _ => false,
    };

    private bool MatchesLanguage(GherkinLine line)
    {
        var language = line.Language();
        if (language is null)
        {
            return false;
        }

        if (string.Equals(language, "en", StringComparison.Ordinal))
        {
            return true;
        }

        // Cucumber reports the language and reads the line on as a comment.
        Report(
            "PM0614",
            $"'{Strings.Quote(language)}' is not a supported language; Proofmark reads English Gherkin only",
            line,
            line.Indent,
            line.Trimmed.Length);
        return false;
    }

    private static string? TitleKeyword(GherkinLine line, string[] keywords)
    {
        foreach (var keyword in keywords)
        {
            if (line.StartsWithTitleKeyword(keyword))
            {
                return keyword;
            }
        }

        return null;
    }

    private static (string Keyword, StepKeywordType Type)? StepKeyword(GherkinLine line)
    {
        foreach (var step in StepKeywords)
        {
            if (line.StartsWith(step.Keyword))
            {
                return step;
            }
        }

        return null;
    }

    private string? DelimiterOf(GherkinLine line)
    {
        if (_docStringDelimiter is not null)
        {
            return line.StartsWith(_docStringDelimiter) ? _docStringDelimiter : null;
        }

        return line.StartsWith("\"\"\"") ? "\"\"\"" : line.StartsWith("```") ? "```" : null;
    }

    private void Apply(GherkinLineKind kind, GherkinLine line)
    {
        switch (kind)
        {
            case CommentLine:
                _comments.Add(new Comment(new Position(line.Number, 1), line.Text));
                _state = Describe(_state);
                break;
            case OtherLine:
                ReadOther(line);
                break;
            case LanguageLine:
                _state = State.AfterLanguage;
                break;
            case TagLine:
                ReadTags(line);
                break;
            case FeatureLine:
                _feature = new FeatureBuilder(Node(line, NodeKind.Feature, FeatureKeywords));
                _state = State.FeatureHeader;
                break;
            case RuleLine:
                _rule = Node(line, NodeKind.Rule, RuleKeywords);
                _feature!.Children.Add(_rule);
                _background = _scenario = _examples = null;
                _state = State.RuleHeader;
                break;
            case BackgroundLine:
                _background = Node(line, NodeKind.Background, BackgroundKeywords);
                Children.Add(_background);
                _state = State.BackgroundHeader;
                break;
            case ScenarioLine:
                _scenario = Node(line, NodeKind.Scenario, ScenarioKeywords);
                Children.Add(_scenario);
                _background = _examples = null;
                _state = State.ScenarioHeader;
                break;
            case ExamplesLine:
                _examples = Node(line, NodeKind.Examples, ExamplesKeywords);
                _scenario!.Examples.Add(_examples);
                _state = State.ExamplesHeader;
                break;
            case StepLine:
                var (keyword, type) = StepKeyword(line)!.Value;
                _step = new StepBuilder(
                    line.Start, keyword, type, line.RestTrimmed(keyword.Length), line.TextStart(keyword.Length));
                (_background ?? _scenario)!.Steps.Add(_step);
                _state = State.Step;
                break;
            case TableRowLine:
                ReadRow(line);
                break;
            case DocStringDelimiter:
                ReadDocStringDelimiter(line);
                break;
            default:
                // Blank lines carry nothing.
                break;
        }
    }

    private List<object> Children => _rule?.Children ?? _feature!.Children;

    private static State Describe(State state) => state switch
    {
        State.FeatureHeader => State.FeatureDescription,
        State.RuleHeader => State.RuleDescription,
        State.BackgroundHeader => State.BackgroundDescription,
        State.ScenarioHeader => State.ScenarioDescription,
        State.ExamplesHeader => State.ExamplesDescription,
        _ => state,
    };

    private NodeBuilder Node(GherkinLine line, NodeKind kind, string[] keywords)
    {
        var keyword = TitleKeyword(line, keywords)!;
        var node = new NodeBuilder(kind, line.Start, _tags, keyword, line.RestTrimmed(keyword.Length + 1));
        if (_breaksNext)
        {
            _breaksNext = false;
            _broken.Add(kind == NodeKind.Examples ? _scenario!.Location : node.Location);
        }

        _tags = [];
        _description = node.Description;
        return node;
    }

    private void ReadOther(GherkinLine line)
    {
        if (_state is State.StepDocString or State.StepTableDocString)
        {
            // Stryker disable once Equality : at equal indents both substrings are the same
            var text = _docStringIndent > line.Indent
                ? line.Text.Substring(line.Indent)
                : line.Text.Substring(_docStringIndent);
            _step!.DocStringLines.Add(Strings.Replace(Strings.Replace(text, "\\\"\\\"\\\"", "\"\"\""), "\\`\\`\\`", "```"));
            return;
        }

        _description.Add(line.Text);
        _state = Describe(_state);
    }

    private void ReadTags(GherkinLine line)
    {
        var tags = line.Tags(out var badTag);
        if (badTag >= 0)
        {
            var end = badTag + 1;
            while (end < line.Text.Length && line.Text[end] != '@')
            {
                end++;
            }

            var tag = line.Text.Substring(badTag, end - badTag).Trim();
            Report("PM0613", $"'{Strings.Quote(tag)}' is not a tag: a tag can't contain whitespace", line, badTag, tag.Length, tags: true);
        }

        switch (_state)
        {
            case State.Start or State.AfterLanguage:
                _state = State.FeatureTags;
                _tags = [];
                break;
            case State.FeatureTags or State.RuleTags or State.ScenarioTags or State.ExamplesTags:
                break;
            default:
                _tags = [];
                _state = Array.IndexOf(Expected(), ExamplesLine) >= 0 && LookAhead(ExamplesKeywords)
                    ? State.ExamplesTags
                    : LookAhead(ScenarioKeywords) ? State.ScenarioTags : State.RuleTags;
                break;
        }

        foreach (var tag in tags)
        {
            _tags.Add(tag);
        }
    }

    /// <summary>Whether the next line that is not blank, a comment or tags is a title line with one of these keywords.</summary>
    private bool LookAhead(string[] keywords)
    {
        for (var i = _index + 1; i < _lines.Count; i++)
        {
            var line = _lines[i];
            if (TitleKeyword(line, keywords) is not null)
            {
                return true;
            }

            if (!line.IsEmpty && !line.StartsWith("#") && !line.StartsWith("@"))
            {
                return false;
            }
        }

        return false;
    }

    private void ReadRow(GherkinLine line)
    {
        List<TableRow> rows;
        switch (_state)
        {
            case State.ExamplesHeader or State.ExamplesDescription or State.ExamplesTable:
                rows = _examples!.Rows;
                _state = State.ExamplesTable;
                break;
            case State.Step or State.StepDocStringDone:
                _step!.Table = rows = [];
                _state = _state == State.Step ? State.StepTable : State.StepDocStringTable;
                break;
            default:
                rows = _step!.Table!;
                break;
        }

        var row = new TableRow(line.Start, line.Cells());
        if (rows.Count > 0 && rows[0].Cells.Count != row.Cells.Count)
        {
            var expected = rows[0].Cells.Count;
            Report(
                "PM0612",
                $"this row has {Cells(row.Cells.Count)}, but the table's first row has {Cells(expected)}; " +
                "every row needs the same number of cells",
                line,
                line.Indent,
                line.Trimmed.Length);
        }

        rows.Add(row);
    }

    private void ReadDocStringDelimiter(GherkinLine line)
    {
        var delimiter = DelimiterOf(line)!;
        switch (_state)
        {
            case State.Step or State.StepTable:
                _step!.DocStringLocation = line.Start;
                _step.DocStringDelimiter = delimiter;
                _step.MediaType = line.RestTrimmed(delimiter.Length);
                _docStringDelimiter = delimiter;
                _docStringIndent = line.Indent;
                _docStringOffset = line.Offset + line.Indent;
                _state = _state == State.Step ? State.StepDocString : State.StepTableDocString;
                break;
            default:
                _docStringDelimiter = null;
                _state = _state == State.StepDocString ? State.StepDocStringDone : State.StepTableDocStringDone;
                break;
        }
    }

    private void Unexpected(GherkinLineKind[] expected, GherkinLine line)
    {
        var found = line.Trimmed;
        Report("PM0610", $"'{Strings.Quote(found)}' can't come here; expected {Describe(expected)}", line, line.Indent, found.Length);
        _details.Add(new GherkinErrorDetail(EquatableList.Of(expected), found));
    }

    private void EndedEarly(GherkinLineKind[] expected)
    {
        var end = _source.Text.Length;
        var delimiter = _docStringDelimiter;
        _errors.Add(delimiter is null
            ? new Diagnostic("PM0611", $"the text ended too soon; expected {Describe(expected)}", _source, new Span(end, end))
            : new Diagnostic(
                "PM0611",
                _source,
                new Span(end, end),
                new Span(_docStringOffset, _docStringOffset),
                at => $"the doc string opened at {at} is never closed; close it with {delimiter} on its own line"));
        _details.Add(new GherkinErrorDetail(EquatableList.Of(expected), null));
        Break(tags: false);
    }

    private void Report(string code, string message, GherkinLine line, int index, int length, bool tags = false)
    {
        var start = line.Offset + index;
        _errors.Add(new Diagnostic(code, message, _source, new Span(start, start + length)));
        Break(tags);
    }

    /// <summary>
    /// Marks the node an error falls in. A bad tag line breaks the node it tags. Before the feature, or between tags
    /// and their node, an error breaks the node to come and the one open, since the line could belong to either.
    /// </summary>
    private void Break(bool tags)
    {
        if (tags)
        {
            _breaksNext = true;
            return;
        }

        // Tags go to ScenarioTags or ExamplesTags only when that title is the next line, so no error lands there.
        if (_state is State.Start or State.AfterLanguage or State.FeatureTags or State.RuleTags)
        {
            _breaksNext = true;
        }

        if ((_background ?? _scenario ?? _rule ?? _feature?.Node) is { } current)
        {
            _broken.Add(current.Location);
        }
    }

    private static string Cells(int count) =>
        count == 1 ? "1 cell" : count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " cells";

    private static string Describe(GherkinLineKind[] kinds)
    {
        var words = new string[kinds.Length];
        for (var i = 0; i < kinds.Length; i++)
        {
            words[i] = KindWords[(int)kinds[i]];
        }

        // Every list names at least two kinds.
        return string.Join(", ", words, 0, words.Length - 1) + " or " + words[words.Length - 1];
    }

    private sealed class NodeBuilder(NodeKind kind, Position location, List<Tag> tags, string keyword, string name)
    {
        public NodeKind Kind { get; } = kind;

        public Position Location { get; } = location;

        public List<Tag> Tags { get; } = tags;

        public string Keyword { get; } = keyword;

        public string Name { get; } = name;

        public List<string> Description { get; } = [];

        public List<object> Children { get; } = [];

        public List<StepBuilder> Steps { get; } = [];

        public List<NodeBuilder> Examples { get; } = [];

        public List<TableRow> Rows { get; } = [];

        public string BuildDescription()
        {
            var count = Description.Count;
            while (count > 0 && string.IsNullOrWhiteSpace(Description[count - 1]))
            {
                count--;
            }

            return string.Join("\n", Description.GetRange(0, count));
        }

        public Rule BuildRule() =>
            new(Location, EquatableList.Of(Tags), Keyword, Name, BuildDescription(), BuildChildren(Children));

        public Background BuildBackground() =>
            new(Location, Keyword, Name, BuildDescription(), EquatableList.Of(Steps.ConvertAll(s => s.Build())));

        public Scenario BuildScenario() =>
            new(Location, EquatableList.Of(Tags), Keyword, Name, BuildDescription(),
                EquatableList.Of(Steps.ConvertAll(s => s.Build())),
                EquatableList.Of(Examples.ConvertAll(e => e.BuildExamples())));

        public Examples BuildExamples() =>
            new(Location, EquatableList.Of(Tags), Keyword, Name, BuildDescription(), Rows.Count > 0 ? Rows[0] : null,
                EquatableList.Of(Rows.Skip(1)));

        public static EquatableList<IFeatureChild> BuildChildren(List<object> children) =>
            EquatableList.Of(children.ConvertAll(child => child switch
            {
                NodeBuilder { Kind: NodeKind.Rule } rule => (IFeatureChild)rule.BuildRule(),
                NodeBuilder { Kind: NodeKind.Background } background => background.BuildBackground(),
                _ => ((NodeBuilder)child).BuildScenario(),
            }));
    }

    private sealed class FeatureBuilder(NodeBuilder node)
    {
        public NodeBuilder Node => node;

        public List<object> Children => node.Children;

        public Feature Build() =>
            new(node.Location, EquatableList.Of(node.Tags), "en", node.Keyword, node.Name, node.BuildDescription(),
                NodeBuilder.BuildChildren(node.Children));
    }

    private sealed class StepBuilder(
        Position location,
        string keyword,
        StepKeywordType type,
        string text,
        Position textLocation)
    {
        public List<TableRow>? Table { get; set; }

        public Position DocStringLocation { get; set; }

        public string? DocStringDelimiter { get; set; }

        // Stryker disable once String : opening a doc string always sets its media type, so the default is never read
        public string MediaType { get; set; } = "";

        public List<string> DocStringLines { get; } = [];

        public Step Build() =>
            new(
                location,
                keyword,
                type,
                text,
                textLocation,
                Table is null ? null : new DataTable(Table[0].Location, EquatableList.Of(Table)),
                DocStringDelimiter is null
                    ? null
                    : new DocString(
                        DocStringLocation,
                        MediaType.Length == 0 ? null : MediaType,
                        string.Join("\n", DocStringLines),
                        DocStringDelimiter));
    }
}
