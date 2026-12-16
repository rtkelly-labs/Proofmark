using Proofmark.Generator.Gherkin;
using Xunit;

namespace Proofmark.Generator.Tests.Gherkin;

/// <summary>
/// Each Examples row of a Scenario Outline is a theory row named by its place and cells; a cell that doesn't fit its
/// column's use is a <c>PM0703</c> diagnostic on the cell, with the nearest value it might have meant.
/// </summary>
public sealed class ExamplesTyping
{
    [Fact]
    public void A_row_is_named_by_its_number_and_cells() =>
        Assert.Equal(
            "Checkout › Pay [row 2: answer = Err(Declined), result = Unpaid]",
            GherkinExamples.RowDisplayName("Checkout › Pay", 2, ["answer", "result"], ["Err(Declined)", "Unpaid"]));

    [Fact]
    public void A_row_with_no_cells_is_named_by_its_number() =>
        Assert.Equal("Checkout › Pay [row 1]", GherkinExamples.RowDisplayName("Checkout › Pay", 1, [], []));

    [Fact]
    public void A_long_cell_is_cut_at_sixty_characters_in_a_row_name() =>
        Assert.Equal(
            "Pay [row 1: note = " + new string('a', 60) + "…]",
            GherkinExamples.RowDisplayName("Pay", 1, ["note"], [new string('a', 61)]));

    [Fact]
    public void A_misspelt_cell_says_what_the_column_takes_and_what_was_meant() =>
        Assert.Equal(
            "PM0703 Examples row 2, 'answer': Err(Declned) is not a value of IPayments.Charge's result; did you mean Declined?",
            GherkinExamples.CellMismatch(2, "answer", "Err(Declned)", "a value of IPayments.Charge's result", "Declined"));

    [Fact]
    public void A_cell_with_nothing_close_says_only_what_the_column_takes() =>
        Assert.Equal(
            "PM0703 Examples row 1, 'total': \"ten\" is not a number",
            GherkinExamples.CellMismatch(1, "total", "\"ten\"", "a number", null));

    [Theory]
    [InlineData("Declned", "Approved|Declined", "Declined")]
    [InlineData("declined", "Approved|Declined", "Declined")]
    [InlineData("Delcined", "Approved|Declined", "Declined")]
    [InlineData("Ok", "On|Ox", "On")]
    [InlineData("Refunded", "Approved|Declined", null)]
    [InlineData("Declined", "Approved|Declined", null)]
    [InlineData("X", "Y", "Y")]
    [InlineData("X", "YZ", null)]
    public void The_nearest_value_is_suggested_only_when_it_is_a_slip(string written, string candidates, string? suggestion) =>
        Assert.Equal(suggestion, GherkinExamples.Closest(written, candidates.Split('|')));

    [Theory]
    [InlineData("", "", 0)]
    [InlineData("abc", "", 3)]
    [InlineData("", "abc", 3)]
    [InlineData("kitten", "sitting", 3)]
    [InlineData("ab", "ba", 1)]
    [InlineData("abcd", "acbd", 1)]
    public void Distance_counts_inserts_deletes_replaces_and_swaps(string a, string b, int distance) =>
        Assert.Equal(distance, GherkinExamples.Distance(a, b));
}
