using Proofmark.Backends.Running;
using Proofmark.Tool.Claims;

namespace Proofmark.Tool.Running;

/// <summary>Runs a <c>.claims</c> text: each line the syntax check refuses is a result of its own, and the rest run.</summary>
internal static class ClaimsRun
{
    /// <summary>Every result of a text, in line order; no line of it goes without one.</summary>
    public static IReadOnlyList<ClaimResult> Results(ClaimRunner runner, string path, string text, CancellationToken cancellationToken)
    {
        var file = ClaimsText.Read(text);
        var refused = SyntaxCheck.Check(path, text, 1, bound: true);
        var lines = refused.Select(static diagnostic => diagnostic.Line).ToHashSet();
        var written = file.Lines.ToDictionary(static line => line.Number);
        var members = file.Blocks
            .SelectMany(static block => block.Lines.Prepend(block.Header).Select(line => (line.Number, block.Header.Text)))
            .ToDictionary(static line => line.Number, static line => line.Text);
        var source = new ClaimsSource(
            path,
            [.. file.Preamble.Where(static line => line.Kind == ClaimsLineKind.Using).Select(static line => line.Text["using ".Length..].Trim())],
            [.. file.Blocks.Where(block => !lines.Contains(block.Header.Number)).Select(block => new ClaimsSourceBlock(
                block.Header.Text,
                [.. block.Body.Select(line => new ClaimsSourceLine(line.Number, line.Column, line.Text, lines.Contains(line.Number)))]))]);
        var syntax = refused.Select(diagnostic => new ClaimResult(
            path, diagnostic.Line, diagnostic.Column, members.GetValueOrDefault(diagnostic.Line, ""), written[diagnostic.Line].Text,
            ClaimOutcome.Refused, diagnostic.Code, diagnostic.Message));
        return [.. syntax.Concat(runner.Run(source, cancellationToken)).OrderBy(static result => result.Line).ThenBy(static result => result.Column)];
    }
}
