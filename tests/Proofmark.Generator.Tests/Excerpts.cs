using Proofmark.Generator.Gherkin;
using Proofmark.Generator.Wiring;
using Proofmark.Testing;
using Proofmark.Testing.Fakes;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>How the generator's and the runtime's messages quote text they did not write, at and around the bound.</summary>
public sealed class Excerpts
{
    public static TheoryData<string, string> WiringCases => new()
    {
        { new string('a', 59), new string('a', 59) },
        { new string('a', 60), new string('a', 60) },
        { new string('a', 61), new string('a', 59) + "…" },
        { new string('a', 58) + "\uD83D\uDE00" + "bbb", new string('a', 58) + "\uD83D…" },
    };

    public static TheoryData<string, string> CellCases => new()
    {
        { new string('a', 59), new string('a', 59) },
        { new string('a', 60), new string('a', 60) },
        { new string('a', 61), new string('a', 60) + "…" },
        { new string('a', 59) + "\uD83D\uDE00" + "bbb", new string('a', 59) + "\uD83D…" },
    };

    /// <summary>A call's arguments as a fake echoes them, <c>("…")</c>: four characters around the text.</summary>
    public static TheoryData<string, string> CallCases => new()
    {
        { new string('a', 55), "(\"" + new string('a', 55) + "\")" },
        { new string('a', 56), "(\"" + new string('a', 56) + "\")" },
        { new string('a', 57), "(\"" + new string('a', 57) + "…" },
        { new string('a', 56) + "\uD83D\uDE00" + "bbb", "(\"" + new string('a', 56) + "\uD83D…" },
    };

    [Theory]
    [MemberData(nameof(WiringCases))]
    public void A_wiring_message_cuts_a_long_text(string text, string expected) => Assert.Equal(expected, WiringText.Bounded(text));

    [Theory]
    [MemberData(nameof(CellCases))]
    public void An_examples_cell_is_cut(string text, string expected) => Assert.Equal(expected, GherkinExamples.Quote(text));

    [Theory]
    [MemberData(nameof(CallCases))]
    public void A_fake_cuts_each_call_it_echoes(string argument, string expected)
    {
        var audit = new FakeRecord("_audit");
        _ = audit.Record("Log", argument);

        var failure = Assert.Throws<ClaimFailedException>(() => audit.NotCalled("Log"));

        Assert.Equal($"PM0502 _audit.Log was called once, with {expected}; the claim says it was not called", failure.Message);
    }
}
