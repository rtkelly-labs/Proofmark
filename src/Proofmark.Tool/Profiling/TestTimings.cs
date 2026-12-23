using System.Globalization;
using System.Text.Json;
using Proofmark.Tool.Optimising;
using Proofmark.Tool.Processes;

namespace Proofmark.Tool.Profiling;

/// <summary>What to time: a test project, how to build it, and how many times to run its tests.</summary>
internal sealed record TimingRequest(string Project, string? Configuration, string? Framework, IReadOnlyList<string> Properties, int Runs);

/// <summary>One run of one claim's test, as Proofmark.Testing's <c>ClaimTiming</c> writes it: the claim's key, the
/// microseconds of its call (its inputs included) and of its check, and its line in its source.</summary>
internal sealed record TimingRow(string Key, long Call, long Check, int Line);

/// <summary>The runs' timings, the framework they ran on, and why they failed, when they did.</summary>
/// <param name="Rows">Every claim test's row, of every run.</param>
/// <param name="Framework">The target framework the tests ran on.</param>
/// <param name="Failure">Null when every run passed; else what went wrong, the rows kept when a run still timed some.</param>
internal sealed record TimingResult(IReadOnlyList<TimingRow> Rows, string? Framework, string? Failure);

/// <summary>Times a project's claim tests.</summary>
internal interface ITimingSource
{
    /// <summary>Runs <paramref name="request"/>'s tests <see cref="TimingRequest.Runs"/> times and gives their rows.</summary>
    Task<TimingResult> Time(TimingRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Runs <c>dotnet test</c> on the project itself, one framework, with <c>PROOFMARK_TIMINGS</c> naming a fresh scratch file
/// for each run, which every claim's test appends its row to. The project builds as <c>dotnet test</c> builds it.
/// </summary>
internal sealed class TestTimings(IProcessRunner runner, string dotnet) : ITimingSource
{
    /// <summary>The variable <c>Proofmark.Testing.ClaimTiming</c> reads; the tool references no Testing, so it is named
    /// here too, and a real run pins the two together.</summary>
    internal const string Variable = "PROOFMARK_TIMINGS";

    public async Task<TimingResult> Time(TimingRequest request, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(request.Project)!;
        List<string> settings = [
            .. request.Configuration is { } configuration ? ["-c", configuration] : Array.Empty<string>(),
            .. request.Properties.Select(static property => $"-p:{property}"),
        ];
        var framework = request.Framework;
        if (framework is null)
        {
            // The rows name no framework, and two test hosts would append to one file at once, so one framework runs.
            var evaluated = await runner.Run(dotnet, ["msbuild", request.Project, "-nologo", "-getProperty:TargetFramework", "-getProperty:TargetFrameworks", .. settings], directory, cancellationToken).ConfigureAwait(false);
            var start = evaluated.Output.IndexOf('{', StringComparison.Ordinal);
            if (evaluated.ExitCode != 0 || start < 0)
            {
                return new TimingResult([], null, $"evaluating the project failed (exit code {evaluated.ExitCode}): {BuildBindingFacts.Tail(evaluated.Output)}");
            }

            framework = BuildBindingFacts.FirstFramework(JsonElement.Parse(evaluated.Output[start..]).GetProperty("Properties"));
        }

        var scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "proofmark-profile")).FullName;
        List<TimingRow> rows = [];
        string? failure = null;
        for (var run = 0; run < request.Runs && failure is null; run++)
        {
            var file = Path.Combine(scratch, $"{Guid.NewGuid():N}.tsv");
            var result = await runner.Run(
                dotnet,
                ["test", "--project", request.Project, .. framework is null ? Array.Empty<string>() : ["-f", framework], .. settings],
                directory,
                new Dictionary<string, string>(StringComparer.Ordinal) { [Variable] = file },
                cancellationToken).ConfigureAwait(false);
            var timed = File.Exists(file) ? Read(await File.ReadAllLinesAsync(file, cancellationToken).ConfigureAwait(false)) : [];
            File.Delete(file);
            rows = [.. rows, .. timed];
            failure = result.ExitCode == 0 ? null
                : timed.Count > 0 ? $"some tests failed (dotnet test exit code {result.ExitCode}); their times are kept"
                : $"dotnet test failed (exit code {result.ExitCode}) and timed no claim: {BuildBindingFacts.Tail(result.Output)}";
        }

        return new TimingResult(rows, framework, failure);
    }

    /// <summary>The rows of a timings file: <c>key, call µs, check µs, line</c>, tab-separated; any other line skipped.</summary>
    internal static List<TimingRow> Read(IEnumerable<string> lines) =>
    [
        .. lines.Select(static line => line.Split('\t'))
            .Where(static fields => fields.Length == 4
                && long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out _)
                && long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out _)
                && int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            .Select(static fields => new TimingRow(
                fields[0],
                long.Parse(fields[1], CultureInfo.InvariantCulture),
                long.Parse(fields[2], CultureInfo.InvariantCulture),
                int.Parse(fields[3], CultureInfo.InvariantCulture))),
    ];
}
