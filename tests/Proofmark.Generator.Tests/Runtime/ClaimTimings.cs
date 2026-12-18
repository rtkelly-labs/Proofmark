using System.Text.RegularExpressions;
using Proofmark.Testing;
using Xunit;

namespace Proofmark.Generator.Tests.Runtime;

/// <summary>
/// A claim's test, timed into a file, appends one line per run: its key, the call's and the check's microseconds and
/// its source line, whether the call gave a value, threw as claimed, or failed; with no file it times nothing.
/// </summary>
public sealed class ClaimTimings
{
    private const string Claim = "2, 3 ── Add() ──▶ 5";

    [Fact]
    public async Task Each_run_of_a_timed_claim_appends_its_line()
    {
        var file = Path.Combine(Path.GetTempPath(), $"proofmark-timings-{Guid.NewGuid():N}.tsv");
        try
        {
            var timing = ClaimTiming.Start("M:Lib.Calc.Add(System.Int32,System.Int32)#1.2", 12, file)!;
            await ClaimCheck.Of(() => 5).Gives(Claim, () => 5);
            timing.Dispose();

            using (ClaimTiming.Start("lib.claims#3.1", 7, file))
            {
                await ClaimCheck.Throws(Claim, typeof(InvalidOperationException), Refuses);
            }

            using (ClaimTiming.Start("lib.claims#3.2", 8, file))
            {
                _ = await Assert.ThrowsAsync<ClaimFailedException>(() => ClaimCheck.GivesEqual(Claim, () => Task.FromResult(4), () => 5));
            }

            var lines = await File.ReadAllLinesAsync(file, TestContext.Current.CancellationToken);
            Assert.Equal(
                ["M:Lib.Calc.Add(System.Int32,System.Int32)#1.2 12", "lib.claims#3.1 7", "lib.claims#3.2 8"],
                lines.Select(line => Regex.Match(line, @"^(?<key>[^\t]+)\t\d+\t\d+\t(?<line>\d+)$")).Select(match => $"{match.Groups["key"].Value} {match.Groups["line"].Value}"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static void Refuses() => throw new InvalidOperationException("no");

    [Fact]
    public void Without_a_file_nothing_is_timed()
    {
        Assert.Null(ClaimTiming.Start("k#1.1", 1, null));
        Assert.Null(ClaimTiming.Start("k#1.1", 1, ""));
        Assert.Null(ClaimTiming.Start("k#1.1", 1));
        Assert.Equal("PROOFMARK_TIMINGS", ClaimTiming.Variable);
    }
}
