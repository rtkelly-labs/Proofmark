using System.Text.RegularExpressions;

namespace Proofmark.Tool.Measuring;

/// <summary>A claim line as the complexity report reads it.</summary>
/// <param name="Line">Its line number, from 1.</param>
/// <param name="Text">The line without its indent.</param>
/// <param name="Body">The claim without its trailing note.</param>
internal sealed record MeasuredLine(int Line, string Text, string Body);

/// <summary>A header and the claims and definitions under it.</summary>
/// <param name="Line">The header's line number.</param>
/// <param name="Header">The header.</param>
/// <param name="Claims">Its claim lines.</param>
/// <param name="Definitions">The names it defines, each defined anywhere in the block.</param>
internal sealed record MeasuredBlock(int Line, string Header, IReadOnlyList<MeasuredLine> Claims, IReadOnlySet<string> Definitions);

/// <summary>
/// A .claims file read as the complexity report reads it (claimlib.py's <c>read</c>): a claim is an indented line with
/// an outcome arrow, a definition an indented <c>(name = value)</c>; comments, blank lines and lines under no header are
/// skipped. The file's <c>using</c> lines are what it imports.
/// </summary>
internal static partial class ClaimsCorpus
{
    /// <summary>The blocks of <paramref name="text"/>, and the namespaces its using lines import.</summary>
    public static (IReadOnlyList<MeasuredBlock> Blocks, IReadOnlyList<string> Imports) Read(string text)
    {
        var blocks = new List<MeasuredBlock>();
        var imports = new List<string>();
        (int Line, string Header, List<MeasuredLine> Claims, HashSet<string> Definitions)? open = null;
        var lines = text.Split('\n');
        for (var number = 1; number <= lines.Length; number++)
        {
            var line = lines[number - 1];
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            if (!char.IsWhiteSpace(line[0]))
            {
                if (trimmed.StartsWith("using ", StringComparison.Ordinal))
                {
                    imports.Add(trimmed["using ".Length..].Trim());
                    continue;
                }

                Close();
                open = (number, trimmed, [], new HashSet<string>(StringComparer.Ordinal));
                continue;
            }

            if (open is not { } block)
            {
                continue;
            }

            var (body, _) = ClaimTokens.SplitNote(trimmed);
            var definition = Definition().Match(trimmed);
            if (ClaimTokens.Lex(body).Any(static token => token.Is("-->")))
            {
                block.Claims.Add(new MeasuredLine(number, trimmed, body));
            }
            else if (definition.Success)
            {
                _ = block.Definitions.Add(definition.Groups[1].Value);
            }
        }

        Close();
        return (blocks, imports);

        void Close()
        {
            if (open is { } done)
            {
                blocks.Add(new MeasuredBlock(done.Line, done.Header, done.Claims, done.Definitions));
            }
        }
    }

    [GeneratedRegex(@"^\(\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*)\)$")]
    private static partial Regex Definition();
}
