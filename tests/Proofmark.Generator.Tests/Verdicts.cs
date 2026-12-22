using Proofmark.Testing;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>
/// Outcomes, message half: each way a claim can fail has one message, asserted whole, starting with its stable code;
/// values are written in claim notation, bounded.
/// </summary>
public sealed class Verdicts
{
    private const string Claim = "Some(2) -- Map(x => x + 1) --> Some(4)";

    private static string Message(Action fail) => Assert.Throws<ClaimFailedException>(fail).Message;

    [Fact]
    public void A_value_that_does_not_hold_says_what_it_gave() =>
        Assert.Equal("PM0501 Some(2) -- Map(x => x + 1) --> Some(4) does not hold: it gave [3]", Message(() => Verdict.Gave(Claim, new List<int> { 3 })));

    [Fact]
    public void A_call_that_threw_says_what_it_threw()
    {
        var thrown = new InvalidOperationException("sold out");

        var failure = Assert.Throws<ClaimFailedException>(() => Verdict.Threw("[] -- First() --> 1", thrown));

        Assert.Equal("PM0501 [] -- First() --> 1 does not hold: it threw InvalidOperationException: sold out", failure.Message);
        Assert.Same(thrown, failure.InnerException);
        Assert.Equal("PM0501", failure.Code);
        Assert.Equal("thrown", Assert.Throws<ArgumentNullException>(() => Verdict.Threw(Claim, null!)).ParamName);
    }

    [Fact]
    public void A_throws_claim_that_returned_says_it_threw_nothing() =>
        Assert.Equal("PM0501 null -- Some() --> throws ArgumentNullException does not hold: it threw nothing",
            Message(() => Verdict.DidNotThrow("null -- Some() --> throws ArgumentNullException")));

    [Fact]
    public void A_runs_claim_says_how_the_stand_in_was_called()
    {
        const string Runs = "Ok 1 -- Switch(f, g) --> f(1) runs";
        var log = new CallLog();
        Assert.Equal($"PM0501 {Runs} does not hold: f was not called", Message(() => Verdict.DidNotRun(Runs, log, "f")));

        _ = log.Record("f", [2]);
        Assert.Equal($"PM0501 {Runs} does not hold: f was called once, with (2)", Message(() => Verdict.DidNotRun(Runs, log, "f")));
        Assert.Equal("log", Assert.Throws<ArgumentNullException>(() => Verdict.DidNotRun(Runs, null!, "f")).ParamName);
    }

    [Fact]
    public void A_not_called_note_passes_when_the_stand_in_was_not_called()
    {
        var log = new CallLog();
        _ = log.Record("g", [1]);

        Verdict.NotCalled(log, "f");
        Assert.Equal("log", Assert.Throws<ArgumentNullException>(() => Verdict.NotCalled(null!, "f")).ParamName);
    }

    [Theory]
    [InlineData(1, "PM0502 f was called once, with (1); the claim says it was not called")]
    [InlineData(2, "PM0502 f was called twice, with (1) and (2); the claim says it was not called")]
    [InlineData(3, "PM0502 f was called 3 times, with (1), (2) and (3); the claim says it was not called")]
    [InlineData(12, "PM0502 f was called 12 times, with (1), (2), (3), (4), (5), (6), (7), (8), (9), (10) and 2 more; the claim says it was not called")]
    public void A_not_called_note_fails_with_every_call(int calls, string message)
    {
        var log = new CallLog();
        for (var i = 1; i <= calls; i++)
        {
            _ = log.Record("f", [i]);
        }

        Assert.Equal(message, Message(() => Verdict.NotCalled(log, "f")));
    }

    public static TheoryData<object?, string> Values => new()
    {
        { null, "null" },
        { "sold out", "\"sold out\"" },
        { "say \"hi\"\\\n", "\"say \\\"hi\\\"\\\\\\n\"" },
        { new string('a', 60), "\"" + new string('a', 60) + "\"" },
        { new string('a', 61), "\"" + new string('a', 60) + "\"… (61 characters)" },
        { 'c', "'c'" },
        { true, "true" },
        { false, "false" },
        { 2.5, "2.5" },
        { -3, "-3" },
        { new List<int> { 1, 2, 3 }, "[1, 2, 3]" },
        { Enumerable.Range(1, 10).ToArray(), "[1, 2, 3, 4, 5, 6, 7, 8, 9, 10]" },
        { Enumerable.Range(1, 12).ToArray(), "[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, and 2 more]" },
        { (1, "a"), "(1, \"a\")" },
        { new Dictionary<string, int> { ["a"] = 1 }, "{\"a\": 1}" },
        { new Money(5), "Money(5)" },
        { new Silent(), "" },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void Values_are_written_in_claim_notation(object? value, string written) =>
        Assert.Equal(written, Notation.Describe(value));

    [Fact]
    public void A_sequence_that_never_ends_is_read_only_as_far_as_it_is_shown()
    {
        var read = 0;
        IEnumerable<int> Endless()
        {
            while (read < 1000)
            {
                yield return ++read;
            }

            throw new InvalidOperationException("read too far");
        }

        Assert.Equal("[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, and more]", Notation.Describe(Endless()));
        Assert.Equal(11, read);
    }

    private sealed class Money(int amount)
    {
        public override string ToString() => $"Money({amount})";
    }

    private sealed class Silent
    {
        public override string? ToString() => null;
    }
}
