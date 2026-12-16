using Proofmark.Expressions;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.Gherkin;

/// <summary>
/// Gherkin written in a doc comment, as a <c>&lt;code lang="gherkin"&gt;</c> block. The block reads as a feature
/// named after the documented member, unless it names its own <c>Feature:</c>; every position the Gherkin parser
/// reports maps back to the doc line and column it came from.
/// <code>
/// /// &lt;code lang="gherkin"&gt;            on Place()  ──▶ Feature: Place
/// /// Scenario: Declined card                     ──▶   Scenario: Declined card
/// ///   When _orders.Place(cart, card) ──▶ …       ──▶     When _orders.Place(cart, card) ──▶ …
/// </code>
/// </summary>
/// <param name="member">The documented member.</param>
/// <param name="block">The doc comment's Gherkin block.</param>
/// <param name="text">The block as Gherkin text, with a <c>Feature:</c> line first when it had none.</param>
/// <param name="header">How many lines were added before the block's own: 1 or 0.</param>
internal sealed class DocGherkin(DocMember member, DocBlock block, string text, int header)
{
    /// <summary>The keyword that opens a feature.</summary>
    internal const string FeatureKeyword = "Feature:";

    /// <summary>The block as Gherkin text, with a <c>Feature:</c> line first when it had none.</summary>
    internal string Text { get; } = text;

    /// <summary>
    /// Reads a Gherkin block of a documented member.
    /// <para><c>[Scenario: Pay, When pay() ──▶ Ok()] on Pay ──▶ "Feature: Pay\nScenario: Pay\nWhen pay() ──▶ Ok()"</c></para>
    /// <para><c>[Feature: Cards, Scenario: Pay] on Pay ──▶ "Feature: Cards\nScenario: Pay"</c></para>
    /// </summary>
    /// <param name="member">The documented member, whose name names a feature the block doesn't.</param>
    /// <param name="block">The doc comment's Gherkin block.</param>
    internal static DocGherkin Read(DocMember member, DocBlock block)
    {
        var lines = block.Lines.Select(l => l.Text).ToList();
        var ownFeature = lines.Exists(l => l.StartsWith(FeatureKeyword, StringComparison.Ordinal));
        if (!ownFeature)
        {
            lines.Insert(0, FeatureKeyword + " " + member.Name);
        }

        return new DocGherkin(member, block, string.Join("\n", lines), ownFeature ? 0 : 1);
    }

    /// <summary>
    /// Where a position in <see cref="Text"/> was written. The added <c>Feature:</c> line maps to the block's first
    /// line, since it stands for the whole block, or to the member when the block is empty. A position past the block
    /// (where an unfinished block ends) maps to its last line, so a half-typed comment still gets a diagnostic.
    /// <para><c>2:1 in "Feature: Pay\nScenario: Pay" ──▶ the spot of "Scenario: Pay" in the doc comment</c></para>
    /// </summary>
    /// <param name="position">A 1-based position in <see cref="Text"/>.</param>
    internal SourceSpot Spot(Position position)
    {
        var index = position.Line - 1 - header;
        if (index < 0)
        {
            return block.Lines.Count > 0 ? block.Lines[0].Spot : member.Spot;
        }

        var line = block.Lines[Math.Min(index, block.Lines.Count - 1)];
        return line.Spot with { Column = line.SourceColumn(position.Column - 1) };
    }
}
