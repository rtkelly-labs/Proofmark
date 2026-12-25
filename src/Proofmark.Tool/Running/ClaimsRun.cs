using Proofmark.Backends.Protocol;
using Proofmark.Backends.Running;
using Proofmark.Hosting;
using Proofmark.Tool.Claims;

namespace Proofmark.Tool.Running;

/// <summary>Runs a <c>.claims</c> text or a block of one: each line the syntax check refuses is a result of its own, and the
/// rest run.</summary>
internal static class ClaimsRun
{
    /// <summary>Every result of a block, at the lines and columns of the file it is in.</summary>
    public static IReadOnlyList<ClaimResult> Results(ClaimRunner runner, ClaimsBlockText block, CommentStyle style, CancellationToken cancellationToken)
    {
        if (block.Unclosed is { } unclosed)
        {
            return [new ClaimResult(block.Path, unclosed.Line, unclosed.Column, "", block.Opening.Text, ClaimOutcome.Refused, unclosed.Code, unclosed.Message)];
        }

        var members = DocumentedMember.Of(block, style, runner.Has);
        if (members.Count > 1)
        {
            return [new ClaimResult(block.Path, block.Lines[0].Line, block.Lines[0].Column, "", block.Lines[0].Text, ClaimOutcome.Refused, "PM1004", $"these claims may be about {string.Join(" or ", members.Order(StringComparer.Ordinal))}, so none is run; write the one they are about above them")];
        }

        var read = block.Read(members.Count == 1 ? members[0] : null);
        return Results(runner, block.Path, read.Text, cancellationToken, read.Map);
    }

    /// <summary>Every result of a text, in line order; no line of it goes without one. <paramref name="map"/>
    /// places a block's in the file it is in.</summary>
    public static IReadOnlyList<ClaimResult> Results(ClaimRunner runner, string path, string text, CancellationToken cancellationToken, SourceMap? map = null)
    {
        var file = ClaimsText.Read(text);
        var refused = SyntaxCheck.Check(path, text, bound: true, map);

        // The lines by where they start in the file. A claim over two lines of a comment is one line here, and its
        // diagnostic may be on the second.
        var starts = file.Lines.Select(line => (Line: line, Place: Place(line))).ToList();
        ClaimsLine At(int line) => starts.Last(start => start.Place.Line <= line && start.Line.Kind != ClaimsLineKind.Blank).Line;
        var lines = refused.Select(diagnostic => At(diagnostic.Line).Number).ToHashSet();
        var members = file.Blocks
            .SelectMany(static block => block.Lines.Prepend(block.Header).Select(line => (line.Number, block.Header.Text)))
            .ToDictionary(static line => line.Number, static line => line.Text);
        var source = new ClaimsSource(
            path,
            [.. file.Preamble.Where(static line => line.Kind == ClaimsLineKind.Using).Select(static line => line.Text["using ".Length..].Trim())],
            [.. file.Blocks.Where(block => !lines.Contains(block.Header.Number)).Select(block => new ClaimsSourceBlock(
                block.Header.Text,
                [.. block.Body.Select(line => new ClaimsSourceLine(Place(line).Line, Place(line).Column, line.Text, lines.Contains(line.Number)))]))]);
        var syntax = refused.Select(diagnostic => new ClaimResult(
            path, diagnostic.Line, diagnostic.Column, members.GetValueOrDefault(At(diagnostic.Line).Number, ""), At(diagnostic.Line).Text,
            ClaimOutcome.Refused, diagnostic.Code, diagnostic.Message));
        return [.. syntax.Concat(runner.Run(source, cancellationToken)).OrderBy(static result => result.Line).ThenBy(static result => result.Column)];

        (int Line, int Column) Place(ClaimsLine line) => map?.Locate(line.Number, line.Column) is { } place ? (place.Line, place.Column) : (line.Number, line.Column);
    }
}
