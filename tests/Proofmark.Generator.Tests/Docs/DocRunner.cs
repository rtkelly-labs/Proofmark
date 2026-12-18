using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Proofmark.Generator.Tests.Binding;
using Proofmark.Scenarios;
using Proofmark.Testing;
using Xunit;

namespace Proofmark.Generator.Tests.Docs;

/// <summary>
/// Runs a page's blocks through the real generator and runtime, as <see cref="DocProject"/> runs any test project, and
/// reports each block that doesn't do what its info string says, as <c>page:line: what happened</c>. The page's
/// <c>csharp</c> blocks are its library; each <c>claims</c> block is a <c>.claims</c> file of the test project, at the
/// page's own path and lines, so every diagnostic and failure already names the page line. Each <c>gherkin</c> block is
/// read by <see cref="ScenarioParser"/>, at its page lines too; until a <c>.feature</c> file runs as tests, that is as far
/// as the engine takes it.
/// </summary>
internal static partial class DocRunner
{
    /// <summary>
    /// Every problem with <paramref name="page"/>'s blocks, none when each does what it says, and the blocks the engine ran,
    /// so a block the runner passes over is seen.
    /// </summary>
    public static async Task<(IReadOnlyList<string> Problems, IReadOnlyList<DocBlock> Ran)> Run(DocPage page, string root)
    {
        var problems = new List<string>(page.Problems);
        var ran = new List<DocBlock>();
        var passing = page.Blocks.Where(static b => b.Kind is { Language: "csharp", Verb: Verb.Passes }).ToList();
        var library = passing.Where(static b => !TestProject(b)).ToList();
        var tests = passing.Where(TestProject).ToList();
        var project = DocProject.Of([.. library.Select(b => (page.Path, b.AtPageLines))]);
        string[] testSources = [Registration(library), .. tests.Select(static b => b.AtPageLines)];
        if (passing.Count > 0)
        {
            await Check(page, [.. library, .. tests], project.Generate(testSources), problems);
            ran = [.. library, .. tests];
        }

        foreach (var block in page.Blocks)
        {
            switch (block.Kind)
            {
                case { Language: "claims", Verb: Verb.Passes or Verb.Fails or Verb.Refuses }:
                    await Check(page, [block], project.GenerateClaims(block.AtPageLines, page.Path, testSources), problems);
                    ran.Add(block);
                    break;
                case { Language: "csharp", Verb: Verb.Fails or Verb.Refuses } when TestProject(block):
                    // In place of the page's own test-project blocks: a wiring class it refuses stands alone.
                    await Check(page, [block], project.Generate(Registration(library), block.AtPageLines), problems);
                    ran.Add(block);
                    break;
                case { Language: "csharp", Verb: Verb.Fails or Verb.Refuses }:
                    await Check(page, [block], DocProject.Of([(page.Path, block.AtPageLines)]).Generate(Registration([block])), problems);
                    ran.Add(block);
                    break;
                case { Language: "gherkin", Verb: Verb.Passes or Verb.Refuses }:
                    Scenarios(page, block, problems);
                    ran.Add(block);
                    break;
                case { Verb: Verb.Excerpt, From: { } from }:
                    Excerpt(page, block, root, from, problems);
                    break;
                case { Verb: Verb.Shows } when block.After?.Kind.Verb is not (Verb.Fails or Verb.Refuses):
                    problems.Add($"{page.Path}:{block.Line}: a text block shows the messages of the claims fails or claims refuses block directly above it, and there is none");
                    break;
            }
        }

        return (problems, ran);
    }

    /// <summary>
    /// Reads a <c>gherkin</c> block as a feature: it gives claims and no diagnostic, or, refused, exactly its codes at its
    /// marked lines, and the text block below it shows their messages.
    /// </summary>
    private static void Scenarios(DocPage page, DocBlock block, List<string> problems)
    {
        var read = ScenarioParser.Parse(block.AtPageLines, TestContext.Current.CancellationToken);
        var diagnostics = read.Diagnostics.OrderBy(static d => d.Position.Line).ToList();
        var found = diagnostics.Select(static d => $"{d.Code} at line {d.Position.Line}").ToList();
        if (block.Kind.Verb is Verb.Passes)
        {
            foreach (var d in diagnostics)
            {
                problems.Add($"{page.Path}:{d.Position.Line}: the engine refused it: {d.Code} {d.Message}");
            }

            if (diagnostics.Count == 0 && read.Claims.Count == 0)
            {
                problems.Add($"{page.Path}:{block.Line}: the feature has no scenario that reads as a claim");
            }

            return;
        }

        var expected = block.Kind.Codes.SelectMany(code => Marked(block, code).Select(line => $"{code} at line {line}")).ToList();
        var same = expected.Count > 0
            ? found.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal))
            : block.Kind.Codes.Count == 1 && diagnostics.Count == 1 && diagnostics[0].Code == block.Kind.Codes[0];
        if (!same)
        {
            problems.Add($"{page.Path}:{block.Line}: expected {(expected.Count > 0 ? string.Join(", ", expected) : string.Join(" ", block.Kind.Codes))}, but the engine gave {(found.Count == 0 ? "no diagnostic" : string.Join("; ", diagnostics.Select(static d => $"{d.Code} at line {d.Position.Line}: {d.Message}")))}");
        }

        ShowsMessages(page, block, [.. diagnostics.Select(static d => $"{d.Code} {d.Message}")], problems);
    }

    /// <summary>Checks one generator run over <paramref name="blocks"/> against what their info string says, and any text block after them.</summary>
    private static async Task Check(DocPage page, List<DocBlock> blocks, Generated generated, List<string> problems)
    {
        var block = blocks[0];
        var diagnostics = generated.Run.Diagnostics
            .Select(static d => (d.Id, Line: d.Location.GetLineSpan().StartLinePosition.Line + 1, Message: d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)))
            .OrderBy(static d => d.Line)
            .ToList();
        var outcomes = await generated.RunTests();
        var claims = blocks.SelectMany(ClaimLines).ToList();
        var tested = outcomes.Where(static o => LineOf().IsMatch(o.Key))
            .ToDictionary(static o => int.Parse(LineOf().Match(o.Key).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), static o => o.Value);
        var messages = new List<string>();
        var where = $"{page.Path}:{block.Line}";
        if (block.Kind.Verb is Verb.Refuses)
        {
            var codes = block.Kind.Codes;
            var marked = codes.SelectMany(code => Marked(block, code).Select(line => (Code: code, Line: line))).OrderBy(static m => m.Line).ToList();
            var expected = marked.Count > 0 ? marked : codes.Count == 1 && claims.Count == 1 ? [(codes[0], claims[0])] : [];
            if (expected.Count == 0)
            {
                problems.Add($"{where}: a refuses block with several claims marks the refused ones with a # {string.Join(" or # ", codes)} comment above each");
                return;
            }

            var found = diagnostics.Select(static d => $"{d.Id} at line {d.Line}").ToList();
            if (!found.SequenceEqual(expected.Select(static e => $"{e.Code} at line {e.Line}")))
            {
                problems.Add($"{where}: expected {string.Join(", ", expected.Select(static e => $"{e.Code} at line {e.Line}"))}, but the engine gave {(found.Count == 0 ? "no diagnostic" : string.Join("; ", diagnostics.Select(static d => $"{d.Id} at line {d.Line}: {d.Message}")))}");
            }

            foreach (var d in diagnostics)
            {
                messages.Add($"{d.Id} {d.Message}");
            }

            claims = [.. claims.Except(expected.Select(static e => e.Line))];
        }
        else if (diagnostics.Count > 0)
        {
            foreach (var d in diagnostics)
            {
                problems.Add($"{page.Path}:{d.Line}: the engine refused it: {d.Id} {d.Message}");
            }
        }

        foreach (var line in claims)
        {
            var failure = tested.GetValueOrDefault(line);
            if (!tested.ContainsKey(line))
            {
                // In a refuses block the diagnostics are the check: a claim under a refused member has no test.
                if (block.Kind.Verb is not Verb.Refuses)
                {
                    problems.Add($"{page.Path}:{line}: no test ran this claim");
                }
            }
            else if (block.Kind.Verb is Verb.Fails)
            {
                if (failure is not ClaimFailedException { Message: var message } || message[..7] is not ("PM0501 " or "PM0502 " or "PM0801 "))
                {
                    problems.Add($"{page.Path}:{line}: the block says this claim fails, but it {(failure is null ? "passed" : $"threw {failure.GetType().Name}: {failure.Message}")}");
                }
                else
                {
                    messages.Add(message);
                    if (Gives(block, line) is { } gives && !message.EndsWith($" does not hold: it gave {gives}", StringComparison.Ordinal))
                    {
                        problems.Add($"{page.Path}:{line}: the page says it gives {gives}, but the engine says: {message}");
                    }
                }
            }
            else if (failure is not null)
            {
                problems.Add($"{page.Path}:{line}: the claim failed: {failure.Message}");
            }
        }

        ShowsMessages(page, block, messages, problems);
    }

    /// <summary>A text block directly below <paramref name="block"/> shows exactly <paramref name="messages"/>.</summary>
    private static void ShowsMessages(DocPage page, DocBlock block, List<string> messages, List<string> problems)
    {
        if (page.Blocks.FirstOrDefault(b => b.After == block && b.Kind.Verb is Verb.Shows) is { } text && !text.Lines.SequenceEqual(messages))
        {
            problems.Add($"{page.Path}:{text.Line}: the text block shows{Lines(text.Lines)}\nbut the engine gave{Lines(messages)}");
        }
    }

    /// <summary>
    /// Whether a C# block is the test project's, not the library's: it uses Proofmark.Testing, which a library never
    /// references (a <c>[ProofmarkWiring]</c> class). It compiles in the test project beside the page's library, at its page lines.
    /// </summary>
    private static bool TestProject(DocBlock block) => block.Lines.Any(static l => l.StartsWith("using Proofmark.Testing", StringComparison.Ordinal));

    /// <summary>
    /// The <c>[assembly: ...]</c> lines of <paramref name="blocks"/>: the test project's registration, each at its page line,
    /// so a diagnostic on a registration names the page's line.
    /// </summary>
    private static string Registration(List<DocBlock> blocks)
    {
        var registered = blocks.SelectMany(static b => b.Lines.Select((text, i) => (Line: b.PageLine(i), Text: text)))
            .Where(static l => l.Text.StartsWith("[assembly:", StringComparison.Ordinal))
            .ToDictionary(static l => l.Line, static l => l.Text);
        return string.Join("\n", Enumerable.Range(1, registered.Keys.DefaultIfEmpty(0).Max()).Select(line => registered.GetValueOrDefault(line, "")));
    }

    /// <summary>
    /// The page lines of a block's claims: its indented lines with arrows (a <c>.claims</c> block), or its doc comment lines
    /// with arrows (C#) but those of a <c>&lt;code lang="..."&gt;</c> block, which is another language's code.
    /// </summary>
    private static IEnumerable<int> ClaimLines(DocBlock block)
    {
        var other = false;
        for (var i = 0; i < block.Lines.Count; i++)
        {
            var text = block.Lines[i];
            if (block.Kind.Language != "csharp")
            {
                if (text.Length > 0 && char.IsWhiteSpace(text[0]) && text.TrimStart() is not ['#', ..] && Arrow().IsMatch(text))
                {
                    yield return block.PageLine(i);
                }

                continue;
            }

            other = other || (text.Contains("<code lang=", StringComparison.Ordinal) && !text.Contains("<code lang=\"claims\"", StringComparison.Ordinal));
            if (!other && text.TrimStart().StartsWith("///", StringComparison.Ordinal) && Arrow().IsMatch(text))
            {
                yield return block.PageLine(i);
            }

            other = other && !text.Contains("</code>", StringComparison.Ordinal);
        }
    }

    /// <summary>The page lines under a <c># PMxxxx</c> comment, or a <c>// PMxxxx</c> comment in C#.</summary>
    private static List<int> Marked(DocBlock block, string code) =>
        [.. block.Lines.Select((text, i) => (text, i)).Where(l => l.i > 0 && block.Lines[l.i - 1].Trim() == (block.Kind.Language == "csharp" ? $"// {code}" : $"# {code}")).Select(l => block.PageLine(l.i))];

    /// <summary>What the <c># gives ...</c> comment below the claim at <paramref name="line"/> shows, if there is one.</summary>
    private static string? Gives(DocBlock block, int line)
    {
        var below = line - block.Line;
        return below < block.Lines.Count && block.Lines[below].Trim() is var comment && comment.StartsWith("# gives ", StringComparison.Ordinal) ? comment["# gives ".Length..] : null;
    }

    /// <summary>An excerpt's lines, trimmed, must each be a line of the named file, in order; the page may leave lines out.</summary>
    private static void Excerpt(DocPage page, DocBlock block, string root, string from, List<string> problems)
    {
        var path = System.IO.Path.Combine(root, from);
        if (!File.Exists(path))
        {
            problems.Add($"{page.Path}:{block.Line}: {from} is no file of the repository");
            return;
        }

        var file = File.ReadAllLines(path).Select(static l => l.Trim()).Where(static l => l.Length > 0).ToList();
        var at = 0;
        foreach (var line in block.Lines.Select(static l => l.Trim()).Where(static l => l.Length > 0))
        {
            at = file.IndexOf(line, at) + 1;
            if (at == 0)
            {
                break;
            }
        }

        if (at == 0)
        {
            problems.Add($"{page.Path}:{block.Line}: the block is no longer an excerpt of {from}");
        }
    }

    private static string Lines(IEnumerable<string> lines) => string.Concat(lines.Select(static l => "\n  " + l));

    [GeneratedRegex(@"(?:^|\s)(?:-->|──▶)(?:\s|$)")]
    private static partial Regex Arrow();

    [GeneratedRegex(@"Line_(\d+)$")]
    private static partial Regex LineOf();
}
