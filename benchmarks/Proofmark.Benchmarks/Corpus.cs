using System.Text;
using Proofmark.Cel.Tests.Conformance;

namespace Proofmark.Benchmarks;

/// <summary>
/// The realistic inputs every benchmark reads, from the repository's own suites: the conformance expressions, the
/// Resultful parity claims, and Cucumber's good Gherkin files. Each is loaded once per process.
/// </summary>
internal static class Corpus
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Corpus");

    /// <summary>Every <c>expr</c> of the conformance test files, in file order.</summary>
    public static IReadOnlyList<string> Expressions { get; } = LoadExpressions();

    /// <summary>The Resultful parity snapshot: each member's documentation ID and its claim block lines.</summary>
    public static IReadOnlyList<(string DocId, IReadOnlyList<string> Lines)> ClaimMembers { get; } = LoadClaims();

    /// <summary>The good Cucumber feature files, by file name.</summary>
    public static IReadOnlyDictionary<string, string> Features { get; } =
        Directory.GetFiles(Path.Combine(Folder, "gherkin"), "*.feature")
            .Order(StringComparer.Ordinal)
            .ToDictionary(path => Path.GetFileName(path), File.ReadAllText, StringComparer.Ordinal);

    private static List<string> LoadExpressions()
    {
        return [.. Directory.GetFiles(Path.Combine(Folder, "conformance"), "*.textproto").Order(StringComparer.Ordinal)
            .SelectMany(path => TextMessage.Parse(File.ReadAllText(path)).All<TextMessage>("section"))
            .SelectMany(section => section.All<TextMessage>("test").Select(test => test.Text("expr")).OfType<string>())];
    }

    private static List<(string, IReadOnlyList<string>)> LoadClaims()
    {
        var members = new List<(string DocId, List<string> Lines)>();
        foreach (var line in File.ReadAllLines(Path.Combine(Folder, "resultful.claims")).Where(l => l is not ("" or ['#', ..])))
        {
            if (line.StartsWith("    ", StringComparison.Ordinal))
            {
                members[^1].Lines.Add(line[4..]);
            }
            else
            {
                members.Add((line, []));
            }
        }

        return [.. members.Select(m => (m.DocId, (IReadOnlyList<string>)m.Lines))];
    }

    /// <summary>
    /// A consumer library shaped like Resultful: the parity claims as the doc comments of <paramref name="files"/>
    /// classes, each member beside an undocumented one with a body, so the generator's filter sees ordinary code too.
    /// </summary>
    public static IReadOnlyList<string> ClaimSources(int files)
    {
        var sources = Enumerable.Range(0, files).Select(_ => new StringBuilder()).ToArray();
        for (var i = 0; i < files; i++)
        {
            _ = sources[i].Append("namespace Consumer;\n\n/// <summary>Claims, part ").Append(i).Append(".</summary>\npublic static class Part").Append(i).Append("\n{\n");
        }

        for (var m = 0; m < ClaimMembers.Count; m++)
        {
            var source = sources[m % files];
            _ = source.Append("    /// <summary>Member ").Append(m).Append(".</summary>\n    /// <code>\n");
            foreach (var line in ClaimMembers[m].Lines)
            {
                _ = source.Append("    /// ").Append(line.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal)).Append('\n');
            }

            _ = source.Append("    /// </code>\n    public static int Member").Append(m).Append("(int x) => x + ").Append(m).Append(";\n\n")
                .Append("    private static int Helper").Append(m).Append("(int x)\n    {\n        var y = x * 2;\n        return y > 10 ? y : x;\n    }\n\n");
        }

        return [.. sources.Select(s => s.Append("}\n").ToString())];
    }
}
