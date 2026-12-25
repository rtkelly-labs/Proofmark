using System.Globalization;
using System.Text.Json;
using Proofmark.Backends.Protocol;
using Proofmark.Backends.Running;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Running;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Commands;

/// <summary>
/// <c>proofmark run &lt;paths&gt; -- &lt;backend&gt;</c>: every claim run against code in another language, through the
/// backend process the command after <c>--</c> starts (docs/18-backends.md).
/// </summary>
internal static class RunCommand
{
    public const string Help = """
        proofmark run <paths> [options] -- <backend command>

        Runs claims against code in any language with a backend: Python, JavaScript, TypeScript, Java, Go, Rust, C, C++,
        PHP or Ruby. The command after `--` starts the backend, which finds and calls the members the claims name; it runs
        without a shell, in this directory.

          proofmark run claims -- python -m proofmark shop
          proofmark run claims -- node node_modules/proofmark/main.mjs shop.mjs

        Paths: .claims files; Markdown pages and the language's source files, whose blocks of claims are run
        (docs/18-backends.md); or directories (every such file under them).

        Options:
          --timeout <seconds>    The most time one call may take (default 10); a call past it fails its claim.
          --minimum <count>      The fewest claims that must run (default 1), so a block no longer read as one is noticed.
          --format text|json     Output format (default text): json gives every claim's result, for a test runner.

        Exit code: 0 when every claim holds, 1 when one doesn't or too few ran, 2 for a usage error.
        """;

    private static readonly OptionSpec Options = new(
        [],
        new Dictionary<string, string>(StringComparer.Ordinal) { ["--timeout"] = "--timeout", ["--minimum"] = "--minimum", ["--format"] = "--format" },
        Properties: false);

    /// <summary>What every language has; a backend's own source files are in its <c>hello</c>.</summary>
    private static readonly string[] Kinds = [".claims", ".md"];

    public static async Task<int> Run(IReadOnlyList<string> args, ToolContext context, CancellationToken cancellationToken)
    {
        var (own, command) = Split(args);
        var arguments = Arguments.Parse(own, Options, out var error);
        var format = arguments.Value("--format") ?? "text";
        error ??= format is "text" or "json" ? null : $"--format is text or json, not '{format}'";
        var limit = Limit(arguments, ref error);
        var least = arguments.Value("--minimum") ?? "1";
        _ = int.TryParse(least, NumberStyles.None, CultureInfo.InvariantCulture, out var minimum);
        error ??= minimum > 0 ? null : $"--minimum is a number of claims from 1, not '{least}'";
        error ??= arguments.Paths.Count == 0 ? "name at least one path" : null;
        error ??= command.Count == 0 ? "name the backend's command after --, such as -- python -m proofmark shop" : null;
        error ??= arguments.Paths.FirstOrDefault(path => !File.Exists(context.Full(path)) && !Directory.Exists(context.Full(path))) is { } missing ? $"{missing} is no file or directory" : null;
        if (error is not null)
        {
            return Output.Usage(context, error, Help);
        }

        using var runner = new ClaimRunner(() => context.Backend(command, limit));
        var results = new List<ClaimResult>();
        var files = 0;
        var style = CommentStyle.None;
        try
        {
            // Claims files run whatever the language; which other files hold claims is for the backend to say.
            style = arguments.Paths.All(static path => Path.GetExtension(path) == ".claims") ? style : runner.Comments();
        }
        catch (ClaimRefusedException refused)
        {
            results.Add(new ClaimResult(context.Full(arguments.Paths[0]), 1, 1, "", "", ClaimOutcome.Refused, refused.Code, refused.Message));
        }

        string[] kinds = [.. Kinds, .. style.Files];
        var inputs = results.Count > 0 ? [] : Inputs.Resolve(context, arguments.Paths, kinds, kinds, out error);
        if (error is not null)
        {
            return Output.Usage(context, error, Help);
        }

        foreach (var input in inputs)
        {
            var text = await File.ReadAllTextAsync(input.Path, cancellationToken).ConfigureAwait(false);
            if (input.Extension == ".claims")
            {
                files++;
                results = [.. results, .. ClaimsRun.Results(runner, input.Path, text, cancellationToken)];
                continue;
            }

            var blocks = (input.Extension == ".md" ? ClaimsBlocks.Page(input.Path, text) : ClaimsBlocks.Source(input.Path, text, style)).ToList();
            files += blocks.Count > 0 ? 1 : 0;
            results = [.. results, .. blocks.SelectMany(block => ClaimsRun.Results(runner, block, style, cancellationToken))];
        }

        var failed = results.Count(static result => result.Outcome != ClaimOutcome.Passed);
        var report = format == "json" ? Json(results, context) : Text(results, files, minimum, context);
        await Output.Write(context, report, cancellationToken).ConfigureAwait(false);
        return failed > 0 || results.Count < minimum ? 1 : 0;
    }

    /// <summary>The command's own arguments, and the backend's command after the first <c>--</c>.</summary>
    public static (IReadOnlyList<string> Own, IReadOnlyList<string> Command) Split(IReadOnlyList<string> args)
    {
        var at = args.ToList().IndexOf("--");
        return at < 0 ? (args, []) : ([.. args.Take(at)], [.. args.Skip(at + 1)]);
    }

    /// <summary>The time a call may take; <paramref name="error"/> says why <c>--timeout</c> gives none.</summary>
    public static TimeSpan Limit(Arguments arguments, ref string? error)
    {
        var written = arguments.Value("--timeout") ?? "10";
        if (double.TryParse(written, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds) && seconds is > 0 and <= 86_400)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        error ??= $"--timeout is a number of seconds, not '{written}'";
        return TimeSpan.Zero;
    }

    private static string Text(List<ClaimResult> results, int files, int minimum, ToolContext context)
    {
        var passed = results.Count(static result => result.Outcome == ClaimOutcome.Passed);
        var failed = results.Count(static result => result.Outcome == ClaimOutcome.Failed);
        var refused = results.Count - passed - failed;
        var lines = results.Where(static result => result.Outcome != ClaimOutcome.Passed)
            .Select(result => $"{context.Show(result.Path)}:{result.Line}:{result.Column}: {ToolDiagnostic.Error} {result.Code}: {result.Message}");
        return string.Join("\n", [.. lines, $"{Output.Count(results.Count, "claim")} in {Output.Count(files, "file")}: {passed} passed, {failed} failed, {refused} refused{(results.Count < minimum && minimum > 1 ? $"; --minimum is {minimum}" : "")}"]);
    }

    private static string Json(List<ClaimResult> results, ToolContext context) => JsonSerializer.Serialize(
        new RunReport(
            [.. results.Select(result => new RunClaim(
                context.Show(result.Path), result.Line, result.Column, result.Member, result.Claim,
                result.Outcome switch { ClaimOutcome.Passed => "passed", ClaimOutcome.Failed => "failed", _ => "refused" },
                result.Code, result.Message))],
            results.Count(static result => result.Outcome == ClaimOutcome.Passed),
            results.Count(static result => result.Outcome == ClaimOutcome.Failed),
            results.Count(static result => result.Outcome == ClaimOutcome.Refused)),
        ToolJson.Readable.RunReport);
}
