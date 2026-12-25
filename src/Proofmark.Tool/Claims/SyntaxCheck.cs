using Proofmark.Claims;
using Proofmark.Claims.Headers;
using Proofmark.Expressions;
using Proofmark.Hosting;

namespace Proofmark.Tool.Claims;

/// <summary>
/// What a <c>.claims</c> text shows without binding: the codes the generator's reader gives a line that names no member
/// (PM0529) or is no claim (PM0530), and every parse diagnostic of each block's claims and definitions, at the file's
/// own lines. The messages are the generator's.
/// </summary>
internal static class SyntaxCheck
{
    private const string NoMember = "PM0529";
    private const string NotAClaim = "PM0530";
    private const string Example = "such as Calc.Add";

    /// <summary>The diagnostics of <paramref name="text"/>, a <c>.claims</c> file at <paramref name="path"/>, or a block of
    /// claims in it, which <paramref name="map"/> places; <paramref name="bound"/> marks them as a build would see
    /// them.</summary>
    public static IReadOnlyList<ToolDiagnostic> Check(string path, string text, bool bound, SourceMap? map = null)
    {
        var file = ClaimsText.Read(text);
        var found = new List<ToolDiagnostic>();
        (int Line, int Column) Place(int line, int column) => map?.Locate(line, column) is { } place ? (place.Line, place.Column) : (line, column);
        void Report(ClaimsLine at, int column, string code, string message)
        {
            var place = Place(at.Number, column);
            found.Add(new ToolDiagnostic(path, place.Line, place.Column, ToolDiagnostic.Error, code, message, bound));
        }


        foreach (var line in file.Preamble.Where(static line => line.Kind == ClaimsLineKind.Body))
        {
            Report(line, line.Column, NoMember, $"'{line.Text}' is under no member; put the member's name above it at the margin, {Example}");
        }

        foreach (var block in file.Blocks)
        {
            if (Refusal(block.Header.Text) is { } refusal)
            {
                Report(block.Header, 1, NoMember, refusal);
            }

            foreach (var line in block.Lines.Where(static line => line.Kind == ClaimsLineKind.Using))
            {
                Report(line, 1, NoMember, $"'{line.Text}' comes after the first member; put each using line above it");
            }

            var body = block.Body.ToList();
            var claims = new List<ClaimsLine>();
            foreach (var line in body)
            {
                if (ClaimParser.ParseLine(line.Text, new Position(1, 1)).Line is ClaimProse)
                {
                    Report(line, line.Column, NotAClaim, $"'{line.Text}' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment");
                }
                else
                {
                    claims.Add(line);
                }
            }

            var parsed = ClaimParser.ParseBlock(string.Join("\n", claims.Select(static line => line.Text)), new Position(1, 1));
            foreach (var diagnostic in parsed.Diagnostics)
            {
                // A position a message names (PM0628's first definition) is the block's; it is shown as the file's.
                var at = claims[diagnostic.Position.Line - 1];
                var message = diagnostic.MessageWith(place =>
                {
                    var line = claims[place.Line - 1];
                    var (row, column) = Place(line.Number, line.Column + place.Column - 1);
                    return $"{row}:{column}";
                });
                Report(at, at.Column + diagnostic.Position.Column - 1, diagnostic.Code, message);
            }
        }

        return found;
    }

    /// <summary>Why a header names no member a claim can call, or null for a member's name or a method or property ID:
    /// the generator's rule.</summary>
    private static string? Refusal(string header) => ClaimsHeader.Names(header)
        ? ClaimsHeader.Parse(header, out var error) is null ? $"'{header}' is not a member's name: {error}" : null
        : (header[0], header.Length > 2) switch
        {
            ('M' or 'P', true) => null,
            ('T', _) => $"'{header}' names a type; a claims file names a member, the type then its name, {Example}",
            ('F' or 'E', _) => $"'{header}' names a field or an event, which a claim can't call; name a method or a property, {Example}",
            _ => $"'{header}' is not a member's documentation ID; write the member's name at the margin, {Example}",
        };
}
