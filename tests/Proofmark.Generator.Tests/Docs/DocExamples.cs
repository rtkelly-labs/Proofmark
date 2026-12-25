using System.Text.RegularExpressions;
using Proofmark.Generator.Tests.Dogfood;
using Xunit;

namespace Proofmark.Generator.Tests.Docs;

/// <summary>
/// Every fenced block of docs/*.md and README.md does what its info string says, run through the real generator and
/// runtime (<see cref="DocRunner"/>): a doc example that stops doing what it says fails here, with its page and line.
/// </summary>
public sealed partial class DocExamples
{
    /// <summary>README.md and every page under docs/, repository-relative.</summary>
    public static TheoryData<string> Pages =>
    [
        .. Directory.GetFiles(System.IO.Path.Combine(OwnDocs.Root, "docs"), "*.md")
            .Select(static f => System.IO.Path.GetRelativePath(OwnDocs.Root, f).Replace('\\', '/'))
            .Append("README.md")
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>The pages are found when the tests run, so a new page can't be left out; docs/ is flat, so none hides below it.</summary>
    [Fact]
    public void The_pages_are_every_markdown_file_of_docs_and_the_readme()
    {
        var pages = Pages.Select(static row => (string)row.Data).ToList();
        var docs = System.IO.Path.Combine(OwnDocs.Root, "docs");

        Assert.Contains("README.md", pages);
        Assert.Contains(pages, static p => p.StartsWith("docs/", StringComparison.Ordinal));
        Assert.Equal(Directory.GetFiles(docs, "*.md").Length, Directory.GetFiles(docs, "*.md", SearchOption.AllDirectories).Length);
    }

    /// <summary>Every fence of every page names a language and a verb the harness knows.</summary>
    [Fact]
    public void Every_fence_says_its_language_and_what_it_does()
    {
        var problems = Pages.Select(static row => (string)row.Data)
            .SelectMany(static page => DocPage.Read(page, File.ReadAllText(System.IO.Path.Combine(OwnDocs.Root, page))).Problems)
            .ToList();

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>Each block does what its info string says, and every block the engine should run, it ran: a block passed over fails here.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_block_on_the_page_does_what_it_says(string page)
    {
        var read = DocPage.Read(page, await File.ReadAllTextAsync(System.IO.Path.Combine(OwnDocs.Root, page), TestContext.Current.CancellationToken));

        var (problems, ran) = await DocRunner.Run(read, OwnDocs.Root);

        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.Equal(read.Blocks.Where(static b => DocPage.Runs(b.Kind)).Select(static b => b.Line), ran.Select(static b => b.Line).Order());
    }

    /// <summary>
    /// The claim, scenario and wiring codes with no verified example yet, by the page that will own them: a page that adds
    /// one removes it here, and a new code needs an example or a place here.
    /// </summary>
    private static readonly string[] Pending =
    [
        // 12-errors: bind timings, info under -p:ProofmarkTimings=true, which a docs block can't set; pinned in Binding/BindTimings.
        "PM0539",
        // 03-claims: a redefinition, once its message names the first definition's line in the file.
        // 09-gherkin: scenarios and Gherkin run as tests, once .feature input lands.
        "PM0601", "PM0602", "PM0603", "PM0604", "PM0605", "PM0606", "PM0607", "PM0608", "PM0609", "PM0610", "PM0611",
        "PM0612", "PM0613", "PM0614", "PM0621", "PM0622", "PM0623", "PM0624", "PM0625", "PM0626", "PM0627",
        "PM0630", "PM0631", "PM0701", "PM0702", "PM0703", "PM0704",
        // 08-wiring: a fake for an interface with an event or indexer, and a wiring class from another assembly.
        "PM0814", "PM0817",
    ];

    /// <summary>Every claim, scenario and wiring code the catalogue lists has a verified example on some page, a refusal or a shown failure, or is pending.</summary>
    [Fact]
    public async Task Every_catalogued_claim_code_has_a_verified_example()
    {
        var catalogue = await File.ReadAllTextAsync(System.IO.Path.Combine(OwnDocs.Root, "docs", "12-errors.md"), TestContext.Current.CancellationToken);
        var codes = CatalogueRow().Matches(catalogue).Select(static m => m.Groups[1].Value).Order(StringComparer.Ordinal).ToList();
        var shown = Pages.Select(static row => (string)row.Data)
            .SelectMany(static page => DocPage.Read(page, File.ReadAllText(System.IO.Path.Combine(OwnDocs.Root, page))).Blocks)
            .SelectMany(static b => b.Kind.Verb is Verb.Shows ? b.Lines.Select(static l => l.Split(' ')[0]) : b.Kind.Codes)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(Pending.Order(StringComparer.Ordinal), codes.Where(code => !shown.Contains(code)));
    }

    [GeneratedRegex(@"^\| (PM0[5-8]\d\d) \|", RegexOptions.Multiline)]
    private static partial Regex CatalogueRow();

    private const string Calc = """
        ```csharp
        namespace Lib;

        public static class Calc
        {
            public static int Add(int a, int b) => a + b;
        }
        ```


        """;

    /// <summary>Each way a page can fail the harness, and the problem it reports.</summary>
    public static TheoryData<string, string[]> Broken => new()
    {
        { "```\n2\n```\n", ["page.md:1: '' is no block kind; write <language> [fails | refuses PMxxxx... | from <path>], the language one of claims, gherkin, csharp, xml, json, bash, yaml, text or a backend's (python, go, ...)"] },
        { "```claims refuses 527\n```\n", ["page.md:1: 'claims refuses 527' is no block kind; write <language> [fails | refuses PMxxxx... | from <path>], the language one of claims, gherkin, csharp, xml, json, bash, yaml, text or a backend's (python, go, ...)"] },
        { "```mermaid\nflowchart LR\n```\n", ["page.md:1: 'mermaid' is no block kind; write <language> [fails | refuses PMxxxx... | from <path>], the language one of claims, gherkin, csharp, xml, json, bash, yaml, text or a backend's (python, go, ...)"] },
        { "```feature\nFeature: Pay\n```\n", ["page.md:1: 'feature' is no block kind; write <language> [fails | refuses PMxxxx... | from <path>], the language one of claims, gherkin, csharp, xml, json, bash, yaml, text or a backend's (python, go, ...)"] },
        { "```gherkin fails\nFeature: Pay\n```\n", ["page.md:1: 'gherkin fails' is no block kind; write <language> [fails | refuses PMxxxx... | from <path>], the language one of claims, gherkin, csharp, xml, json, bash, yaml, text or a backend's (python, go, ...)"] },
        { "```text from README.md\nProofmark\n```\n", ["page.md:1: 'text from README.md' is no block kind; write <language> [fails | refuses PMxxxx... | from <path>], the language one of claims, gherkin, csharp, xml, json, bash, yaml, text or a backend's (python, go, ...)"] },
        { "```gherkin\nFeature: Pay\n  Scenario: twice\n    When f()\n    When g()\n    Then 1\n```\n", ["page.md:5: the engine refused it: PM0601 a scenario has one call under test; move setup calls into Given"] },
        { "```gherkin\nFeature: Pay\n```\n", ["page.md:1: the feature has no scenario that reads as a claim"] },
        { "```gherkin refuses PM0604\nFeature: Pay\n  Scenario: twice\n    When f()\n    # PM0601\n    When g()\n    Then 1\n```\n", ["page.md:1: expected PM0604, but the engine gave PM0601 at line 6: a scenario has one call under test; move setup calls into Given"] },
        { "```gherkin refuses PM0601\nFeature: Pay\n  Scenario: twice\n    When f()\n    # PM0601\n    When g()\n    Then 1\n```\n\n```text\nPM0601 two calls\n```\n", ["page.md:10: the text block shows\n  PM0601 two calls\nbut the engine gave\n  PM0601 a scenario has one call under test; move setup calls into Given"] },
        { "```claims\n    2, 3 -- Add() --> 5\n", ["page.md:1: this block is never closed"] },
        { "Prose.\n\n```text\nPM0501\n```\n", ["page.md:3: a text block shows the messages of the claims fails or claims refuses block directly above it, and there is none"] },
        { Calc + "```claims\nM:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 -- Add() --> 6\n```\n", ["page.md:12: the claim failed: PM0501 2, 3 -- Add() --> 6 does not hold: it gave 5"] },
        { Calc + "```claims\nM:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 -- Add() --> Sum(5)\n```\n", ["page.md:12: the engine refused it: PM0520 'Sum' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]", "page.md:12: no test ran this claim"] },
        { Calc + "```claims fails\nM:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 -- Add() --> 5\n```\n", ["page.md:12: the block says this claim fails, but it passed"] },
        { Calc + "```claims fails\nM:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 -- Add() --> 6\n    # gives 6\n```\n", ["page.md:12: the page says it gives 6, but the engine says: PM0501 2, 3 -- Add() --> 6 does not hold: it gave 5"] },
        { Calc + "```claims fails\nM:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 -- Add() --> 6\n```\n\n```text\nPM0501 it gave 5\n```\n", ["page.md:15: the text block shows\n  PM0501 it gave 5\nbut the engine gave\n  PM0501 2, 3 -- Add() --> 6 does not hold: it gave 5"] },
        { Calc + "```claims refuses PM0531\nM:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 -- Add() --> Sum(5)\n```\n", ["page.md:10: expected PM0531 at line 12, but the engine gave PM0520 at line 12: 'Sum' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]"] },
        { Calc + "```claims refuses PM0520\nM:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 -- Add() --> 5\n```\n", ["page.md:10: expected PM0520 at line 12, but the engine gave no diagnostic"] },
        { Calc + "```claims refuses PM0520\nM:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 -- Add() --> 5\n    2, 3 -- Add() --> Sum(5)\n```\n", ["page.md:10: a refuses block with several claims marks the refused ones with a # PM0520 comment above each"] },
        { "```csharp\nnamespace Lib;\n\npublic static class Calc\n{\n    /// <code>\n    /// 1 -- Twice() --> 3\n    /// </code>\n    public static int Twice(int x) => x * 2;\n}\n```\n", ["page.md:7: the claim failed: PM0501 1 -- Twice() --> 3 does not hold: it gave 2"] },
        { "```csharp fails\nnamespace Lib;\n\npublic static class Calc\n{\n    /// <code>\n    /// 1 -- Twice() --> 2\n    /// </code>\n    public static int Twice(int x) => x * 2;\n}\n```\n", ["page.md:7: the block says this claim fails, but it passed"] },
        { "```xml from tests/nowhere.csproj\n<Project />\n```\n", ["page.md:1: tests/nowhere.csproj is no file of the repository"] },
        { "```xml from tests/Skeleton/global.json\n<Project />\n```\n", ["page.md:1: the block is no longer an excerpt of tests/Skeleton/global.json"] },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task A_block_that_does_not_do_what_it_says_is_reported_at_its_line(string page, string[] problems) =>
        Assert.Equal(problems, (await DocRunner.Run(DocPage.Read("page.md", page), OwnDocs.Root)).Problems);

    /// <summary>Each verb, kept: a passing claim, a refusal at its marked line with its message shown, a failure with what it gave, doc claims that pass, fail and are refused, an excerpt.</summary>
    [Fact]
    public async Task A_page_whose_blocks_do_what_they_say_has_no_problems()
    {
        var page = """
            ```csharp
            namespace Lib;

            public static class Calc
            {
                /// <code>
                /// 2, 3 -- Add() --> 5
                /// </code>
                public static int Add(int a, int b) => a + b;
            }
            ```

            ```claims
            M:Lib.Calc.Add(System.Int32,System.Int32)
                2, 3 -- Add() --> 5
            ```

            ```gherkin
            Feature: Sum
              Scenario: two numbers
                When 2, 3 -- Add()
                Then 5
            ```

            ```gherkin refuses PM0601
            Feature: Sum
              Scenario: twice
                When Add(1, 2)
                # PM0601
                When Add(2, 3)
                Then 5
            ```

            ```claims refuses PM0520
            M:Lib.Calc.Add(System.Int32,System.Int32)
                2, 3 -- Add() --> 5
                # PM0520
                2, 3 -- Add() --> Sum(5)
            ```

            ```text
            PM0520 'Sum' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]
            ```

            ```claims fails
            M:Lib.Calc.Add(System.Int32,System.Int32)
                2, 3 -- Add() --> 6
                # gives 5
            ```

            ```claims refuses PM0520 PM0533
            M:Lib.Calc.Add(System.Int32,System.Int32)
                # PM0520
                (a = Nope + 1)
                # PM0533
                a, 1 -- Add() --> 2
            ```

            ```json from tests/Skeleton/global.json
            "runner": "Microsoft.Testing.Platform"
            ```

            ```csharp fails
            namespace Wrong;

            public static class Calc
            {
                /// <code>
                /// 2, 3 -- Add() --> 6
                /// </code>
                public static int Add(int a, int b) => a + b;
            }
            ```

            ```text
            PM0501 2, 3 -- Add() --> 6 does not hold: it gave 5
            ```

            ```csharp refuses PM0520
            namespace Unbound;

            public static class Calc
            {
                /// <code>
                /// 2, 3 -- Add() --> Sum(5)
                /// </code>
                public static int Add(int a, int b) => a + b;
            }
            ```

            ```text
            PM0520 'Sum' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]
            ```
            """;

        var read = DocPage.Read("page.md", page);

        var (problems, ran) = await DocRunner.Run(read, OwnDocs.Root);

        Assert.Empty(problems);
        Assert.Equal(read.Blocks.Where(static b => DocPage.Runs(b.Kind)).Select(static b => b.Line), ran.Select(static b => b.Line).Order());
        Assert.Equal(9, ran.Count);
    }
}
