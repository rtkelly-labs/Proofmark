using System.Text.RegularExpressions;

namespace Proofmark.Generator.Tests.Docs;

/// <summary>
/// A page's fenced blocks, each with the info string that says what it must do: <c>&lt;language&gt; [fails | refuses
/// PMxxxx... | from &lt;path&gt;]</c>, the language first, so a highlighter sees it.
/// <list type="bullet">
/// <item><c>claims</c>: a <c>.claims</c> file whose every claim passes; <c>claims refuses PM0527</c>: it gives exactly that
/// code, at each line under a <c># PM0527</c> comment or else at its only claim (<c>refuses PM0520 PM0533</c>: those codes,
/// each at its marked lines); <c>claims fails</c>: each claim fails
/// (PM0501, PM0502 for a stand-in a note says was not called, or PM0801 for a fake asked what no given covers), with the message a <c># gives ...</c>
/// comment below it shows.</item>
/// <item><c>csharp</c>: the page's library, compiled with its doc claims run; its <c>[assembly: ...]</c> lines are the
/// test project's registration too. <c>csharp fails</c> and <c>csharp refuses PM0520</c> are a library of their own,
/// whose doc claims fail or are refused as a <c>claims</c> block's are; a <c>// PM0520</c> comment marks a refused line.</item>
/// <item><c>gherkin</c>: a feature <c>Proofmark.Claims</c> reads into claims with no diagnostic; <c>gherkin refuses
/// PM0601</c>: it gives exactly those codes, at lines marked as a <c>claims</c> block's are.</item>
/// <item><c>text</c>: the messages of the refuses or fails block directly above it, one per line.</item>
/// <item><c>&lt;language&gt; from &lt;path&gt;</c>: an excerpt of a file CI builds or runs: each of its lines is a line of that
/// file, in order, though it may leave lines out.</item>
/// </list>
/// </summary>
internal sealed partial record DocPage(string Path, IReadOnlyList<DocBlock> Blocks, IReadOnlyList<string> Problems)
{
    /// <summary>The languages a block may be written in.</summary>
    public static readonly string[] Languages =
    [
        "claims", "gherkin", "csharp", "xml", "json", "bash", "yaml", "text",
        "python", "javascript", "typescript", "java", "go", "rust", "c", "cpp", "php", "ruby", "blood",
    ];

    private const string Grammar = "write <language> [fails | refuses PMxxxx... | from <path>], the language one of claims, gherkin, csharp, xml, json, bash, yaml, text or a backend's (python, go, ...)";

    /// <summary>Reads <paramref name="text"/>, the page at <paramref name="path"/>, into its blocks and the problems with their info strings.</summary>
    public static DocPage Read(string path, string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var blocks = new List<DocBlock>();
        var problems = new List<string>();
        var previousEnd = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                continue;
            }

            // A block in a list item is indented: its content loses the fence's indent.
            var indent = lines[i].Length - lines[i].TrimStart().Length;
            var open = i + 1;
            var close = Array.FindIndex(lines, i + 1, static l => l.Trim() == "```");
            if (close < 0)
            {
                problems.Add($"{path}:{open}: this block is never closed");
                break;
            }

            var info = lines[i].Trim()[3..].Trim();
            var adjacent = blocks.Count > 0 && lines[previousEnd..i].All(string.IsNullOrWhiteSpace);
            if (Parse(info) is { } kind)
            {
                blocks.Add(new DocBlock(open, kind, [.. lines[(i + 1)..close].Select(l => l.Length >= indent && string.IsNullOrWhiteSpace(l[..indent]) ? l[indent..] : l.TrimStart())], adjacent ? blocks[^1] : null));
            }
            else
            {
                problems.Add($"{path}:{open}: '{info}' is no block kind; {Grammar}");
            }

            previousEnd = close + 1;
            i = close;
        }

        return new DocPage(path, blocks, problems);
    }

    private static BlockKind? Parse(string info) => info.Split(' ', StringSplitOptions.RemoveEmptyEntries) switch
    {
        [var language, ..] when !Languages.Contains(language, StringComparer.Ordinal) => null,
        ["claims" or "gherkin" or "csharp", "refuses", .. var codes] when codes.Length > 0 && codes.All(static c => Code().IsMatch(c)) =>
            new BlockKind(info.Split(' ')[0], Verb.Refuses, codes, null),
        ["claims" or "gherkin" or "csharp"] => new BlockKind(info, Verb.Passes, [], null),
        ["claims" or "csharp", "fails"] => new BlockKind(info.Split(' ')[0], Verb.Fails, [], null),
        ["text"] => new BlockKind("text", Verb.Shows, [], null),
        [var language, "from", var file] when language != "text" => new BlockKind(language, Verb.Excerpt, [], file),
        _ => null,
    };

    /// <summary>Whether the harness runs <paramref name="kind"/> through the engine, rather than reading it.</summary>
    public static bool Runs(BlockKind kind) => kind is { Language: "claims" or "gherkin" or "csharp", Verb: Verb.Passes or Verb.Fails or Verb.Refuses };

    [GeneratedRegex(@"^PM\d{4}$")]
    private static partial Regex Code();
}

/// <summary>What a block must do.</summary>
internal enum Verb
{
    Passes,
    Fails,
    Refuses,
    Shows,
    Excerpt,
}

/// <summary>A block's info string, read: its language, its verb, the code it refuses with, the file it is an excerpt of.</summary>
internal sealed record BlockKind(string Language, Verb Verb, IReadOnlyList<string> Codes, string? From);

/// <summary>
/// One fenced block: <see cref="Line"/> is its opening fence's page line, so its content's line <c>i</c> (from 0) is page
/// line <c>Line + 1 + i</c>. <see cref="After"/> is the block it directly follows, with only blank lines between.
/// </summary>
internal sealed record DocBlock(int Line, BlockKind Kind, IReadOnlyList<string> Lines, DocBlock? After)
{
    /// <summary>The block's text with blank lines above it, so that each of its lines is at its page line.</summary>
    public string AtPageLines => new string('\n', Line) + string.Join("\n", Lines) + "\n";

    /// <summary>The page line of the block's content line <paramref name="index"/>.</summary>
    public int PageLine(int index) => Line + 1 + index;
}
