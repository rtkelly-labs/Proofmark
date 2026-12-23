using System.Diagnostics;
using System.Globalization;

namespace Proofmark.Testing;

/// <summary>
/// How long each claim's test takes, for a profiler: opt-in through the <c>PROOFMARK_TIMINGS</c> environment variable,
/// which names a file each run of a claim's test appends one tab-separated line to, its key, the call's microseconds
/// (its inputs included, as they are evaluated in it), the check's (the outcome, comparison and verdict, the rest of
/// the test) and the claim's source line. A test that throws writes its line too. Without the variable the generated
/// test's scope is null and nothing is timed.
/// <code>
/// PROOFMARK_TIMINGS=timings.tsv   ──▶ M:Lib.Calc.Add(System.Int32,System.Int32)#1.2	41	12	27
/// </code>
/// </summary>
public sealed class ClaimTiming : IDisposable
{
    /// <summary>The environment variable that names the file the timings are appended to.</summary>
    public const string Variable = "PROOFMARK_TIMINGS";

    // The test's own timing, which the calls in it add to; an async flow's own, so parallel tests never share one.
    private static readonly AsyncLocal<ClaimTiming?> Current = new();

    // One writer at a time, so two tests' lines never interleave.
    private static readonly Lock Appending = new();

    private readonly string _file;
    private readonly string _key;
    private readonly int _line;
    private readonly long _started = Stopwatch.GetTimestamp();
    private long _call;

    private ClaimTiming(string file, string key, int line)
    {
        _file = file;
        _key = key;
        _line = line;
    }

    /// <summary>Starts timing a claim's test, when <see cref="Variable"/> names a file; null, timing nothing, otherwise.</summary>
    /// <param name="key">The claim's key: its source, then its block's and its own ordinal, <c>M:Lib.Calc.Add(System.Int32)#1.2</c>.</param>
    /// <param name="line">The claim's line in its source.</param>
    /// <returns>The timing, which writes its line when disposed; null when timings are off.</returns>
    public static ClaimTiming? Start(string key, int line) => Start(key, line, Environment.GetEnvironmentVariable(Variable));

    /// <summary>Starts timing a claim's test into <paramref name="file"/>; null, timing nothing, when there is none.</summary>
    /// <param name="key">The claim's key.</param>
    /// <param name="line">The claim's line in its source.</param>
    /// <param name="file">The file the claim's line is appended to; null or empty for none.</param>
    /// <returns>The timing, which writes its line when disposed; null when there is no file.</returns>
    public static ClaimTiming? Start(string key, int line, string? file)
    {
        if (string.IsNullOrEmpty(file))
        {
            return null;
        }

        var timing = new ClaimTiming(file!, key, line);
        Current.Value = timing;
        return timing;
    }

    /// <summary>Appends the claim's line: its key, the call's and the check's microseconds, and its source line.</summary>
    public void Dispose()
    {
        var total = Stopwatch.GetTimestamp() - _started;
        Current.Value = null;
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{_key}\t{Microseconds(_call)}\t{Microseconds(total - _call)}\t{_line}\n");
        // Shared, so another test host (a second target framework) appending to the same file at once isn't refused.
        lock (Appending)
        {
            using var stream = new FileStream(_file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            using var writer = new StreamWriter(stream);
            writer.Write(line);
        }
    }

    /// <summary>When the member's call starts: a timestamp while a claim is timed, else zero.</summary>
    internal static long Calling() => Current.Value is null ? 0 : Stopwatch.GetTimestamp();

    /// <summary>Adds the time since <paramref name="calling"/> to the timed claim's call, however the call ended.</summary>
    internal static void Called(long calling)
    {
        if (Current.Value is { } timing)
        {
            timing._call += Stopwatch.GetTimestamp() - calling;
        }
    }

    private static long Microseconds(long ticks) => ticks * 1_000_000 / Stopwatch.Frequency;
}
