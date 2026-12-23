using Proofmark.Expressions;
using Proofmark.Scenarios.Common;

namespace Proofmark.Scenarios.Gherkin;

/// <summary>The kinds of line Gherkin reads, named in errors as what was expected.</summary>
internal enum GherkinLineKind
{
    /// <summary>A blank line.</summary>
    EmptyLine,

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

    /// <summary>Any other text: a description line, or a doc string line.</summary>
    OtherLine,

    /// <summary>The end of the text.</summary>
    EndOfFile,
}

/// <summary>
/// The outcome of <see cref="GherkinParser.Parse"/>: the document, and the diagnostics for any line it could not
/// read. Bad input gives diagnostics, never an exception.
/// </summary>
/// <remarks>
/// <c>"Feature: Pay" ──▶ a document</c>; <c>"not gherkin" ──▶ an empty document, and PM0610 at 1:1</c>.
/// </remarks>
public sealed record GherkinParseResult
{
    internal GherkinParseResult(GherkinDocument document, IReadOnlyList<Diagnostic> diagnostics)
    {
        Document = document;
        Diagnostics = EquatableList.Of(diagnostics);
    }

    /// <summary>
    /// The document. With diagnostics it holds what could be read: a line that can't come where it is, is left out.
    /// </summary>
    public GherkinDocument Document { get; }

    /// <summary>Every diagnostic, in source order.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>For each PM0610 and PM0611, the line kinds Cucumber's grammar expected and the line found.</summary>
    internal IReadOnlyList<GherkinErrorDetail> Details { get; init; } = EquatableList<GherkinErrorDetail>.Empty;

    /// <summary>
    /// Where each feature, rule, background or scenario starts that a diagnostic falls in, so it can't be read as
    /// whole. A bad tag line belongs to the node it tags; an Examples block's errors belong to its scenario.
    /// </summary>
    internal IReadOnlyList<Position> Broken { get; init; } = EquatableList<Position>.Empty;
}

/// <summary>What one unexpected line or early end expected, in Cucumber's order, and what was found.</summary>
/// <param name="Expected">The line kinds that could have come there.</param>
/// <param name="Found">The trimmed line, or <see langword="null"/> at the end of the text.</param>
internal sealed record GherkinErrorDetail(IReadOnlyList<GherkinLineKind> Expected, string? Found);
