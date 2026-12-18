using Proofmark.Generator.Tests.Dogfood;
using Xunit;

namespace Proofmark.Generator.Tests.Docs;

/// <summary>
/// Every fenced block of docs/*.md and README.md does what its info string says, run through the real generator and
/// runtime (<see cref="DocRunner"/>): a doc example that stops doing what it says fails here, with its page and line.
/// </summary>
public sealed class DocExamples
{
    /// <summary>README.md and every page under docs/, repository-relative.</summary>
    public static TheoryData<string> Pages =>
    [
        .. Directory.GetFiles(System.IO.Path.Combine(OwnDocs.Root, "docs"), "*.md")
            .Select(static f => System.IO.Path.GetRelativePath(OwnDocs.Root, f).Replace('\\', '/'))
            .Append("README.md")
            .Order(StringComparer.Ordinal),
    ];

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_block_on_the_page_does_what_it_says(string page)
    {
        var read = DocPage.Read(page, await File.ReadAllTextAsync(System.IO.Path.Combine(OwnDocs.Root, page), TestContext.Current.CancellationToken));

        var problems = await DocRunner.Run(read, OwnDocs.Root);

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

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
        { "```\n2\n```\n", ["page.md:1: '' is no block kind; write claims, claims refuses PMxxxx, claims fails, csharp, text, or <language> from <path>"] },
        { "```claims refuses 527\n```\n", ["page.md:1: 'claims refuses 527' is no block kind; write claims, claims refuses PMxxxx, claims fails, csharp, text, or <language> from <path>"] },
        { "```mermaid\nflowchart LR\n```\n", ["page.md:1: 'mermaid' is no block kind; write claims, claims refuses PMxxxx, claims fails, csharp, text, or <language> from <path>"] },
        { "```feature\nFeature: Pay\n```\n", ["page.md:1: 'feature' is no block kind; write claims, claims refuses PMxxxx, claims fails, csharp, text, or <language> from <path>"] },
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
        Assert.Equal(problems, await DocRunner.Run(DocPage.Read("page.md", page), OwnDocs.Root));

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

        Assert.Empty(await DocRunner.Run(DocPage.Read("page.md", page), OwnDocs.Root));
    }
}
