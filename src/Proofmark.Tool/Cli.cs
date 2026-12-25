
using Proofmark.Tool.Commands;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool;

/// <summary>The <c>proofmark</c> command line: picks the command, and gives usage errors exit code 2.</summary>
internal static class Cli
{
    public const string Help = """
        proofmark <command> [options]

        Commands:
          check <paths>     Bind each project's claims and print every PMxxxx as the IDE shows it (needs a build).
          format <paths>    Lay out .claims files canonically; --check only names those that aren't.
          measure <paths>   Measure each claim line's complexity and type noise, per line or per file.
          optimise <paths>  Drop what a claim or header need not write, where it then binds the same.
          explain <what>    A code's catalogue entry (PMxxxx), or what a claims line is and binds (file:line).
          run <paths> -- <backend>
                            Run claims against code in another language, through its backend.
          conform -- <backend>
                            Check a backend against the conformance kit.
          profile <paths>   Time each claim's test: parse, call and check, slowest first (runs the tests).
          flamegraph <paths> -o <out.svg|out.json>
                            The same times as a flame graph, or a speedscope profile.
          help <command>    A command's options.

        Run `proofmark help <command>` for its options.
        """;

    /// <summary>Runs the command <paramref name="args"/> names and gives its exit code.</summary>
    public static async Task<int> Run(IReadOnlyList<string> args, ToolContext context, CancellationToken cancellationToken = default)
    {
        if (args.Count == 0)
        {
            return Output.Usage(context, "name a command", Help);
        }

        var rest = args.Skip(1).ToList();
        switch (args[0])
        {
            case "check":
                return rest.Contains("--help") ? Show(context, CheckCommand.Help) : await CheckCommand.Run(rest, context, cancellationToken).ConfigureAwait(false);
            case "format":
                return rest.Contains("--help") ? Show(context, FormatCommand.Help) : await FormatCommand.Run(rest, context, cancellationToken).ConfigureAwait(false);
            case "measure":
                return rest.Contains("--help") ? Show(context, MeasureCommand.Help) : await MeasureCommand.Run(rest, context, cancellationToken).ConfigureAwait(false);
            case "optimise":
                return rest.Contains("--help") ? Show(context, OptimiseCommand.Help) : await OptimiseCommand.Run(rest, context, cancellationToken).ConfigureAwait(false);
            case "explain":
                return rest.Contains("--help") ? Show(context, ExplainCommand.Help) : await ExplainCommand.Run(rest, context, cancellationToken).ConfigureAwait(false);
            case "run":
                return Asks(rest) ? Show(context, RunCommand.Help) : await RunCommand.Run(rest, context, cancellationToken).ConfigureAwait(false);
            case "conform":
                return Asks(rest) ? Show(context, ConformCommand.Help) : await ConformCommand.Run(rest, context, cancellationToken).ConfigureAwait(false);
            case "profile":
                return rest.Contains("--help") ? Show(context, ProfileCommand.Help) : await ProfileCommand.Run(rest, context, cancellationToken).ConfigureAwait(false);
            case "flamegraph":
                return rest.Contains("--help") ? Show(context, FlamegraphCommand.Help) : await FlamegraphCommand.Run(rest, context, cancellationToken).ConfigureAwait(false);
            case "help" or "--help" or "-h":
                return Show(context, rest.FirstOrDefault() switch
                {
                    "check" => CheckCommand.Help,
                    "format" => FormatCommand.Help,
                    "measure" => MeasureCommand.Help,
                    "optimise" => OptimiseCommand.Help,
                    "explain" => ExplainCommand.Help,
                    "run" => RunCommand.Help,
                    "conform" => ConformCommand.Help,
                    "profile" => ProfileCommand.Help,
                    "flamegraph" => FlamegraphCommand.Help,
                    _ => Help,
                });
            default:
                return Output.Usage(context, $"'{args[0]}' is no command", Help);
        }
    }

    /// <summary>Whether the command's own arguments, not its backend's after <c>--</c>, ask for its help.</summary>
    private static bool Asks(List<string> args) => RunCommand.Split(args).Own.Contains("--help");

    private static int Show(ToolContext context, string help)
    {
        context.Out.WriteLine(help);
        return 0;
    }
}
