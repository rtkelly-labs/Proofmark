using System.Reflection;
using Proofmark.Backends.Running;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Running;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Commands;

/// <summary>
/// <c>proofmark conform -- &lt;backend&gt;</c>: the kit every backend passes (backends/conformance), run against one. Half of
/// it must fail, with the code each claim names, so a backend that passes everything does not conform.
/// </summary>
internal static class ConformCommand
{
    public const string Help = """
        proofmark conform [options] -- <backend command>

        Checks a backend against the conformance kit: each claim that must hold, and each that must not, with its code. The
        command after `--` starts the backend over its language's kit library (docs/18-backends.md).

        Options:
          --timeout <seconds>    The most time one call may take (default 2); the kit has a call that never returns.

        Exit code: 0 when the backend conforms, 1 when it doesn't, 2 for a usage error.
        """;

    private static readonly OptionSpec Options = new(
        [],
        new Dictionary<string, string>(StringComparer.Ordinal) { ["--timeout"] = "--timeout" },
        Properties: false);

    public static async Task<int> Run(IReadOnlyList<string> args, ToolContext context, CancellationToken cancellationToken)
    {
        var (own, command) = RunCommand.Split(args);
        var arguments = Arguments.Parse(own.Contains("--timeout") ? own : [.. own, "--timeout", "2"], Options, out var error);
        var limit = RunCommand.Limit(arguments, ref error);
        error ??= arguments.Paths.Count > 0 ? $"'{arguments.Paths[0]}' is no option; the kit is built in" : null;
        error ??= command.Count == 0 ? "name the backend's command after --" : null;
        if (error is not null)
        {
            return Output.Usage(context, error, Help);
        }

        using var runner = new ClaimRunner(() => context.Backend(command, limit));
        var holds = ClaimsRun.Results(runner, "holds.claims", Kit("holds"), cancellationToken);
        if (holds[0].Code == "PM1001")
        {
            await Output.Write(context, $"does not conform: {holds[0].Message}", cancellationToken).ConfigureAwait(false);
            return 1;
        }

        var refuses = ClaimsRun.Results(runner, "refuses.claims", Kit("refuses"), cancellationToken);
        var differs = holds.Where(static result => result.Outcome != ClaimOutcome.Passed)
            .Select(static result => $"{result.Path}:{result.Line}: must hold: {result.Claim}\n    {result.Code} {result.Message}")
            .Concat(Differences(refuses, Kit("refuses")))
            .ToList();
        var total = holds.Count + refuses.Count;
        var summary = differs.Count == 0
            ? $"conforms: {holds.Count} claims hold and {refuses.Count} are refused, as the kit says"
            : $"does not conform: {differs.Count} of {total} claims differ from the kit";
        await Output.Write(context, string.Join("\n", [.. differs, summary]), cancellationToken).ConfigureAwait(false);
        return differs.Count == 0 ? 0 : 1;
    }

    /// <summary>The text of one of the kit's claims files.</summary>
    public static string Kit(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"conformance.{name}.claims")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Each claim whose result is not the one the comment above it names, as <c># PM0501 it gave 5</c>, or one of several after <c>or</c>.</summary>
    private static IEnumerable<string> Differences(IReadOnlyList<ClaimResult> results, string text)
    {
        var said = new Dictionary<int, string>();
        string? expected = null;
        foreach (var line in ClaimsText.Read(text).Lines)
        {
            if (line.Kind == ClaimsLineKind.Comment && line.Indented)
            {
                expected = line.Text[1..].Trim();
            }
            else if (expected is not null)
            {
                said[line.Number] = expected;
                expected = line.Text.StartsWith('(') ? expected : null;
            }
        }

        foreach (var result in results)
        {
            var allowed = said[result.Line].Split(" or PM", StringSplitOptions.None).Select(static (one, i) => i == 0 ? one : $"PM{one}");
            if (!allowed.Any(one => result.Code == one[..6] && result.Message!.Contains(one[6..].Trim(), StringComparison.Ordinal)))
            {
                yield return $"{result.Path}:{result.Line}: must be {said[result.Line]}: {result.Claim}\n    {(result.Code is null ? "it passed" : $"{result.Code} {result.Message}")}";
            }
        }
    }
}
