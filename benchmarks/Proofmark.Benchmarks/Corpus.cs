using System.Text;
using Proofmark.Cel.Tests.Conformance;

namespace Proofmark.Benchmarks;

/// <summary>
/// The realistic inputs every benchmark reads: the pinned cel-conformance expressions, the Resultful parity snapshot
/// when present (or a synthetic claim corpus), and Cucumber's good Gherkin files. Each is loaded once per process.
/// </summary>
internal static class Corpus
{
    private static readonly string Root = FindRoot();

    private static readonly string[] SuiteFiles =
    [
        "basic.textproto",
        "comparisons.textproto",
        "conversions.textproto",
        "fields.textproto",
        "fp_math.textproto",
        "integer_math.textproto",
        "lists.textproto",
        "logic.textproto",
        "macros.textproto",
        "macros2.textproto",
        "parse.textproto",
        "plumbing.textproto",
        "string.textproto",
    ];

    /// <summary>Every <c>expr</c> of the conformance test files, in file order.</summary>
    public static IReadOnlyList<string> Expressions { get; } = LoadExpressions();

    /// <summary>Each member's documentation ID and its claim block lines.</summary>
    public static IReadOnlyList<(string DocId, IReadOnlyList<string> Lines)> ClaimMembers { get; } = LoadClaims();

    /// <summary>The good Cucumber feature files, by file name.</summary>
    public static IReadOnlyDictionary<string, string> Features { get; } =
        Directory.GetFiles(Path.Combine(Root, "git-deps", "cucumber-gherkin", "testdata", "good"), "*.feature")
            .Order(StringComparer.Ordinal)
            .ToDictionary(path => Path.GetFileName(path), File.ReadAllText, StringComparer.Ordinal);

    private static List<string> LoadExpressions()
    {
        var dir = Path.Combine(Root, "git-deps", "cel-conformance", "tests", "simple", "testdata");
        return [.. SuiteFiles
            .SelectMany(name => TextMessage.Parse(File.ReadAllText(Path.Combine(dir, name))).All<TextMessage>("section"))
            .SelectMany(section => section.All<TextMessage>("test").Select(test => test.Text("expr")).OfType<string>())];
    }

    private static List<(string, IReadOnlyList<string>)> LoadClaims()
    {
        var parityPath = Path.Combine(Root, "tests", "Proofmark.Generator.Tests", "Parity", "resultful.claims");
        if (File.Exists(parityPath))
        {
            var members = new List<(string DocId, List<string> Lines)>();
            foreach (var line in File.ReadAllLines(parityPath).Where(l => l is not ("" or ['#', ..])))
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

        IReadOnlyList<string> sample =
        [
            "Ok(1) ── Map(x => x + 1) ──▶ Ok(2)",
            "Err(\"bad\") ── Map(x => x + 1) ──▶ Err(\"bad\")    (x not called)",
            "seed: 10, [5, 2, 3] ── Fold((a, b) => a + b) ──▶ 20",
        ];
        return [.. Enumerable.Range(0, 60).Select(i => ($"M:Synthetic.Sample.Member{i}(System.Int32)", sample))];
    }

    private static string FindRoot()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "global.json")))
        {
            directory = Path.GetDirectoryName(directory)!;
        }

        return directory;
    }

    /// <summary>
    /// A consumer library: the claims as the doc comments of <paramref name="files"/> classes, each member beside an
    /// undocumented one with a body, so the generator's filter sees ordinary code too.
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
