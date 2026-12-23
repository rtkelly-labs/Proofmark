using Proofmark.Tool.Profiling;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Commands;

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
                : $"{context.Show(project)}: {Output.Count(found.Count, "claim")} timed over {Output.Count(runs, "run")}{(result.Framework is { } framework ? $" on {framework}" : "")}{(result.Failure is { } partial ? $"; {partial}" : "")}");
            failed |= result.Rows.Count == 0 && result.Failure is not null;
        }

        return (claims, notes, failed);
    }
}
