namespace Proofmark.Scenarios.Gherkin;

/// <summary>The kinds of line Gherkin reads, named in errors as what was expected.</summary>
public enum GherkinLineKind
{
    /// <summary>The end of the text.</summary>
    EndOfFile,

    /// <summary>A <c># language: xx</c> line.</summary>
    LanguageLine,

    /// <summary>A line of <c>@tags</c>.</summary>
    TagLine,

    /// <summary>A <c>Feature:</c> line.</summary>
    FeatureLine,

    /// <summary>A <c>Rule:</c> line.</summary>
    RuleLine,

    /// <summary>A <c>Background:</c> line.</summary>
    BackgroundLine,

    /// <summary>A <c>Scenario:</c> or <c>Scenario Outline:</c> line.</summary>
    ScenarioLine,

    /// <summary>An <c>Examples:</c> line.</summary>
    ExamplesLine,

    /// <summary>A step: <c>Given</c>, <c>When</c>, <c>Then</c>, <c>And</c>, <c>But</c> or <c>*</c>.</summary>
    StepLine,

    /// <summary>A doc string delimiter, <c>"""</c> or <c>```</c>.</summary>
    DocStringDelimiter,

    /// <summary>A <c>| … |</c> table row.</summary>
    TableRowLine,

    /// <summary>A <c>#</c> comment.</summary>
    CommentLine,

    /// <summary>A blank line.</summary>
    EmptyLine,

    /// <summary>Any other text: a description line, or a doc string line.</summary>
    OtherLine,
}

/// <summary>
/// Why a Gherkin text was refused. Errors are values: <see cref="GherkinParser.Parse(string)"/> never throws for bad
/// input.
/// </summary>
/// <remarks>
/// <c>"not gherkin" ──▶ PM0610 at 1:1</c>, with <see cref="Expected"/> the line kinds that could have come there and
/// <see cref="Found"/> the trimmed line.
/// </remarks>
/// <param name="Code">The stable code, such as <c>PM0610</c>.</param>
/// <param name="Location">Where the fault is; for an early end of file, the line after the last, column 1.</param>
/// <param name="Message">The whole message, starting with the code.</param>
/// <param name="Expected">The kinds of line that could have come here, in Cucumber's order; empty for other errors.</param>
/// <param name="Found">The trimmed text of the unexpected line, or <see langword="null"/>.</param>
public sealed record GherkinError(
    string Code,
    SourceLocation Location,
    string Message,
    IReadOnlyList<GherkinLineKind> Expected,
    string? Found);

/// <summary>The outcome of <see cref="GherkinParser.Parse(string)"/>: a document, or the errors that refused it.</summary>
/// <param name="Document">The document, or <see langword="null"/> when there are errors.</param>
/// <param name="Errors">Every error found, in source order; empty when <see cref="Document"/> is set.</param>
public sealed record GherkinParseResult(GherkinDocument? Document, IReadOnlyList<GherkinError> Errors);
