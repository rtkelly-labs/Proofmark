using System.Globalization;
using Proofmark.Tool.Profiling;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Commands;

/// <summary>
/// <c>proofmark profile &lt;paths&gt;</c>: runs each project's tests with Proofmark.Testing's claim timings on, and lists
/// the slowest claims: the tool's parse of each line, the member's call and the check, each the mean of the runs.
/// </summary>
internal static class ProfileCommand
{
    public const string Help = $"""
        proofmark profile <paths> [options]

        Paths: test projects, .claims files (their project's tests run; only their claims are listed), or directories
        (every project under them).
        Needs a build: each project's tests run with `dotnet test --project` (Microsoft.Testing.Platform), which builds the
        project itself, and every claim's test appends its times to a scratch file Proofmark.Testing names in
        PROOFMARK_TIMINGS. Its columns, in microseconds, each the mean of the runs: parse, the tool's parse of the line
        (a .claims claim's only); call, the member's call with its inputs; check, the outcome's comparison and verdict.
        Each run is a fresh test process, so a claim's first call includes the JIT's work. Binding times need the
        generator's (PM0539), not yet built.

        Options:
          --top <n>                  List the n slowest claims (default 20; 0 lists every claim).
        {Profiler.Options}
        Exit code: 0, 1 when a project timed no claim (its build or every test failed), 2 for a usage error.
        """;

    private static readonly OptionSpec Options = Profiler.Spec(("--top", "--top"));

    public static async Task<int> Run(IReadOnlyList<string> args, ToolContext context, CancellationToken cancellationToken)
    {
        var arguments = Arguments.Parse(args, Options, out var error);
        error ??= arguments.Paths.Count == 0 ? "name at least one path" : null;
        var runs = Profiler.Count(arguments, "--runs", 1, 1, ref error);
        var top = Profiler.Count(arguments, "--top", 20, 0, ref error);
        var inputs = error is null ? Profiler.Resolve(context, arguments.Paths, out error) : [];
        if (error is not null)
        {
            return Output.Usage(context, error, Help);
        }

        var (claims, notes, failed) = await Profiler.Collect(context, arguments, inputs, runs, cancellationToken).ConfigureAwait(false);
        var listed = claims.OrderByDescending(static claim => claim.Total).ThenBy(static claim => claim.Key, StringComparer.Ordinal).Take(top == 0 ? int.MaxValue : top).ToList();
        var table = MeasureCommand.Table(
            ["claim", "runs", "parse µs", "call µs", "check µs", "total µs"],
            [.. listed.Select(claim => new[] { claim.Place(context), Number(claim.Runs), Micro(claim.Parse), Micro(claim.Call), Micro(claim.Check), Micro(claim.Total) })],
            $"{(listed.Count < claims.Count ? $"the {listed.Count} slowest of " : "")}{MeasureCommand.Count(claims.Count, "claim")}; in all, call {Milli(claims.Sum(static claim => claim.Call))} ms, check {Milli(claims.Sum(static claim => claim.Check))} ms per run");
        await Output.Write(context, string.Join("\n", [table, .. notes]), cancellationToken).ConfigureAwait(false);
        return failed ? 1 : 0;
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Micro(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Milli(double microseconds) => (microseconds / 1000).ToString("0.0", CultureInfo.InvariantCulture);
}
