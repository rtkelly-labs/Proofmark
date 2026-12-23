using Proofmark.Expressions;
using Proofmark.Scenarios.Common;

namespace Proofmark.Scenarios.Gherkin;

// Every list in this tree compares by value: two documents parsed from the same text are equal.

/// <summary>A parsed <c>.feature</c> text: at most one feature, plus every comment in the file.</summary>
/// <remarks><c>"Feature: Pay\n  Scenario: ok\n    Given x" ──▶ a document whose feature has one scenario</c>.</remarks>
public sealed record GherkinDocument
{
    internal GherkinDocument(Feature? feature, IReadOnlyList<Comment> comments)
    {
        Feature = feature;
        Comments = EquatableList.Of(comments);
    }

    /// <summary>The feature, or <see langword="null"/> when the text holds only comments and blank lines.</summary>
    public Feature? Feature { get; }

    /// <summary>Every <c>#</c> comment line, in source order.</summary>
    public IReadOnlyList<Comment> Comments { get; }
}

/// <summary>A <c># …</c> comment line, kept whole with its indentation.</summary>
public sealed record Comment
{
    internal Comment(Position location, string text)
    {
        Location = location;
        Text = text;
    }

    /// <summary>Where the line starts (column 1).</summary>
    public Position Location { get; }

    /// <summary>The whole line, including leading whitespace.</summary>
    public string Text { get; }
}

/// <summary>A tag such as <c>@slow</c>.</summary>
/// <param name="Location">Where the <c>@</c> is.</param>
/// <param name="Name">The tag with its <c>@</c>: <c>"@slow"</c>.</param>
public sealed record Tag(Position Location, string Name);

/// <summary>
/// A child of a feature or rule: a <see cref="Background"/>, a <see cref="Scenario"/> or a <see cref="Rule"/>.
/// </summary>
/// <remarks>An interface, not a base record, so the public API is the same on netstandard2.0 and .NET.</remarks>
public interface IFeatureChild
{
    /// <summary>Where the child's keyword is.</summary>
    Position Location { get; }
}

/// <summary>The <c>Feature:</c> block.</summary>
public sealed record Feature
{
    internal Feature(Position location, IReadOnlyList<Tag> tags, string language, string keyword, string name, string description, IReadOnlyList<IFeatureChild> children)
    {
        Location = location;
        Tags = EquatableList.Of(tags);
        Language = language;
        Keyword = keyword;
        Name = name;
        Description = description;
        Children = EquatableList.Of(children);
    }

    /// <summary>Where the keyword is.</summary>
    public Position Location { get; }

    /// <summary>The tags above the keyword.</summary>
    public IReadOnlyList<Tag> Tags { get; }

    /// <summary>The Gherkin dialect: always <c>"en"</c>.</summary>
    public string Language { get; }

    /// <summary>The keyword as written: <c>Feature</c>, <c>Business Need</c> or <c>Ability</c>.</summary>
    public string Keyword { get; }

    /// <summary>The title after the colon, trimmed.</summary>
    public string Name { get; }

    /// <summary>The free text under the title; lines joined with <c>\n</c>, trailing blank lines dropped.</summary>
    public string Description { get; }

    /// <summary>The background, scenarios and rules, in source order.</summary>
    public IReadOnlyList<IFeatureChild> Children { get; }
}

/// <summary>The <c>Rule:</c> block: a group of scenarios with an optional background of its own.</summary>
public sealed record Rule : IFeatureChild
{
    internal Rule(Position location, IReadOnlyList<Tag> tags, string keyword, string name, string description, IReadOnlyList<IFeatureChild> children)
    {
        Location = location;
        Tags = EquatableList.Of(tags);
        Keyword = keyword;
        Name = name;
        Description = description;
        Children = EquatableList.Of(children);
    }

    /// <summary>Where the keyword is.</summary>
    public Position Location { get; }

    /// <summary>The tags above the keyword.</summary>
    public IReadOnlyList<Tag> Tags { get; }

    /// <summary>The keyword as written: <c>Rule</c>.</summary>
    public string Keyword { get; }

    /// <summary>The title after the colon, trimmed.</summary>
    public string Name { get; }

    /// <summary>The free text under the title.</summary>
    public string Description { get; }

    /// <summary>The background and scenarios, in source order; never a nested rule.</summary>
    public IReadOnlyList<IFeatureChild> Children { get; }
}

/// <summary>The <c>Background:</c> block: steps that run before each scenario of its feature or rule.</summary>
public sealed record Background : IFeatureChild
{
    internal Background(Position location, string keyword, string name, string description, IReadOnlyList<Step> steps)
    {
        Location = location;
        Keyword = keyword;
        Name = name;
        Description = description;
        Steps = EquatableList.Of(steps);
    }

    /// <summary>Where the keyword is.</summary>
    public Position Location { get; }

    /// <summary>The keyword as written: <c>Background</c>.</summary>
    public string Keyword { get; }

    /// <summary>The title after the colon, trimmed.</summary>
    public string Name { get; }

    /// <summary>The free text under the title.</summary>
    public string Description { get; }

    /// <summary>The steps, in source order.</summary>
    public IReadOnlyList<Step> Steps { get; }
}

/// <summary>
/// A <c>Scenario:</c> or <c>Scenario Outline:</c> block. An outline is a scenario with <see cref="Examples"/>, as in
/// Cucumber's own tree; <see cref="Keyword"/> says which was written.
/// </summary>
public sealed record Scenario : IFeatureChild
{
    internal Scenario(Position location, IReadOnlyList<Tag> tags, string keyword, string name, string description, IReadOnlyList<Step> steps, IReadOnlyList<Examples> examples)
    {
        Location = location;
        Tags = EquatableList.Of(tags);
        Keyword = keyword;
        Name = name;
        Description = description;
        Steps = EquatableList.Of(steps);
        Examples = EquatableList.Of(examples);
    }

    /// <summary>Where the keyword is.</summary>
    public Position Location { get; }

    /// <summary>The tags above the keyword.</summary>
    public IReadOnlyList<Tag> Tags { get; }

    /// <summary>
    /// The keyword as written: <c>Scenario</c>, <c>Example</c>, <c>Scenario Outline</c> or <c>Scenario Template</c>.
    /// </summary>
    public string Keyword { get; }

    /// <summary>The title after the colon, trimmed.</summary>
    public string Name { get; }

    /// <summary>The free text under the title.</summary>
    public string Description { get; }

    /// <summary>The steps, in source order.</summary>
    public IReadOnlyList<Step> Steps { get; }

    /// <summary>The examples blocks, in source order; empty for a plain scenario.</summary>
    public IReadOnlyList<Examples> Examples { get; }
}

/// <summary>An <c>Examples:</c> block of a scenario outline, with its own tags.</summary>
public sealed record Examples
{
    internal Examples(Position location, IReadOnlyList<Tag> tags, string keyword, string name, string description, TableRow? tableHeader, IReadOnlyList<TableRow> tableBody)
    {
        Location = location;
        Tags = EquatableList.Of(tags);
        Keyword = keyword;
        Name = name;
        Description = description;
        TableHeader = tableHeader;
        TableBody = EquatableList.Of(tableBody);
    }

    /// <summary>Where the keyword is.</summary>
    public Position Location { get; }

    /// <summary>The tags above the keyword.</summary>
    public IReadOnlyList<Tag> Tags { get; }

    /// <summary>The keyword as written: <c>Examples</c> or <c>Scenarios</c>.</summary>
    public string Keyword { get; }

    /// <summary>The title after the colon, trimmed.</summary>
    public string Name { get; }

    /// <summary>The free text under the title.</summary>
    public string Description { get; }

    /// <summary>The first table row, or <see langword="null"/> when the block has no table.</summary>
    public TableRow? TableHeader { get; }

    /// <summary>The rows after the header.</summary>
    public IReadOnlyList<TableRow> TableBody { get; }
}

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
public sealed record Step
{
    internal Step(Position location, string keyword, StepKeywordType keywordType, string text, Position textLocation, DataTable? dataTable, DocString? docString)
    {
        Location = location;
        Keyword = keyword;
        KeywordType = keywordType;
        Text = text;
        TextLocation = textLocation;
        DataTable = dataTable;
        DocString = docString;
    }

    /// <summary>Where the keyword is.</summary>
    public Position Location { get; }

    /// <summary>The keyword with its trailing space: <c>"Given "</c>, <c>"* "</c>.</summary>
    public string Keyword { get; }

    /// <summary>What the keyword says about the step.</summary>
    public StepKeywordType KeywordType { get; }

    /// <summary>The text after the keyword, trimmed: Proofmark reads it as an expression.</summary>
    public string Text { get; }

    /// <summary>Where <see cref="Text"/> starts, past the gap after the keyword.</summary>
    public Position TextLocation { get; }

    /// <summary>The table under the step, if any.</summary>
    public DataTable? DataTable { get; }

    /// <summary>The doc string under the step, if any.</summary>
    public DocString? DocString { get; }
}

/// <summary>A table under a step.</summary>
public sealed record DataTable
{
    internal DataTable(Position location, IReadOnlyList<TableRow> rows)
    {
        Location = location;
        Rows = EquatableList.Of(rows);
    }

    /// <summary>Where the first row starts.</summary>
    public Position Location { get; }

    /// <summary>The rows, every one with the same number of cells.</summary>
    public IReadOnlyList<TableRow> Rows { get; }
}

/// <summary>A <c>| … |</c> table row.</summary>
public sealed record TableRow
{
    internal TableRow(Position location, IReadOnlyList<TableCell> cells)
    {
        Location = location;
        Cells = EquatableList.Of(cells);
    }

    /// <summary>Where the first <c>|</c> is.</summary>
    public Position Location { get; }

    /// <summary>The cells between the pipes.</summary>
    public IReadOnlyList<TableCell> Cells { get; }
}

/// <summary>
/// A table cell, trimmed and unescaped: <c>\|</c> ──▶ <c>|</c>, <c>\n</c> ──▶ newline, <c>\\</c> ──▶ <c>\</c>.
/// </summary>
public sealed record TableCell
{
    internal TableCell(Position location, string value)
    {
        Location = location;
        Value = value;
    }

    /// <summary>Where the cell's first non-blank character is.</summary>
    public Position Location { get; }

    /// <summary>The cell's text.</summary>
    public string Value { get; }
}

/// <summary>A <c>"""</c> or <c>```</c> doc string under a step.</summary>
public sealed record DocString
{
    internal DocString(Position location, string? mediaType, string content, string delimiter)
    {
        Location = location;
        MediaType = mediaType;
        Content = content;
        Delimiter = delimiter;
    }

    /// <summary>Where the opening delimiter is.</summary>
    public Position Location { get; }

    /// <summary>
    /// The text after the opening delimiter (<c>"""json</c> ──▶ <c>json</c>), or <see langword="null"/>.
    /// </summary>
    public string? MediaType { get; }

    /// <summary>
    /// The lines between the delimiters, joined with <c>\n</c>, less the opening delimiter's indentation.
    /// </summary>
    public string Content { get; }

    /// <summary>The delimiter: <c>"""</c> or <c>```</c>.</summary>
    public string Delimiter { get; }
}
