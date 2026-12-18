using System.Text.Json;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Shell;
using Xunit;

namespace Proofmark.Tool.Tests.Checking;

/// <summary><c>proofmark check</c>: what it builds, what it only parses, what it prints, and its exit code.</summary>
public sealed class Check
{
    private const string Header = "M:Lib.Calc.Add(System.Int32,System.Int32)";

    private static ToolDiagnostic Bound(string file, int line, string severity, string code, string message) =>
        new(file, line, 5, severity, code, message, Bound: true);

    [Fact]
    public async Task A_project_is_built_and_each_of_its_diagnostics_is_printed_as_the_IDE_shows_it()
    {
        using var tool = new ToolHarness();
        var project = tool.Write("Tests/Tests.csproj", "<Project />");
        var claims = tool.Write("Tests/claims/calc.claims", $"{Header}\n    1, 2 -- Add() --> Twice(3)\n");
        tool.Binding.Results[project] =
        [
            Bound(claims, 2, "warning", "PM0520", "'Twice' is not a definition"),
            Bound(claims, 1, "error", "PM0529", "'T:Lib.Calc' names a type"),
        ];

        var exit = await tool.Run("check", "Tests", "-c", "Release", "--framework", "net10.0", "-p:ProofmarkPackageVersion=1.2.3");

        Assert.Equal(1, exit);
        Assert.Equal(
            """
            Tests/claims/calc.claims:1:5: error PM0529: 'T:Lib.Calc' names a type
            Tests/claims/calc.claims:2:5: warning PM0520: 'Twice' is not a definition
            1 error, 1 warning; 1 project built, 0 files parsed, not bound

            """,
            tool.Out);
        var request = Assert.Single(tool.Binding.Requests);
        Assert.Equal((project, "Release", "net10.0"), (request.Project, request.Configuration, request.Framework));
        Assert.Equal(["ProofmarkPackageVersion=1.2.3"], request.Properties);
    }

    [Fact]
    public async Task Warnings_alone_exit_0_and_a_clean_project_says_what_it_built()
    {
        using var tool = new ToolHarness();
        var project = tool.Write("Tests/Tests.csproj", "<Project />");
        var claims = tool.Write("Tests/a.claims", $"{Header}\n");
        tool.Binding.Results[project] = [Bound(claims, 2, "warning", "PM0527", "never says what T is")];

        Assert.Equal(0, await tool.Run("check", "Tests/Tests.csproj"));
        Assert.EndsWith("0 errors, 1 warning; 1 project built, 0 files parsed, not bound\n", tool.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_claims_file_is_built_through_its_project_and_shows_only_its_own_diagnostics()
    {
        using var tool = new ToolHarness();
        var project = tool.Write("Tests/Tests.csproj", "<Project />");
        var mine = tool.Write("Tests/claims/mine.claims", $"{Header}\n");
        var other = tool.Write("Tests/claims/other.claims", $"{Header}\n");
        tool.Binding.Results[project] =
        [
            Bound(mine, 2, "error", "PM0520", "mine"),
            Bound(other, 2, "error", "PM0520", "other"),
            new(project, 0, 0, "error", "BUILD", "the build failed", Bound: true),
        ];

        Assert.Equal(1, await tool.Run("check", "Tests/claims/mine.claims"));
        Assert.Equal(
            """
            Tests/Tests.csproj: error BUILD: the build failed
            Tests/claims/mine.claims:2:5: error PM0520: mine
            2 errors, 0 warnings; 1 project built, 0 files parsed, not bound

            """,
            tool.Out);
    }

    [Fact]
    public async Task A_library_is_checked_by_the_test_projects_that_name_it_as_a_doc_project()
    {
        using var tool = new ToolHarness();
        var library = tool.Write("Lib/Lib.csproj", "<Project />");
        var calc = tool.Write("Lib/Calc.cs", "class Calc { }");
        var other = tool.Write("Lib/Other.cs", "class Other { }");
        var tests = tool.Write("Lib.Tests/Lib.Tests.csproj", """<Project><ItemGroup><ProofmarkDocProject Include="..\Lib\Lib.csproj" /></ItemGroup></Project>""");
        _ = tool.Write("Unrelated/Unrelated.csproj", "<Project />");
        var elsewhere = tool.Write("Lib.Tests/claims/x.claims", $"{Header}\n");
        tool.Binding.Results[tests] =
        [
            Bound(calc, 8, "error", "PM0520", "'Sum' is not a definition"),
            Bound(other, 3, "error", "PM0520", "'Max' is not a definition"),
            Bound(elsewhere, 2, "error", "PM0520", "a claims file's"),
        ];

        Assert.Equal(1, await tool.Run("check", "Lib/Calc.cs"));
        Assert.Equal(tests, Assert.Single(tool.Binding.Requests).Project);
        Assert.StartsWith("Lib/Calc.cs:8:5: error PM0520: 'Sum' is not a definition\n1 error,", tool.Out, StringComparison.Ordinal);

        using var whole = new ToolHarness();
        _ = whole.Write("Lib/Lib.csproj", "<Project />");
        var wholeCalc = whole.Write("Lib/Calc.cs", "class Calc { }");
        var wholeTests = whole.Write("Lib.Tests/Lib.Tests.csproj", """<Project><ItemGroup><ProofmarkDocProject Include="../Lib/Lib.csproj"/></ItemGroup></Project>""");
        var wholeClaims = whole.Write("Lib.Tests/claims/x.claims", $"{Header}\n");
        whole.Binding.Results[wholeTests] = [Bound(wholeCalc, 8, "error", "PM0520", "lib"), Bound(wholeClaims, 2, "error", "PM0520", "tests")];

        Assert.Equal(1, await whole.Run("check", "Lib/Lib.csproj"));
        Assert.StartsWith("Lib/Calc.cs:8:5: error PM0520: lib\n1 error,", whole.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_diagnostic_two_frameworks_report_is_printed_once()
    {
        using var tool = new ToolHarness();
        var project = tool.Write("Tests/Tests.csproj", "<Project />");
        var claims = tool.Write("Tests/a.claims", $"{Header}\n");
        tool.Binding.Results[project] = [Bound(claims, 2, "error", "PM0520", "twice"), Bound(claims, 2, "error", "PM0520", "twice")];

        _ = await tool.Run("check", "Tests", "Tests/a.claims");

        Assert.Single(tool.Binding.Requests);
        Assert.Equal(2, tool.Out.Split('\n').Length - 1);
    }

    [Fact]
    public async Task No_build_parses_each_claims_file_of_a_project_and_says_nothing_was_bound()
    {
        using var tool = new ToolHarness();
        _ = tool.Write("Tests/Tests.csproj", "<Project />");
        _ = tool.Write("Tests/claims/a.claims", "T:Lib.Calc\n");
        _ = tool.Write("Tests/obj/skipped.claims", "T:Lib.Skipped\n");
        _ = tool.Write("Tests/Calc.cs", "class Calc { }");

        Assert.Equal(1, await tool.Run("check", "Tests/Tests.csproj", "Tests/Calc.cs", "--no-build"));
        Assert.Empty(tool.Binding.Requests);
        Assert.Equal(
            """
            Tests/claims/a.claims:1:1: error PM0529: 'T:Lib.Calc' names a type; a claims file names a method (M:) or a property (P:), such as M:Lib.Calc.Add(System.Int32,System.Int32) (parsed, not bound)
            1 error, 0 warnings; 0 projects built, 1 file parsed, not bound

            """,
            tool.Out);
    }

    [Fact]
    public async Task Parsing_reports_what_the_generator_s_reader_refuses_at_each_line()
    {
        using var tool = new ToolHarness();
        _ = tool.Write("bad.claims", """
                1 -- F() --> 2
            using NodaTime
            T:Lib.Calc
            T:
            F:Lib.Calc.Max
            E:Lib.Calc.Changed
            M:
            Lib.Calc.Add
            P:Lib.Calc.Value
                (a = 1)
                (a = 2)
            using Late
            M:Lib.Calc.Add(System.Int32,System.Int32)
                2, 3 -- Add() --> 5
            Z
            """);

        Assert.Equal(1, await tool.Run("check", "bad.claims", "--no-build"));
        Assert.Equal(
            """
            bad.claims:1:5: error PM0529: '1 -- F() --> 2' is under no member; put the member's documentation ID above it at the margin, such as M:Lib.Calc.Add(System.Int32,System.Int32) (parsed, not bound)
            bad.claims:3:1: error PM0529: 'T:Lib.Calc' names a type; a claims file names a method (M:) or a property (P:), such as M:Lib.Calc.Add(System.Int32,System.Int32) (parsed, not bound)
            bad.claims:4:1: error PM0529: 'T:' names a type; a claims file names a method (M:) or a property (P:), such as M:Lib.Calc.Add(System.Int32,System.Int32) (parsed, not bound)
            bad.claims:5:1: error PM0529: 'F:Lib.Calc.Max' names a field or an event, which a claim can't call; name a method (M:) or a property (P:), such as M:Lib.Calc.Add(System.Int32,System.Int32) (parsed, not bound)
            bad.claims:6:1: error PM0529: 'E:Lib.Calc.Changed' names a field or an event, which a claim can't call; name a method (M:) or a property (P:), such as M:Lib.Calc.Add(System.Int32,System.Int32) (parsed, not bound)
            bad.claims:7:1: error PM0529: 'M:' is not a member's documentation ID; write one at the margin, such as M:Lib.Calc.Add(System.Int32,System.Int32) (parsed, not bound)
            bad.claims:8:1: error PM0529: 'Lib.Calc.Add' is not a member's documentation ID; write one at the margin, such as M:Lib.Calc.Add(System.Int32,System.Int32) (parsed, not bound)
            bad.claims:11:6: error PM0628: 'a' is already defined at 10:6; give each definition its own name (parsed, not bound)
            bad.claims:12:1: error PM0529: 'using Late' comes after the first member; put each using line above it (parsed, not bound)
            bad.claims:15:1: error PM0529: 'Z' is not a member's documentation ID; write one at the margin, such as M:Lib.Calc.Add(System.Int32,System.Int32) (parsed, not bound)
            10 errors, 0 warnings; 0 projects built, 1 file parsed, not bound

            """,
            tool.Out);
    }

    [Fact]
    public async Task A_claims_file_under_no_project_is_parsed_while_projects_are_built()
    {
        using var tool = new ToolHarness();
        var project = tool.Write("Tests/Tests.csproj", "<Project />");
        _ = tool.Write("loose/a.claims", $"{Header}\n    prose\n");

        Assert.Equal(1, await tool.Run("check", "Tests", "loose/a.claims"));
        Assert.Equal(project, Assert.Single(tool.Binding.Requests).Project);
        Assert.Contains("loose/a.claims:2:5: error PM0530: 'prose' is not a claim", tool.Out, StringComparison.Ordinal);
        Assert.EndsWith("1 error, 0 warnings; 1 project built, 1 file parsed, not bound\n", tool.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_page_is_parsed_only_and_a_refuses_fence_keeps_the_code_it_expects()
    {
        using var tool = new ToolHarness();
        _ = tool.Write("docs/page.md", $"""
            # Page

            ```claims refuses PM0628
            {Header}
                (a = 1)
                (a = 2)
            ```

            ```claims
            {Header}
                (b = 1)
                (b = 2)
                1 -- F( --> 2
            ```

            ```csharp
                not claims
            ```
            """);

        Assert.Equal(1, await tool.Run("check", "docs"));
        Assert.Equal(
            """
            docs/page.md:12:6: error PM0628: 'b' is already defined at 11:6; give each definition its own name (parsed, not bound)
            docs/page.md:13:5: error PM0530: '1 -- F( --> 2' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment (parsed, not bound)
            2 errors, 0 warnings; 0 projects built, 1 file parsed, not bound

            """,
            tool.Out);
    }

    [Fact]
    public async Task Json_carries_each_diagnostic_and_whether_it_was_bound()
    {
        using var tool = new ToolHarness();
        var project = tool.Write("Tests/Tests.csproj", "<Project />");
        var claims = tool.Write("Tests/a.claims", $"{Header}\n");
        _ = tool.Write("page.md", "```claims\nT:X\n```\n");
        tool.Binding.Results[project] = [Bound(claims, 2, "warning", "PM0520", "bound")];

        Assert.Equal(1, await tool.Run("check", "Tests", "page.md", "--format", "json"));

        using var json = JsonDocument.Parse(tool.Out);
        var root = json.RootElement;
        Assert.Equal((1, 1), (root.GetProperty("errors").GetInt32(), root.GetProperty("warnings").GetInt32()));
        Assert.Equal(["Tests/Tests.csproj"], root.GetProperty("built").EnumerateArray().Select(static e => e.GetString()));
        Assert.Equal(["page.md"], root.GetProperty("parsed").EnumerateArray().Select(static e => e.GetString()));
        var diagnostics = root.GetProperty("diagnostics").EnumerateArray().ToList();
        Assert.Equal(["Tests/a.claims", "page.md"], diagnostics.Select(static d => d.GetProperty("file").GetString()));
        Assert.Equal([true, false], diagnostics.Select(static d => d.GetProperty("bound").GetBoolean()));
        Assert.Equal((2, 5, "warning", "PM0520", "bound"), (diagnostics[0].GetProperty("line").GetInt32(), diagnostics[0].GetProperty("column").GetInt32(), diagnostics[0].GetProperty("severity").GetString(), diagnostics[0].GetProperty("code").GetString(), diagnostics[0].GetProperty("message").GetString()));
    }

    [Fact]
    public async Task A_file_outside_the_folder_is_shown_by_its_full_path()
    {
        using var tool = new ToolHarness();
        using var outside = new ToolHarness();
        var page = outside.Write("page.md", "```claims\nT:X\n```\n");

        _ = await tool.Run("check", page);

        Assert.StartsWith($"{page.Replace('\\', '/')}:2:1: error PM0529:", tool.Out, StringComparison.Ordinal);
    }

    public static TheoryData<string[], string> Misuse => new()
    {
        { ["check"], "name at least one path" },
        { ["check", "x", "--format", "xml"], "--format is text or json, not 'xml'" },
        { ["check", "x", "--format"], "--format needs a value" },
        { ["check", "x", "--verbose"], "'--verbose' is no option of this command" },
        { ["check", "x", "-p:NoValue"], "'-p:NoValue' sets no property; write -p:Name=Value" },
        { ["check", "missing.claims"], "missing.claims is no file or directory" },
        { ["check", "notes.txt"], "notes.txt is no .csproj, .claims, .md, .cs file" },
        { ["check", "-"], "- is no file or directory" },
    };

    [Theory]
    [MemberData(nameof(Misuse))]
    public async Task Misuse_exits_2_with_the_reason_and_the_command_s_help(string[] args, string reason)
    {
        using var tool = new ToolHarness();
        _ = tool.Write("notes.txt", "");

        Assert.Equal(2, await tool.Run(args));
        Assert.StartsWith($"proofmark: {reason}\n\nproofmark check <paths>", tool.Error, StringComparison.Ordinal);
        Assert.Empty(tool.Out);
    }

    [Fact]
    public async Task Options_take_their_value_inline_and_properties_their_long_spelling()
    {
        using var tool = new ToolHarness();
        var project = tool.Write("Tests/Tests.csproj", "<Project />");

        Assert.Equal(0, await tool.Run("check", "--configuration=Debug", "--property:A=1", "Tests"));

        Assert.Equal((project, "Debug", "A=1"), (tool.Binding.Requests[0].Project, tool.Binding.Requests[0].Configuration, tool.Binding.Requests[0].Properties[0]));
    }

    [Fact]
    public void Outside_a_repository_a_library_s_consumers_are_looked_for_beside_it()
    {
        var root = Path.Combine(Path.GetTempPath(), "proofmark-tool-tests", Guid.NewGuid().ToString("N"), "work");
        try
        {
            _ = Directory.CreateDirectory(Path.Combine(root, "Lib"));
            _ = Directory.CreateDirectory(Path.Combine(root, "Lib.Tests"));
            var library = Path.Combine(root, "Lib", "Lib.csproj");
            File.WriteAllText(library, "<Project />");
            var tests = Path.Combine(root, "Lib.Tests", "Lib.Tests.csproj");
            File.WriteAllText(tests, """<Project><ItemGroup><ProofmarkDocProject Include="..\Lib\Lib.csproj" /></ItemGroup></Project>""");

            Assert.Equal([tests], Consumers.Of(library));

            File.WriteAllText(Path.Combine(root, "Lib", ".git"), "gitdir: elsewhere");
            Assert.Empty(Consumers.Of(library));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(root)!, recursive: true);
        }
    }
}
