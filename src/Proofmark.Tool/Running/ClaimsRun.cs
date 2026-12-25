using Proofmark.Backends.Running;
using Proofmark.Tool.Claims;

namespace Proofmark.Tool.Running;

/// <summary>Runs a <c>.claims</c> text or a fence of one: each line the syntax check refuses is a result of its own, and the
/// rest run.</summary>
internal static class ClaimsRun
{
    /// <summary>Every result of a fence, at the lines and columns of the file it is in.</summary>
    public static IReadOnlyList<ClaimResult> Results(ClaimRunner runner, string path, ClaimsFence fence, CancellationToken cancellationToken) =>
        fence.Unclosed is { } unclosed
            ? [new ClaimResult(path, unclosed.Line, unclosed.Column, "", $"```{fence.Info}", ClaimOutcome.Refused, unclosed.Code, unclosed.Message)]
            : Results(runner, path, fence.Text, cancellationToken, fence.FirstLine, fence.Margin.Length);

    /// <summary>Every result of a text, in line order; no line of it goes without one. It starts at the file's line
    /// <paramref name="firstLine"/>, each line after <paramref name="margin"/> characters.</summary>
    public static IReadOnlyList<ClaimResult> Results(ClaimRunner runner, string path, string text, CancellationToken cancellationToken, int firstLine = 1, int margin = 0)
    {
        var file = ClaimsText.Read(text);
        var refused = SyntaxCheck.Check(path, text, bound: true, firstLine, margin);
        var lines = refused.Select(diagnostic => diagnostic.Line - firstLine + 1).ToHashSet();
        var written = file.Lines.ToDictionary(static line => line.Number);
        var members = file.Blocks
            .SelectMany(static block => block.Lines.Prepend(block.Header).Select(line => (line.Number, block.Header.Text)))
            .ToDictionary(static line => line.Number, static line => line.Text);
        var source = new ClaimsSource(
            path,
            [.. file.Preamble.Where(static line => line.Kind == ClaimsLineKind.Using).Select(static line => line.Text["using ".Length..].Trim())],
            [.. file.Blocks.Where(block => !lines.Contains(block.Header.Number)).Select(block => new ClaimsSourceBlock(
                block.Header.Text,
                [.. block.Body.Select(line => new ClaimsSourceLine(line.Number + firstLine - 1, line.Column + margin, line.Text, lines.Contains(line.Number)))]))]);
        var syntax = refused.Select(diagnostic => new ClaimResult(
            path, diagnostic.Line, diagnostic.Column, members.GetValueOrDefault(diagnostic.Line - firstLine + 1, ""), written[diagnostic.Line - firstLine + 1].Text,
            ClaimOutcome.Refused, diagnostic.Code, diagnostic.Message));
        return [.. syntax.Concat(runner.Run(source, cancellationToken)).OrderBy(static result => result.Line).ThenBy(static result => result.Column)];
    }
}
