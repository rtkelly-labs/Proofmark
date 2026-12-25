using Proofmark.Backends.Protocol;
using Proofmark.Backends.Running;
using Proofmark.Tool.Claims;

namespace Proofmark.Tool.Running;

/// <summary>Runs a <c>.claims</c> text or a block of one: each line the syntax check refuses is a result of its own, and the
/// rest run.</summary>
internal static class ClaimsRun
{
    /// <summary>A block that shows claims failing or refused, and they aren't.</summary>
    private const string Unkept = "PM1011";

    /// <summary>Every result of a block, at the lines and columns of the file it is in.</summary>
    public static IReadOnlyList<ClaimResult> Results(ClaimRunner runner, ClaimsBlockText block, CommentStyle style, CancellationToken cancellationToken)
    {
        if (block.Unclosed is { } unclosed)
        {
            return [new ClaimResult(block.Path, unclosed.Line, unclosed.Column, "", block.Opening.Text, ClaimOutcome.Refused, unclosed.Code, unclosed.Message)];
        }

        var results = AsWritten(runner, block, style, cancellationToken);
        return block.Fails ? Failing(block, results) : block.Refuses.Count > 0 ? Refusing(block, results) : results;
    }

    /// <summary>The results of a <c>claims fails</c> block: a claim that fails is as it says, and one that holds is not.</summary>
    private static IReadOnlyList<ClaimResult> Failing(ClaimsBlockText block, IReadOnlyList<ClaimResult> results) =>
        results.Count == 0
            ? [Unlike(block, "this block has no claim, and says its claims fail")]
            : [.. results.Select(static result => result.Outcome switch
            {
                ClaimOutcome.Failed => AsSaid(result),
                ClaimOutcome.Passed => result with { Outcome = ClaimOutcome.Failed, Code = Unkept, Message = $"{result.Claim} holds, and its block says it fails" },
                _ => result,
            })];

    /// <summary>The results of a <c>claims refuses PMxxxx</c> block: a claim with one of its codes is as it says, and each code
    /// needs one. A claim that holds may stand beside those.</summary>
    private static IReadOnlyList<ClaimResult> Refusing(ClaimsBlockText block, IReadOnlyList<ClaimResult> results) =>
    [
        .. block.Refuses.Where(code => results.All(result => result.Code != code)).Select(code => Unlike(block, $"this block says it refuses a claim with {code}, and none is")),
        .. results.Select(result => result.Code is { } code && block.Refuses.Contains(code, StringComparer.Ordinal) ? AsSaid(result) : result),
    ];

    private static ClaimResult AsSaid(ClaimResult result) => result with { Outcome = ClaimOutcome.Passed, Code = null, Message = null };

    private static ClaimResult Unlike(ClaimsBlockText block, string message) =>
        new(block.Path, block.Opening.Line, block.Opening.Column, "", block.Opening.Text, ClaimOutcome.Failed, Unkept, message);

    private static IReadOnlyList<ClaimResult> AsWritten(ClaimRunner runner, ClaimsBlockText block, CommentStyle style, CancellationToken cancellationToken)
    {
        var (members, parameters) = DocumentedMember.Of(block, style, runner.Has);
        if (members.Count > 1)
        {
            return [new ClaimResult(block.Path, block.Lines[0].Line, block.Lines[0].Column, "", block.Lines[0].Text, ClaimOutcome.Refused, "PM1004", $"these claims may be about {string.Join(" or ", members.Order(StringComparer.Ordinal))}, so none is run; write the one they are about above them")];
        }

        var read = block.Read(members.Count == 1 ? members[0] : null);
        return Results(runner, block.Path, read.Text, cancellationToken, read, members.Count == 1 ? parameters : null);
    }

    /// <summary>Every result of a text, in line order; no line of it goes without one. <paramref name="placed"/>
    /// places a block's in the file it is in, and <paramref name="declared"/> is what its declaration takes when its first
    /// header is the member declared.</summary>
    public static IReadOnlyList<ClaimResult> Results(ClaimRunner runner, string path, string text, CancellationToken cancellationToken, PlacedClaims? placed = null, IReadOnlyList<IReadOnlyList<string>>? declared = null)
    {
        var file = ClaimsText.Read(text);
        var refused = SyntaxCheck.Check(path, text, bound: true, placed);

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
                [.. block.Body.Select(line => new ClaimsSourceLine(Place(line).Line, Place(line).Column, line.Text, lines.Contains(line.Number)))]) { Declared = block == file.Blocks[0] ? declared : null })]);
        var syntax = refused.Select(diagnostic => new ClaimResult(
            path, diagnostic.Line, diagnostic.Column, members.GetValueOrDefault(At(diagnostic.Line).Number, ""), At(diagnostic.Line).Text,
            ClaimOutcome.Refused, diagnostic.Code, diagnostic.Message));
        return [.. syntax.Concat(runner.Run(source, cancellationToken)).OrderBy(static result => result.Line).ThenBy(static result => result.Column)];

        (int Line, int Column) Place(ClaimsLine line) => placed?.Locate(line.Number, line.Column) ?? (line.Number, line.Column);
    }
}
