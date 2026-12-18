using Proofmark.Tool.Profiling;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Commands;

/// <summary>
/// <c>proofmark flamegraph &lt;paths&gt; -o out.svg|out.json</c>: profile's times as a flame graph, each claim a stack of
/// its project, source, header and line over its parse, call and check: an SVG, or a speedscope profile.
/// </summary>
internal static class FlamegraphCommand
{
    public const string Help = $"""
        proofmark flamegraph <paths> -o <out.svg|out.json> [options]

        Paths: as for profile. Needs a build: the tests run as profile runs them.
        Each claim is a stack, its project, its source (a .claims file or a documentation ID), its header and its line,
        over its parse, call and check, each the mean of the runs in microseconds; a frame's width is the time under it.
        A .svg file opens in a browser, each frame's title its time and share; a .json file is a speedscope profile
        (open it at https://www.speedscope.app).

        Options:
          -o, --output <file>        The file to write: .svg or .json.
        {Profiler.Options}
        Exit code: 0, 1 when a project timed no claim or none was timed, 2 for a usage error.
        """;

    private static readonly OptionSpec Options = Profiler.Spec(("-o", "--output"), ("--output", "--output"));

    public static async Task<int> Run(IReadOnlyList<string> args, ToolContext context, CancellationToken cancellationToken)
    {
        var arguments = Arguments.Parse(args, Options, out var error);
        error ??= arguments.Paths.Count == 0 ? "name at least one path" : null;
        var output = arguments.Value("--output");
        error ??= output is null ? "name the file to write with -o out.svg or -o out.json"
            : Path.GetExtension(output).ToLowerInvariant() is not (".svg" or ".json") ? $"{output} is no .svg or .json file"
            : null;
        var runs = Profiler.Count(arguments, "--runs", 1, 1, ref error);
        var inputs = error is null ? Profiler.Resolve(context, arguments.Paths, out error) : [];
        if (error is not null)
        {
            return Output.Usage(context, error, Help);
        }

        var (claims, notes, failed) = await Profiler.Collect(context, arguments, inputs, runs, cancellationToken).ConfigureAwait(false);
        if (claims.Count == 0)
        {
            await Output.Write(context, string.Join("\n", ["no claim was timed, so nothing is written", .. notes]), cancellationToken).ConfigureAwait(false);
            return 1;
        }

        var file = context.Full(output!);
        var title = $"proofmark flamegraph: {MeasureCommand.Count(claims.Count, "claim")}, µs per run";
        await File.WriteAllTextAsync(
            file,
            file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? Flame.Of(claims, context).Svg(title) : Flame.Speedscope(claims, context, title),
            cancellationToken).ConfigureAwait(false);
        await Output.Write(context, string.Join("\n", [$"wrote {context.Show(file)}: {MeasureCommand.Count(claims.Count, "claim")}", .. notes]), cancellationToken).ConfigureAwait(false);
        return failed ? 1 : 0;
    }
}
