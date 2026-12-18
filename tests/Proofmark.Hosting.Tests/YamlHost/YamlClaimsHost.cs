using Proofmark.Hosting;

namespace Proofmark.Hosting.Tests.YamlHost;

/// <summary>
/// The toy host that proves the seam: claims in a small YAML subset, grouped under the operation they are about.
/// <code>
/// add:
///   - 1, 2 ── add(a, b) ──▶ 3
///   - "\"a\" ── add(a, b) ──▶ \"ab\""
///   - |
///     Scenario: adds two numbers
///       When add(1, 2)
///       Then 3
/// </code>
/// It reads only that subset, line by line: <c>name:</c> lines at the margin, <c>- item</c> lines indented under
/// them, an item as a plain scalar (to <c> #</c>), a double-quoted scalar (escapes <c>\"</c> and <c>\\</c>), or a
/// <c>|</c> block; a plain item can't start with a YAML indicator such as <c>[</c>. Plain and quoted items are one-line claims; a block is Gherkin. Its codes are its own (YHxx), as a
/// plugin host's would be.
/// </summary>
internal sealed class YamlClaimsHost : IHost
{
    /// <summary>YAML's indicator characters, which can't start a plain scalar (<c>"</c> and <c>|</c> are read above).</summary>
    private const string Indicators = "[]{},&*!>'%@`";

    public string Name => "yaml-claims";

    public bool Reads(string path) => path.EndsWith(".claims.yaml", StringComparison.Ordinal);

    public HostReading Read(HostDocument document, CancellationToken cancellationToken)
    {
        var lines = document.Text.Split('\n').Select(static l => l.TrimEnd('\r')).ToArray();
        var fragments = new List<HostedFragment>();
        var diagnostics = new List<HostDiagnostic>();
        string? subject = null;

        for (var i = 0; i < lines.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = lines[i];
            var number = i + 1;
            var trimmed = line.TrimStart(' ');
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            var indent = line.Length - trimmed.Length;
            if (indent == 0 && IsKey(line))
            {
                subject = line[..^1];
                continue;
            }

            if (indent == 0 || !(trimmed == "-" || trimmed.StartsWith("- ", StringComparison.Ordinal)))
            {
                diagnostics.Add(At(document, number, indent + 1, "YH04", "this host reads 'operation:' lines and '- claim' items under them; this line is neither"));
                continue;
            }

            if (subject is null)
            {
                diagnostics.Add(At(document, number, indent + 1, "YH01", "a claim needs the operation it is about above it, e.g. 'add:'"));
                continue;
            }

            var value = trimmed.Length > 2 ? trimmed[2..] : "";
            var at = new DocumentPosition(number, indent + 3);
            if (value == "|")
            {
                i = Block(document, lines, i, indent, subject, fragments, diagnostics);
            }
            else if (value is ['"', ..])
            {
                Quoted(document, value, at, subject, fragments, diagnostics);
            }
            else
            {
                var comment = value.IndexOf(" #", StringComparison.Ordinal);
                var plain = (comment < 0 ? value : value[..comment]).TrimEnd();
                if (plain.Length == 0)
                {
                    diagnostics.Add(At(document, number, indent + 1, "YH05", "this item is empty; write a claim after '- '"));
                    continue;
                }

                if (Indicators.Contains(plain[0], StringComparison.Ordinal))
                {
                    diagnostics.Add(At(document, number, at.Column, "YH06", $"YAML reads a plain item starting with '{plain[0]}' as something else; quote the claim"));
                    continue;
                }

                fragments.Add(new FragmentWriter(document.Path, at).Write(plain, at).ToFragment(FragmentKind.Claims, subject));
            }
        }

        return new HostReading(fragments, diagnostics);
    }

    private static bool IsKey(string line) =>
        line.Length > 1 && line[^1] == ':' && line[..^1].All(static c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static HostDiagnostic At(HostDocument document, int line, int column, string code, string message) =>
        new(code, message, new SourceLocation(document.Path, line, column));

    /// <summary>Reads a <c>|</c> block from the lines after <paramref name="item"/>; gives the last line it took.</summary>
    private static int Block(HostDocument document, string[] lines, int item, int itemIndent, string subject, List<HostedFragment> fragments, List<HostDiagnostic> diagnostics)
    {
        var anchor = new DocumentPosition(item + 1, itemIndent + 3);
        var writer = new FragmentWriter(document.Path, anchor);
        var blockIndent = -1;
        var pendingLines = 0;
        var last = item;
        for (var j = item + 1; j < lines.Length; j++)
        {
            var line = lines[j];
            var content = line.TrimStart(' ');
            if (content.Length == 0)
            {
                // A blank line belongs to the block only if more of the block follows it.
                pendingLines += blockIndent < 0 ? 0 : 1;
                continue;
            }

            var indent = line.Length - content.Length;
            if (indent <= itemIndent || (blockIndent >= 0 && indent < blockIndent))
            {
                break;
            }

            if (blockIndent < 0)
            {
                blockIndent = indent;
            }

            for (; pendingLines > 0; pendingLines--)
            {
                _ = writer.NewLine();
            }

            if (last > item)
            {
                _ = writer.NewLine();
            }

            _ = writer.Write(line[blockIndent..], new DocumentPosition(j + 1, blockIndent + 1));
            last = j;
        }

        if (blockIndent < 0)
        {
            diagnostics.Add(At(document, item + 1, itemIndent + 3, "YH05", "this block is empty; write a scenario under '|', indented further"));
        }
        else
        {
            fragments.Add(writer.ToFragment(FragmentKind.Gherkin, subject));
        }

        return last;
    }

    /// <summary>Reads a double-quoted item, writing each escape as one character at its backslash.</summary>
    private static void Quoted(HostDocument document, string value, DocumentPosition at, string subject, List<HostedFragment> fragments, List<HostDiagnostic> diagnostics)
    {
        var writer = new FragmentWriter(document.Path, at);
        var run = 1;
        for (var k = 1; k < value.Length; k++)
        {
            var c = value[k];
            if (c == '"')
            {
                _ = writer.Write(value[run..k], at with { Column = at.Column + run });
                fragments.Add(writer.ToFragment(FragmentKind.Claims, subject));
                return;
            }

            if (c != '\\')
            {
                continue;
            }

            _ = writer.Write(value[run..k], at with { Column = at.Column + run });
            var escaped = k + 1 < value.Length ? value[k + 1] : '\0';
            if (escaped is not ('"' or '\\'))
            {
                diagnostics.Add(At(document, at.Line, at.Column + k, "YH03", "this host knows the escapes \\\" and \\\\ only; write the character itself"));
                return;
            }

            _ = writer.Write(escaped.ToString(), at with { Column = at.Column + k });
            k++;
            run = k + 1;
        }

        diagnostics.Add(At(document, at.Line, at.Column, "YH02", "this quoted claim is never closed; end it with '\"'"));
    }
}
