using Proofmark.Expressions;
using Proofmark.Hosting;

namespace Proofmark.Fuzz;

/// <summary>
/// The host source maps: a fragment written from a document's runs maps every one of its characters back to the
/// document character it came from, and any position at all maps inside the document. The input is the document; its
/// own characters choose the cuts, so the fuzzer steers the runs too. A position past a line's end continues from its
/// last character, so only its line is checked.
/// </summary>
internal static class SourceMapOracle
{
    private static readonly Position Anchor = new(2, 3);

    public static void Check(string text)
    {
        var lines = text.Split('\n');
        var writer = new FragmentWriter("doc.yaml", Anchor);
        List<(int Line, int Column, int DocumentLine, int DocumentColumn)> written = [];
        var fragmentLine = 1;
        var started = false;
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].TrimEnd('\r');
            if (line.StartsWith('#', StringComparison.Ordinal))
            {
                continue; // a host skips some lines, such as comments
            }

            if (started)
            {
                _ = writer.NewLine();
                fragmentLine++;
            }

            started = true;
            var column = 1;
            var from = line.Length - line.TrimStart(' ').Length; // a host drops indentation
            while (from < line.Length)
            {
                // A run ends after a character that is a multiple of 3, so the input's characters choose the cuts.
                if (line[from] == '\r')
                {
                    from++; // a run never holds a line break, so a host drops a stray carriage return
                    continue;
                }

                var to = from;
                while (to < line.Length && line[to] % 3 != 0 && line[to] != '\r')
                {
                    to++;
                }

                to = Math.Min(to + (to < line.Length && line[to] != '\r' ? 1 : 0), line.Length);
                _ = writer.Write(line[from..to], new Position(index + 1, from + 1));
                for (var i = 0; i < to - from; i++)
                {
                    written.Add((fragmentLine, column + i, index + 1, from + 1 + i));
                }

                column += to - from;
                from = to;
            }
        }

        var fragment = writer.ToFragment(FragmentKind.Claims);
        var fragmentLines = fragment.Text.Split('\n');
        foreach (var (line, column, documentLine, documentColumn) in written)
        {
            var located = fragment.Map.Locate(line, column);
            OracleException.Require(
                located.Line == documentLine && located.Column == documentColumn && string.Equals(located.Path, "doc.yaml", StringComparison.Ordinal),
                $"fragment {line}:{column} maps to the character it came from, {documentLine}:{documentColumn}",
                text,
                $"mapped to {located}");
            OracleException.Require(fragmentLines[line - 1][column - 1] == lines[documentLine - 1][documentColumn - 1], $"fragment {line}:{column} holds the document's character", text);
        }

        for (var line = -1; line <= fragmentLines.Length + 2; line++)
        {
            var length = line >= 1 && line <= fragmentLines.Length ? fragmentLines[line - 1].Length : 0;
            foreach (var column in new[] { -1, 0, 1, length, length + 1, length + 5 })
            {
                var located = fragment.Map.Locate(line, column);
                var inside = located == new SourceLocation("doc.yaml", Anchor.Line, Anchor.Column)
                    || (located.Line >= 1 && located.Line <= lines.Length && located.Column >= 1);
                OracleException.Require(inside, $"fragment {line}:{column} maps inside the document", text, $"mapped to {located}");
            }
        }
    }
}
