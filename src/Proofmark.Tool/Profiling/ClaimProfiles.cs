using Proofmark.Claims;
using Proofmark.Expressions;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Commands;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Profiling;

/// <summary>One claim's times, each the mean of its runs, in microseconds.</summary>
/// <param name="Project">The test project that ran it.</param>
/// <param name="Key">Its key: its source, then its block's ordinal and its own (<c>claims/calc.claims#1.2</c>).</param>
/// <param name="File">Its <c>.claims</c> file, or null for a doc comment's claim, whose source is a documentation ID.</param>
/// <param name="Header">The header above it in its file, when the file still has the line.</param>
/// <param name="Line">Its line in its source.</param>
/// <param name="Runs">How many times its test ran.</param>
/// <param name="Parse">Parsing its line, as the tool's own parser takes it; 0 when the tool can't read the line.</param>
/// <param name="Call">The member's call, its inputs included.</param>
/// <param name="Check">The outcome's comparison and verdict: the rest of the test.</param>
internal sealed record ClaimProfile(string Project, string Key, string? File, string? Header, int Line, int Runs, double Parse, double Call, double Check)
{
    /// <summary>Parse, call and check together.</summary>
    public double Total => Parse + Call + Check;

    /// <summary>A doc comment's claim's source: its documentation ID.</summary>
    public string DocumentationId => Key[..Key.LastIndexOf('#')];

    /// <summary>Where it is, as output shows it: <c>file:line</c>, or the key and line of a doc comment's claim.</summary>
    public string Place(ToolContext context) => File is { } file ? $"{context.Show(file)}:{Line}" : $"{Key} (line {Line})";
}

/// <summary>Claim tests' rows, gathered per claim.</summary>
internal static class ClaimProfiles
{
    // A claim line is parsed this many times, so one parse's time is above the clock's resolution.
    private const int Parses = 50;

    /// <summary>Each claim's profile from <paramref name="rows"/> of <paramref name="project"/>'s tests; a claim of a
    /// <c>.claims</c> file is found in it (a key's source is the file, relative to the project) and its line parsed.</summary>
    public static List<ClaimProfile> Of(string project, IReadOnlyList<TimingRow> rows, TimeProvider clock)
    {
        var directory = Path.GetDirectoryName(project)!;
        var files = new Dictionary<string, ClaimsText?>(StringComparer.Ordinal);
        ClaimsText? Read(string file)
        {
            if (!files.TryGetValue(file, out var text))
            {
                text = files[file] = System.IO.File.Exists(file) ? ClaimsText.Read(System.IO.File.ReadAllText(file).TrimStart('\uFEFF')) : null;
            }

            return text;
        }

        return
        [
            .. rows.GroupBy(static row => row.Key, StringComparer.Ordinal).Select(group =>
            {
                var (key, line) = (group.Key, group.First().Line);
                var source = key[..Math.Max(key.LastIndexOf('#'), 0)];
                var file = source.EndsWith(".claims", StringComparison.OrdinalIgnoreCase) ? Path.GetFullPath(source, directory) : null;
                var text = file is null ? null : Read(file);
                var claim = text?.Lines.FirstOrDefault(found => found.Number == line && found.Kind == ClaimsLineKind.Body);
                return new ClaimProfile(
                    project,
                    key,
                    file,
                    // A file edited since its tests ran may hold the line above every header.
                    text?.Blocks.LastOrDefault(block => block.Header.Number < line)?.Header.Text,
                    line,
                    group.Count(),
                    claim is null ? 0 : Parse(claim.Text, clock),
                    group.Average(static row => row.Call),
                    group.Average(static row => row.Check));
            }),
        ];
    }

    /// <summary>The microseconds one parse of <paramref name="text"/> takes, by the mean of several after a first.</summary>
    internal static double Parse(string text, TimeProvider clock)
    {
        _ = ClaimParser.ParseLine(text, new Position(1, 1));
        var started = clock.GetTimestamp();
        for (var parse = 0; parse < Parses; parse++)
        {
            _ = ClaimParser.ParseLine(text, new Position(1, 1));
        }

        return clock.GetElapsedTime(started).TotalMicroseconds / Parses;
    }
}

/// <summary>What profile and flamegraph share: their options, and timing each project the paths name.</summary>
internal static class Profiler
{
    public const string Options = """
          --runs <n>                 Run each project's tests n times (default 1); a claim's times are the runs' mean.
          -c, --configuration <c>    The build configuration.
          -f, --framework <tfm>      The target framework to run (default: the project's first).
          -p:Name=Value              An MSBuild property for the build.
        """;

    /// <summary>The value options both commands take, with <paramref name="more"/> of the command's own: each spelling
    /// and the option it spells.</summary>
    public static OptionSpec Spec(params (string Spelling, string Option)[] more) => new(
        [],
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["--runs"] = "--runs",
            ["-c"] = "--configuration",
            ["--configuration"] = "--configuration",
            ["-f"] = "--framework",
            ["--framework"] = "--framework",
        }.Concat(more.Select(static option => KeyValuePair.Create(option.Spelling, option.Option))).ToDictionary(StringComparer.Ordinal),
        Properties: true);

    /// <summary>The number <paramref name="option"/> gives, <paramref name="fallback"/> when it is absent, or an error.</summary>
    public static int Count(Arguments arguments, string option, int fallback, int least, ref string? error)
    {
        if (arguments.Value(option) is not { } text)
        {
            return fallback;
        }

        if (int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count) && count >= least)
        {
            return count;
        }

        error ??= $"{option} takes a whole number of at least {least}, not '{text}'";
        return fallback;
    }

    private static readonly string[] Named = [".csproj", ".claims"];
    private static readonly string[] Walked = [".csproj"];

    /// <summary>The inputs <paramref name="paths"/> name: projects, and <c>.claims</c> files (their project's tests run, and
    /// only their claims are kept); a directory gives every project under it.</summary>
    public static IReadOnlyList<Input> Resolve(ToolContext context, IReadOnlyList<string> paths, out string? error) =>
        Inputs.Resolve(context, paths, Named, Walked, out error);

    /// <summary>Times each project of <paramref name="inputs"/>: its claims' profiles, a line for each project saying what
    /// ran or why it failed, and whether any project timed nothing.</summary>
    public static async Task<(List<ClaimProfile> Claims, List<string> Notes, bool Failed)> Collect(ToolContext context, Arguments arguments, IReadOnlyList<Input> inputs, int runs, CancellationToken cancellationToken)
    {
        var (claims, notes, failed) = (new List<ClaimProfile>(), new List<string>(), false);
        foreach (var group in inputs.GroupBy(static input => input.Project, StringComparer.Ordinal))
        {
            if (group.Key is not { } project)
            {
                notes = [.. notes, .. group.Select(input => $"{context.Show(input.Path)}: under no project, so no test runs it")];
                failed = true;
                continue;
            }

            var result = await context.Timings.Time(
                new TimingRequest(project, arguments.Value("--configuration"), arguments.Value("--framework"), arguments.Properties, runs),
                cancellationToken).ConfigureAwait(false);
            var files = group.Any(static input => input.IsProject) ? null : group.Select(static input => input.Path).ToHashSet(StringComparer.Ordinal);
            var found = ClaimProfiles.Of(project, result.Rows, context.Clock).Where(claim => files is null || (claim.File is { } file && files.Contains(file))).ToList();
            claims = [.. claims, .. found];
            notes.Add(result.Rows.Count == 0 && result.Failure is { } failure
                ? $"{context.Show(project)}: {failure}"
                : $"{context.Show(project)}: {MeasureCommand.Count(found.Count, "claim")} timed over {MeasureCommand.Count(runs, "run")}{(result.Framework is { } framework ? $" on {framework}" : "")}{(result.Failure is { } partial ? $"; {partial}" : "")}");
            failed |= result.Rows.Count == 0 && result.Failure is not null;
        }

        return (claims, notes, failed);
    }
}
