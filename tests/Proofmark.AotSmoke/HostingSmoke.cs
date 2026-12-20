using Proofmark.Expressions;
using Proofmark.Hosting;

/// <summary>
/// Proofmark.Hosting under NativeAOT: a host reads a document through the catalogue, a fragment position maps back to
/// the document, and the catalogue's own diagnostic renders with its caret.
/// </summary>
internal static class HostingSmoke
{
    /// <summary>Runs the check.</summary>
    /// <returns>What went wrong, or null when nothing did.</returns>
    internal static string? Run()
    {
        var catalog = new HostCatalog([new LineHost()]);
        var document = new HostDocument("add.claims", "  1, 2 ── add(a, b) ──▶ 3");

        var fragment = catalog.Read(document).Fragments.Single();
        var located = fragment.Locate(1, 6).ToString();
        if (!string.Equals(located, "add.claims:1:8", StringComparison.Ordinal))
        {
            return $"Unexpected location: {located}";
        }

        var notes = new HostDocument("notes.txt", "just notes");
        var rendered = catalog.Read(notes).Diagnostics.Single().Render(notes);
        const string Expected = "error PM0901 at notes.txt:1:1\njust notes\n^ no host reads 'notes.txt'; the hosts are line";
        return string.Equals(rendered, Expected, StringComparison.Ordinal) ? null : $"Unexpected diagnostic: {rendered}";
    }

    /// <summary>A host that reads each indented line of a <c>.claims</c> document as one claim.</summary>
    private sealed class LineHost : IHost
    {
        public string Name => "line";

        public bool Reads(string path) => path.EndsWith(".claims", StringComparison.Ordinal);

        public HostReading Read(HostDocument document, CancellationToken cancellationToken)
        {
            var text = document.Line(1)!;
            var start = new Position(1, text.Length - text.TrimStart().Length + 1);
            var fragment = new FragmentWriter(document.Path, start).Write(text.Trim(), start).ToFragment(FragmentKind.Claims);
            return new HostReading([fragment], []);
        }
    }
}
