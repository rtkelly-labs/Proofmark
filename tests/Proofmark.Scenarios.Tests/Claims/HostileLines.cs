using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Scenarios.Tests.Claims;

/// <summary>
/// A doc comment is text a pull request or a referenced library controls, read on every build (docs/security.md,
/// surface 2): reading a claim line costs time linear in its length, however it is shaped.
/// </summary>
public sealed class HostileLines
{
    [Fact(Timeout = 30_000)]
    public async Task A_line_of_many_inputs_is_read_once()
    {
        // Security finding GEN-5: each input searched the line's tokens from the start, so 200,000 inputs took 37 s.
        var line = string.Join(", ", Enumerable.Repeat("1", 200_000)) + " -- Add() --> 1";

        await Task.Yield();
        var read = ClaimParser.ParseBlock(line, new Position(1, 1), TestContext.Current.CancellationToken);

        Assert.Empty(read.Diagnostics);
        Assert.Equal(200_000, read.Claims.Single().When.Inputs.Count);
        Assert.Equal(new Span(599_997, 599_998), read.Claims.Single().When.Inputs[^1].Value.Span);
    }

    [Theory(Timeout = 30_000)]
    [InlineData('\'')]
    [InlineData('"')]
    public async Task A_line_of_unclosed_quotes_is_split_a_bounded_number_of_times(char quote)
    {
        // Every escaped quote opens a string that never closes, and only shows once the one before it is blanked.
        var line = string.Concat(Enumerable.Repeat($"\\{quote}", 30_000)) + " ── f() ──▶ 1";

        await Task.Yield();
        var read = ClaimParser.ParseBlock(line, new Position(1, 1), TestContext.Current.CancellationToken);

        Assert.Equal("f()", read.Claims.Single().When.Operation.Text);
    }
}
