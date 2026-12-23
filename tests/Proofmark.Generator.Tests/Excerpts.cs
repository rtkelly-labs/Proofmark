using Proofmark.Testing;
using Proofmark.Testing.Fakes;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>
/// How the generator's and the runtime's messages quote text they did not write, at and around the bound: each
/// assembly compiles its own <see cref="Excerpt"/>, so each is pinned.
/// </summary>
public sealed class Excerpts
{
    public static TheoryData<string, string> Cases => new()
    {
        { new string('a', 59), new string('a', 59) },
        { new string('a', 60), new string('a', 60) },
        { new string('a', 61), new string('a', 59) + "…" },
        { new string('a', 58) + "\uD83D\uDE00" + "bbb", new string('a', 58) + "…" },
    };

    /// <summary>A call's arguments as a fake echoes them, <c>("…")</c>: four characters around the text.</summary>
    public static TheoryData<string, string> CallCases => new()
    {
        { new string('a', 55), "(\"" + new string('a', 55) + "\")" },
        { new string('a', 56), "(\"" + new string('a', 56) + "\")" },
        { new string('a', 57), "(\"" + new string('a', 57) + "…" },
        { new string('a', 56) + "\uD83D\uDE00" + "bbb", "(\"" + new string('a', 56) + "…" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_long_text_is_cut(string text, string expected) => Assert.Equal(expected, Excerpt.Of(text));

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
