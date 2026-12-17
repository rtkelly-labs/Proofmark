using Proofmark.Expressions;
using Proofmark.Scenarios.Common;
using Proofmark.Scenarios.Gherkin;

namespace Proofmark.Scenarios;

/// <summary>The outcome of <see cref="ScenarioParser.Parse"/>.</summary>
public sealed record ScenarioParseResult
{
    internal ScenarioParseResult(GherkinDocument document, IReadOnlyList<Claim> claims, IReadOnlyList<Diagnostic> diagnostics)
    {
        Document = document;
        Claims = EquatableList.Of(claims);
        Diagnostics = EquatableList.Of(diagnostics);
    }

    /// <summary>The Gherkin document, with every line that could be read.</summary>
    public GherkinDocument Document { get; }

    /// <summary>
    /// One claim per scenario, in source order. A scenario gives none when it is refused, when a Gherkin error falls in
    /// it, or when its Background (or its feature) could not be read whole: a claim never runs on part of its setup.
    /// </summary>
    public IReadOnlyList<Claim> Claims { get; }

    /// <summary>Every diagnostic, Gherkin's and the scenarios', in source order.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }
}

/// <summary>
/// Reads a <c>.feature</c> text into claims. Every step is an expression: <c>Given</c> a condition or a prior call,
/// <c>When</c> the one call under test, <c>Then</c> its outcome, then <c>And x not called</c> notes. And, But and
/// <c>*</c> continue the step before. Background steps come first in each scenario's Given, except a named one,
/// <c>Given (big = Limit() == 100)</c>, which is a definition a scenario applies with <c>Given big</c>. The scenario's
/// description lines are its prose notes, after its checked ones.
/// </summary>
public static class ScenarioParser
{
    /// <summary>Reads a <c>.feature</c> text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">Checked before each line, scenario and step.</param>
    /// <returns>
    /// <c>"Feature: f\n Scenario: s\n  When 1 -- Inc()\n  Then 2" ──▶ one claim: when 1 -- Inc(), then 2</c>.
    /// </returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static ScenarioParseResult Parse(string text, CancellationToken cancellationToken = default)
    {
        // Stryker disable once Statement : GherkinParser.Parse refuses null with the same parameter name
        ArgumentNullException.ThrowIfNull(text);
        var gherkin = GherkinParser.Parse(text, cancellationToken);
        if (gherkin.Document.Feature is not { } feature)
        {
            return new ScenarioParseResult(gherkin.Document, EquatableList<Claim>.Empty, gherkin.Diagnostics);
        }

        List<Diagnostic> diagnostics = [];
        var claims = new ScenarioBuilder(text, diagnostics, [.. gherkin.Broken], cancellationToken).Feature(feature);
        var all = gherkin.Diagnostics.Concat(diagnostics).OrderBy(static d => d.Position.Line).ThenBy(static d => d.Position.Column);
        return new ScenarioParseResult(gherkin.Document, EquatableList.Of(claims), EquatableList.Of(all));
    }
}

/// <summary>
/// Builds claims from a Gherkin tree, with spans into the whole text. A node Gherkin could not read whole is
/// <paramref name="broken"/>: a broken scenario is skipped, and a broken feature, rule or Background leaves the
/// scenarios under it checked but without claims.
/// </summary>
internal sealed class ScenarioBuilder(
    string text,
    List<Diagnostic> diagnostics,
    HashSet<Position> broken,
    CancellationToken cancellationToken)
{
    private const int MostNamesShown = 10;

    private readonly string[] _lines = text.Split('\n');

    private readonly int[] _lineStarts = LineStarts(text);

    private Feature _feature = null!;

    public List<Claim> Feature(Feature feature)
    {
        _feature = feature;
        List<Claim> claims = [];
        Children(feature.Children, null, new Setup(), !broken.Contains(feature.Location), claims);
        return claims;
    }

    /// <summary>
    /// Reads a feature's or rule's children; with <paramref name="whole"/> false they are checked only.
    /// </summary>
    private void Children(IReadOnlyList<IFeatureChild> children, Rule? rule, Setup background, bool whole, List<Claim> claims)
    {
        var setup = background.Copy();
        foreach (var child in children)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (child)
            {
                case Background own when broken.Contains(own.Location):
                    whole = false;
                    break;
                case Background own:
                    var start = diagnostics.Count;
                    Background(own, setup);
                    whole &= diagnostics.Count == start;
                    break;
                case Rule nested:
                    Children(nested.Children, nested, setup, whole && !broken.Contains(nested.Location), claims);
                    break;
                default:
                    var scenario = (Scenario)child;
                    if (!broken.Contains(scenario.Location) && Scenario(scenario, rule, setup) is { } claim && whole)
                    {
                        claims.Add(claim);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Adds a Background's Givens to <paramref name="setup"/>. A named one, <c>Given (big = Limit() == 100)</c>, is a
    /// definition instead: it applies only where a scenario names it, <c>Given big</c>.
    /// </summary>
    private void Background(Background background, Setup setup)
    {
        var kind = StepKeywordType.Unknown;
        foreach (var step in background.Steps)
        {
            if (Kind(step, ref kind) is not { } stepKind)
            {
                continue;
            }

            if (stepKind != StepKeywordType.Context)
            {
                Refuse(
                    "PM0608",
                    $"a Background holds Given steps only; move '{Strings.Quote(step.Keyword.Trim())} {Strings.Quote(step.Text)}' into a scenario",
                    step.Location,
                    step.Keyword.Length + step.Text.Length);
                continue;
            }

            if (Usable(step, null) is not { } reader || reader.ReadGiven() is not { } one)
            {
                continue;
            }

            if (one is not GivenCondition { Name: { } name } named)
            {
                setup.Givens.Add(one);
                continue;
            }

            var at = Offset(step.TextLocation) + step.Text.IndexOf(name, 1, StringComparison.Ordinal);
            if (setup.Definitions.TryGetValue(name, out var first))
            {
                diagnostics.Add(new Diagnostic(
                    "PM0628",
                    new Source(text),
                    new Span(at, at + name.Length),
                    new Span(first.At, first.At),
                    place => $"'{Strings.Quote(name)}' is already defined at {place}; give each definition its own name"));
                continue;
            }

            setup.Definitions[name] = (named, at);
        }
    }

    private Claim? Scenario(Scenario scenario, Rule? rule, Setup background)
    {
        var start = diagnostics.Count;
        var outline = ReadOutline(scenario);
        List<IClaimGiven> given = [.. background.Givens];
        ClaimWhen? when = null;
        Step? whenStep = null;
        List<IClaimOutcome> then = [];
        List<IClaimNote> notes = [];
        var kind = StepKeywordType.Unknown;
        var reached = StepKeywordType.Unknown;
        foreach (var step in scenario.Steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Kind(step, ref kind) is not { } stepKind || !InOrder(step, stepKind, whenStep, ref reached))
            {
                continue;
            }

            if (Usable(step, outline) is not { } reader)
            {
                continue;
            }

            switch (stepKind)
            {
                case StepKeywordType.Context:
                    if (reader.ReadGiven() is { } one)
                    {
                        given.Add(background.Resolve(one));
                    }

                    break;
                case StepKeywordType.Action:
                    whenStep = step;
                    when = reader.ReadWhen();
                    break;
                default:
                    if (then.Count > 0 && reader.ReadNote() is { } note)
                    {
                        notes.Add(note);
                    }
                    else
                    {
                        then.Add(reader.ReadOutcome());
                    }

                    break;
            }
        }

        if (diagnostics.Count > start)
        {
            return null;
        }

        if (whenStep is null)
        {
            Refuse(
                "PM0604",
                $"the scenario has no When; a scenario has one call under test, e.g. When cart, card {ClaimArrows.Call} _orders.Place(cart, card)",
                scenario.Location,
                scenario.Keyword.Length);
            return null;
        }

        if (reached != StepKeywordType.Outcome)
        {
            Refuse(
                "PM0605",
                "the scenario has no Then; say what the call gives, e.g. Then Ok(1)",
                scenario.Location,
                scenario.Keyword.Length);
            return null;
        }

        var origin = new ClaimOrigin(
            scenario.Location,
            _feature.Name,
            rule?.Name,
            scenario.Name,
            _feature.Tags,
            rule?.Tags ?? EquatableList<Tag>.Empty,
            scenario.Tags);
        return new Claim(
            origin,
            EquatableList.Of(given),
            when!,
            EquatableList.Of(then),
            EquatableList.Of([.. notes, .. Description(scenario)]),
            EquatableList.Of(outline?.Examples ?? []));
    }

    /// <summary>The step's kind, with And, But and <c>*</c> taking the kind before them.</summary>
    private StepKeywordType? Kind(Step step, ref StepKeywordType previous)
    {
        if (step.KeywordType is StepKeywordType.Context or StepKeywordType.Action or StepKeywordType.Outcome)
        {
            previous = step.KeywordType;
            return previous;
        }

        if (previous == StepKeywordType.Unknown)
        {
            Refuse(
                "PM0607",
                $"'{step.Keyword.Trim()}' continues the step before it, but there is none; start with Given, When or Then",
                step.Location,
                step.Keyword.Trim().Length);
            return null;
        }

        return previous;
    }

    /// <summary>Whether the step keeps the order Given, one When, Then.</summary>
    private bool InOrder(Step step, StepKeywordType kind, Step? whenStep, ref StepKeywordType reached)
    {
        if (kind == StepKeywordType.Action && whenStep is not null)
        {
            Refuse(
                "PM0601",
                "a scenario has one call under test; move setup calls into Given",
                step.Location,
                step.Keyword.Length + step.Text.Length);
            return false;
        }

        if (kind < reached)
        {
            Refuse(
                "PM0606",
                $"a {Name(kind)} can't come after the {Name(reached)}; a scenario reads Given, When, Then",
                step.Location,
                step.Keyword.Length + step.Text.Length);
            return false;
        }

        reached = kind;
        return true;
    }

    private static string Name(StepKeywordType kind) => kind switch
    {
        StepKeywordType.Context => "Given",
        StepKeywordType.Action => "When",
        _ => "Then",
    };

    /// <summary>A reader over the step's text, or <see langword="null"/> when the step can't be read.</summary>
    private ClaimLineReader? Usable(Step step, Outline? outline)
    {
        if (step.DataTable is not null || step.DocString is not null)
        {
            var at = step.DataTable?.Location ?? step.DocString!.Location;
            Refuse(
                "PM0609",
                "a step's data table or doc string means nothing to Proofmark; put the value in the step, or use Examples",
                at,
                1);
            return null;
        }

        if (step.Text.Length == 0)
        {
            Refuse(
                "PM0627",
                $"the step is empty; write an expression after '{step.Keyword.Trim()}'",
                step.Location,
                step.Keyword.Length);
            return null;
        }

        var parsed = outline is null ? null : outline.Blank(step, this);
        return new ClaimLineReader(step.Text, Offset(step.TextLocation), step.TextLocation, diagnostics, parsed);
    }

    /// <summary>The scenario's description lines, each a prose note where it sits in the text.</summary>
    private List<IClaimNote> Description(Scenario scenario)
    {
        List<IClaimNote> notes = [];
        if (scenario.Description.Length == 0)
        {
            return notes;
        }

        // The description's lines are the document's in order, less comments and the blank lines before the first
        // (blank lines after a comment belong to the description, as in Cucumber's Gherkin).
        var line = scenario.Location.Line;
        foreach (var described in scenario.Description.Split('\n'))
        {
            var wanted = described.Trim();
            while (IsComment(_lines[line]) || !string.Equals(_lines[line].Trim(), wanted, StringComparison.Ordinal))
            {
                line++;
            }

            var raw = _lines[line].TrimEnd('\r');
            if (wanted.Length > 0)
            {
                var position = new Position(line + 1, raw.Length - raw.TrimStart().Length + 1);
                var from = Offset(position);
                notes.Add(new ProseNote(new ClaimText(wanted, new Span(from, from + wanted.Length), position, null)));
            }

            line++;
        }

        return notes;
    }

    private static bool IsComment(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.Length > 0 && trimmed[0] == '#';
    }

    private Outline? ReadOutline(Scenario scenario)
    {
        if (scenario.Examples.Count == 0)
        {
            return null;
        }

        List<ClaimExamples> examples = [];
        foreach (var block in scenario.Examples)
        {
            List<string> columns = [];
            foreach (var cell in block.TableHeader?.Cells ?? [])
            {
                var tokens = Lexer.Tokenize(new Source(cell.Value)).Tokens;
                if (tokens.Count != 2 || tokens[0].Kind != TokenKind.Identifier)
                {
                    Refuse(
                        "PM0630",
                        $"'{Strings.Quote(cell.Value)}' is not a name; an Examples column is a name, e.g. answer",
                        cell.Location,
                        Math.Max(RawLength(cell), 1));
                }

                columns.Add(cell.Value);
            }

            List<IReadOnlyList<ClaimText>> rows = [];
            foreach (var row in block.TableBody)
            {
                rows.Add(EquatableList.Of(row.Cells.Select(Cell)));
            }

            examples.Add(new ClaimExamples(block.Location, block.Name, block.Tags, EquatableList.Of(columns), EquatableList.Of(rows)));
        }

        return new Outline(examples);
    }

    /// <summary>
    /// The cell's value read as an expression. The value is unescaped, so its span and every diagnostic are mapped back
    /// to the raw row: <c>\|</c> is two characters there, and <c>\n</c> stays on the row's line.
    /// </summary>
    private ClaimText Cell(TableCell cell)
    {
        var line = _lines[cell.Location.Line - 1].TrimEnd('\r');
        var column = cell.Location.Column - 1;
        var map = GherkinLine.CellMap(line, column, cell.Value.Length);
        var from = Offset(cell.Location);
        var located = new ClaimText(cell.Value, new Span(from, from + map[cell.Value.Length]), cell.Location, null);
        List<Diagnostic> found = [];
        var read = ExpressionReader.Read(located, found, cell.Value);
        var source = new Source(line, cell.Location.Line, 1);
        var parsed = new Source(cell.Value, cell.Location.Line, cell.Location.Column);
        int Raw(int offset) => column + map[Math.Min(offset, cell.Value.Length)];
        foreach (var diagnostic in found)
        {
            Span? related = diagnostic.Related is { } at ? new Span(Raw(OffsetOf(parsed, at)), Raw(OffsetOf(parsed, at))) : null;
            diagnostics.Add(new Diagnostic(
                diagnostic.Code,
                source,
                new Span(Raw(diagnostic.Span.Start), Raw(diagnostic.Span.End)),
                related,
                place => diagnostic.MessageWith(_ => place)));
        }

        return read;
    }

    /// <summary>
    /// The offset in <paramref name="source"/> that <paramref name="position"/> locates. The position came from the same
    /// source, so the search ends.
    /// </summary>
    private static int OffsetOf(Source source, Position position)
    {
        var offset = 0;
        while (source.Locate(offset) != position)
        {
            offset++;
        }

        return offset;
    }

    /// <summary>How many characters of its raw row a cell's value takes, escapes included.</summary>
    private int RawLength(TableCell cell)
    {
        var line = _lines[cell.Location.Line - 1];
        return GherkinLine.CellMap(line, cell.Location.Column - 1, cell.Value.Length)[cell.Value.Length];
    }

    private int Offset(Position position) => _lineStarts[position.Line - 1] + position.Column - 1;

    private void Refuse(string code, string message, Position at, int length)
    {
        var line = _lines[at.Line - 1].TrimEnd('\r');
        var source = new Source(line, at.Line, 1);
        diagnostics.Add(new Diagnostic(code, message, source, new Span(at.Column - 1, Math.Min(at.Column - 1 + length, line.Length))));
    }

    private static int[] LineStarts(string text)
    {
        List<int> starts = [0];
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        return [.. starts];
    }

    /// <summary>A scenario outline's examples, and how its steps' placeholders are read.</summary>
    private sealed class Outline(List<ClaimExamples> examples)
    {
        public List<ClaimExamples> Examples { get; } = examples;

        /// <summary>
        /// The step's text with each <c>&lt;name&gt;</c> blanked to <c> name </c>, so it parses as the column's value.
        /// Refuses a placeholder with no column, and a bare column name that would read as the column.
        /// </summary>
        public string Blank(Step step, ScenarioBuilder builder)
        {
            var chars = step.Text.ToCharArray();
            var tokens = Lexer.Tokenize(new Source(step.Text)).Tokens;
            HashSet<int> placeholders = [];
            // Stryker disable once Equality : the last token is the end, never an identifier, so a placeholder can't end there
            for (var i = 0; i + 2 < tokens.Count; i++)
            {
                if (tokens[i].Kind == TokenKind.Less && tokens[i + 1].Kind == TokenKind.Identifier &&
                    tokens[i + 2].Kind == TokenKind.Greater && tokens[i].Span.End == tokens[i + 1].Span.Start &&
                    tokens[i + 1].Span.End == tokens[i + 2].Span.Start)
                {
                    chars[tokens[i].Span.Start] = ' ';
                    chars[tokens[i + 2].Span.Start] = ' ';
                    _ = placeholders.Add(i + 1);
                    Check(step, tokens[i], tokens[i + 1].Text, tokens[i + 2].Span.End, builder);
                }
            }

            var scopes = new Scopes(tokens);
            for (var i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Kind == TokenKind.Identifier && !placeholders.Contains(i) && !scopes.Binds(i) &&
                    !IsFieldName(tokens, i) && tokens[i + 1].Kind != TokenKind.Colon &&
                    Examples.Exists(block => block.Columns.Contains(tokens[i].Text)))
                {
                    builder.Refuse(
                        "PM0631",
                        $"'{tokens[i].Text}' names an Examples column; write <{tokens[i].Text}> for the column, or rename the column",
                        new Position(step.TextLocation.Line, step.TextLocation.Column + tokens[i].Span.Start),
                        tokens[i].Text.Length);
                }
            }

            return new string(chars);
        }

        /// <summary>Whether the identifier is a selected field: <c>a.b</c> or <c>a.?b</c>, not a ternary <c>c ? b : d</c>.</summary>
        private static bool IsFieldName(IReadOnlyList<Token> tokens, int index) =>
            index > 0 && (tokens[index - 1].Kind == TokenKind.Dot ||
                (tokens[index - 1].Kind == TokenKind.Question && index > 1 && tokens[index - 2].Kind == TokenKind.Dot));

        private void Check(Step step, Token open, string name, int end, ScenarioBuilder builder)
        {
            foreach (var block in Examples)
            {
                if (!block.Columns.Contains(name))
                {
                    builder.Refuse(
                        "PM0603",
                        $"'<{Strings.Quote(name)}>' has no Examples column; the columns are: {Listed(block.Columns)}",
                        new Position(step.TextLocation.Line, step.TextLocation.Column + open.Span.Start),
                        end - open.Span.Start);
                }
            }
        }

        private static string Listed(IReadOnlyList<string> columns) =>
            columns.Count == 0
                ? "none"
                : columns.Count <= MostNamesShown
                    ? string.Join(", ", columns)
                    : $"{string.Join(", ", columns.Take(MostNamesShown))} and {columns.Count - MostNamesShown} more";
    }

    /// <summary>
    /// The names a step binds, each over the tokens where it is in scope: a lambda's parameters over its body
    /// (<c>x</c> in <c>x => x + 1</c>, up to the comma or bracket that ends the argument), and a macro's variable over
    /// the rest of its call (<c>x</c> in <c>xs.map(x, x * 2)</c>, but not in <c>xs</c>).
    /// </summary>
    private sealed class Scopes
    {
        private static readonly string[] Macros =
            ["all", "exists", "exists_one", "map", "filter", "existsOne", "transformList", "transformMap", "optMap", "optFlatMap"];

        private static readonly string[] TwoVariableMacros = ["all", "exists", "existsOne", "transformList", "transformMap"];

        private readonly IReadOnlyList<Token> _tokens;

        private readonly HashSet<int> _binders = [];

        private readonly List<(string Name, int From, int To)> _scopes = [];

        public Scopes(IReadOnlyList<Token> tokens)
        {
            _tokens = tokens;
            for (var i = 1; i < tokens.Count; i++)
            {
                if (tokens[i].Kind == TokenKind.Arrow)
                {
                    Lambda(i);
                }
                else if (tokens[i - 1].Kind == TokenKind.Dot && tokens[i].Kind == TokenKind.Identifier &&
                         Array.IndexOf(Macros, tokens[i].Text) >= 0 && tokens[i + 1].Kind == TokenKind.OpenParen &&
                         tokens[i + 2].Kind == TokenKind.Identifier && tokens[i + 3].Kind == TokenKind.Comma)
                {
                    Bind(i + 2, i + 4, End(i + 4, atComma: false));
                    if (Array.IndexOf(TwoVariableMacros, tokens[i].Text) >= 0 &&
                        tokens[i + 4].Kind == TokenKind.Identifier && tokens[i + 5].Kind == TokenKind.Comma)
                    {
                        Bind(i + 4, i + 6, End(i + 6, atComma: false));
                    }
                }
            }
        }

        /// <summary>Whether the identifier at <paramref name="index"/> is a bound name, or names one.</summary>
        public bool Binds(int index)
        {
            var name = _tokens[index].Text;
            return _binders.Contains(index) ||
                   _scopes.Exists(scope => scope.From <= index && index < scope.To && string.Equals(scope.Name, name, StringComparison.Ordinal));
        }

        /// <summary><c>x => …</c> or <c>(a, b) => …</c>, with the arrow at <paramref name="arrow"/>.</summary>
        private void Lambda(int arrow)
        {
            var end = End(arrow + 1, atComma: true);
            var j = arrow - 1;
            if (_tokens[j].Kind == TokenKind.CloseParen)
            {
                while (j > 0 && _tokens[j].Kind != TokenKind.OpenParen)
                {
                    j--;
                    if (_tokens[j].Kind == TokenKind.Identifier)
                    {
                        Bind(j, arrow + 1, end);
                    }
                }
            }
            else if (_tokens[j].Kind == TokenKind.Identifier)
            {
                Bind(j, arrow + 1, end);
            }
        }

        private void Bind(int binder, int from, int to)
        {
            _ = _binders.Add(binder);
            _scopes.Add((_tokens[binder].Text, from, to));
        }

        /// <summary>
        /// The token that ends a scope starting at <paramref name="from"/>: the bracket closing around it, a comma
        /// outside brackets when <paramref name="atComma"/>, or the end.
        /// </summary>
        private int End(int from, bool atComma)
        {
            var depth = 0;
            var i = from;
            for (; _tokens[i].Kind != TokenKind.End; i++)
            {
                var kind = _tokens[i].Kind;
                var closes = kind is TokenKind.CloseParen or TokenKind.CloseBracket or TokenKind.CloseBrace;
                if (depth == 0 && (closes || (atComma && kind == TokenKind.Comma)))
                {
                    break;
                }

                depth = ClaimLineReader.Nest(depth, kind);
            }

            return i;
        }
    }

    /// <summary>What a Background sets up for the scenarios under it: Givens, and named definitions.</summary>
    private sealed class Setup(List<IClaimGiven> givens, Dictionary<string, (GivenCondition Given, int At)> definitions)
    {
        public Setup()
            : this([], new(StringComparer.Ordinal))
        {
        }

        public List<IClaimGiven> Givens { get; } = givens;

        /// <summary>Each named Given, and where its name is in the text.</summary>
        public Dictionary<string, (GivenCondition Given, int At)> Definitions { get; } = definitions;

        public Setup Copy() => new([.. Givens], new(Definitions, StringComparer.Ordinal));

        /// <summary><c>Given big</c> ──▶ the definition named <c>big</c>; any other Given as it is.</summary>
        public IClaimGiven Resolve(IClaimGiven given) =>
            given is GivenCondition { Name: null } condition && Definitions.TryGetValue(condition.Text.Text, out var found)
                ? found.Given
                : given;
    }
}
