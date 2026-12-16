using Proofmark.Expressions;

namespace Proofmark.Scenarios.Gherkin;

// Every list in this tree compares by value: two documents parsed from the same text are equal.

/// <summary>A parsed <c>.feature</c> text: at most one feature, plus every comment in the file.</summary>
/// <remarks><c>"Feature: Pay\n  Scenario: ok\n    Given x" ──▶ a document whose feature has one scenario</c>.</remarks>
/// <param name="Feature">The feature, or <see langword="null"/> when the text holds only comments and blank lines.</param>
/// <param name="Comments">Every <c>#</c> comment line, in source order.</param>
public sealed record GherkinDocument(Feature? Feature, IReadOnlyList<Comment> Comments);

/// <summary>A <c># …</c> comment line, kept whole with its indentation.</summary>
/// <param name="Location">Where the line starts (column 1).</param>
/// <param name="Text">The whole line, including leading whitespace.</param>
public sealed record Comment(Position Location, string Text);

/// <summary>A tag such as <c>@slow</c>.</summary>
/// <param name="Location">Where the <c>@</c> is.</param>
/// <param name="Name">The tag with its <c>@</c>: <c>"@slow"</c>.</param>
public sealed record Tag(Position Location, string Name);

/// <summary>A child of a feature or rule: a <see cref="Background"/>, a <see cref="Scenario"/> or a <see cref="Rule"/>.</summary>
/// <remarks>An interface, not a base record, so the public API is the same on netstandard2.0 and .NET.</remarks>
public interface IFeatureChild
{
    /// <summary>Where the child's keyword is.</summary>
    Position Location { get; }
}

/// <summary>The <c>Feature:</c> block.</summary>
/// <param name="Location">Where the keyword is.</param>
/// <param name="Tags">The tags above the keyword.</param>
/// <param name="Language">The Gherkin dialect: always <c>"en"</c>.</param>
/// <param name="Keyword">The keyword as written: <c>Feature</c>, <c>Business Need</c> or <c>Ability</c>.</param>
/// <param name="Name">The title after the colon, trimmed.</param>
/// <param name="Description">The free text under the title; lines joined with <c>\n</c>, trailing blank lines dropped.</param>
/// <param name="Children">The background, scenarios and rules, in source order.</param>
public sealed record Feature(
    Position Location,
    IReadOnlyList<Tag> Tags,
    string Language,
    string Keyword,
    string Name,
    string Description,
    IReadOnlyList<IFeatureChild> Children);

/// <summary>The <c>Rule:</c> block: a group of scenarios with an optional background of its own.</summary>
/// <param name="Location">Where the keyword is.</param>
/// <param name="Tags">The tags above the keyword.</param>
/// <param name="Keyword">The keyword as written: <c>Rule</c>.</param>
/// <param name="Name">The title after the colon, trimmed.</param>
/// <param name="Description">The free text under the title.</param>
/// <param name="Children">The background and scenarios, in source order; never a nested rule.</param>
public sealed record Rule(
    Position Location,
    IReadOnlyList<Tag> Tags,
    string Keyword,
    string Name,
    string Description,
    IReadOnlyList<IFeatureChild> Children) : IFeatureChild;

/// <summary>The <c>Background:</c> block: steps that run before each scenario of its feature or rule.</summary>
/// <param name="Location">Where the keyword is.</param>
/// <param name="Keyword">The keyword as written: <c>Background</c>.</param>
/// <param name="Name">The title after the colon, trimmed.</param>
/// <param name="Description">The free text under the title.</param>
/// <param name="Steps">The steps, in source order.</param>
public sealed record Background(
    Position Location,
    string Keyword,
    string Name,
    string Description,
    IReadOnlyList<Step> Steps) : IFeatureChild;

/// <summary>
/// A <c>Scenario:</c> or <c>Scenario Outline:</c> block. An outline is a scenario with <see cref="Examples"/>, as in
/// Cucumber's own tree; <see cref="Keyword"/> says which was written.
/// </summary>
/// <param name="Location">Where the keyword is.</param>
/// <param name="Tags">The tags above the keyword.</param>
/// <param name="Keyword">The keyword as written: <c>Scenario</c>, <c>Example</c>, <c>Scenario Outline</c> or <c>Scenario Template</c>.</param>
/// <param name="Name">The title after the colon, trimmed.</param>
/// <param name="Description">The free text under the title.</param>
/// <param name="Steps">The steps, in source order.</param>
/// <param name="Examples">The examples blocks, in source order; empty for a plain scenario.</param>
public sealed record Scenario(
    Position Location,
    IReadOnlyList<Tag> Tags,
    string Keyword,
    string Name,
    string Description,
    IReadOnlyList<Step> Steps,
    IReadOnlyList<Examples> Examples) : IFeatureChild;

/// <summary>An <c>Examples:</c> block of a scenario outline, with its own tags.</summary>
/// <param name="Location">Where the keyword is.</param>
/// <param name="Tags">The tags above the keyword.</param>
/// <param name="Keyword">The keyword as written: <c>Examples</c> or <c>Scenarios</c>.</param>
/// <param name="Name">The title after the colon, trimmed.</param>
/// <param name="Description">The free text under the title.</param>
/// <param name="TableHeader">The first table row, or <see langword="null"/> when the block has no table.</param>
/// <param name="TableBody">The rows after the header.</param>
public sealed record Examples(
    Position Location,
    IReadOnlyList<Tag> Tags,
    string Keyword,
    string Name,
    string Description,
    TableRow? TableHeader,
    IReadOnlyList<TableRow> TableBody);

/// <summary>What a step keyword says about the step, as Cucumber classifies it.</summary>
public enum StepKeywordType
{
    /// <summary><c>*</c>, which can stand for any of the others.</summary>
    Unknown,

    /// <summary><c>Given</c>.</summary>
    Context,

    /// <summary><c>When</c>.</summary>
    Action,

    /// <summary><c>Then</c>.</summary>
    Outcome,

    /// <summary><c>And</c> or <c>But</c>: the same kind as the step before it.</summary>
    Conjunction,
}

/// <summary>A step line, with its optional data table and doc string.</summary>
/// <param name="Location">Where the keyword is.</param>
/// <param name="Keyword">The keyword with its trailing space: <c>"Given "</c>, <c>"* "</c>.</param>
/// <param name="KeywordType">What the keyword says about the step.</param>
/// <param name="Text">The text after the keyword, trimmed: Proofmark reads it as an expression.</param>
/// <param name="TextLocation">Where <see cref="Text"/> starts, past the gap after the keyword.</param>
/// <param name="DataTable">The table under the step, if any.</param>
/// <param name="DocString">The doc string under the step, if any.</param>
public sealed record Step(
    Position Location,
    string Keyword,
    StepKeywordType KeywordType,
    string Text,
    Position TextLocation,
    DataTable? DataTable,
    DocString? DocString);

/// <summary>A table under a step.</summary>
/// <param name="Location">Where the first row starts.</param>
/// <param name="Rows">The rows, every one with the same number of cells.</param>
public sealed record DataTable(Position Location, IReadOnlyList<TableRow> Rows);

/// <summary>A <c>| … |</c> table row.</summary>
/// <param name="Location">Where the first <c>|</c> is.</param>
/// <param name="Cells">The cells between the pipes.</param>
public sealed record TableRow(Position Location, IReadOnlyList<TableCell> Cells);

/// <summary>A table cell, trimmed and unescaped: <c>\|</c> ──▶ <c>|</c>, <c>\n</c> ──▶ newline, <c>\\</c> ──▶ <c>\</c>.</summary>
/// <param name="Location">Where the cell's first non-blank character is.</param>
/// <param name="Value">The cell's text.</param>
public sealed record TableCell(Position Location, string Value);

/// <summary>A <c>"""</c> or <c>```</c> doc string under a step.</summary>
/// <param name="Location">Where the opening delimiter is.</param>
/// <param name="MediaType">The text after the opening delimiter (<c>"""json</c> ──▶ <c>json</c>), or <see langword="null"/>.</param>
/// <param name="Content">The lines between the delimiters, joined with <c>\n</c>, less the opening delimiter's indentation.</param>
/// <param name="Delimiter">The delimiter: <c>"""</c> or <c>```</c>.</param>
public sealed record DocString(Position Location, string? MediaType, string Content, string Delimiter);
