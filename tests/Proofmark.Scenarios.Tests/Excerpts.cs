using Xunit;

namespace Proofmark.Scenarios.Tests;

/// <summary>How a spec message quotes text it did not write, at and around its bound.</summary>
public sealed class Excerpts
{
    public static TheoryData<string, string> Cases => new()
    {
        { new string('a', 59), new string('a', 59) },
        { new string('a', 60), new string('a', 60) },
        { new string('a', 61), new string('a', 60) + "…" },
        { new string('a', 59) + "\uD83D\uDE00" + "bbb", new string('a', 59) + "\uD83D…" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_long_text_is_cut(string text, string expected) => Assert.Equal(expected, Strings.Quote(text));
}
