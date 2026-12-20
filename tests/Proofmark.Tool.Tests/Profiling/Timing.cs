using System.Text.Json;
using System.Xml.Linq;
using Proofmark.Tool.Commands;
using Proofmark.Tool.Processes;
using Proofmark.Tool.Profiling;
using Xunit;

namespace Proofmark.Tool.Tests.Profiling;

/// <summary>
/// <c>proofmark profile</c> and <c>flamegraph</c>: each claim test's times, as Proofmark.Testing's ClaimTiming writes
/// them while <c>dotnet test</c> runs, gathered per claim, listed slowest first or drawn as a flame graph.
/// </summary>
public sealed class Timing
{
    // Add's block (2–4) and Neg's (6–7).
    private const string Calc = """
        # Calc
        Lib.Calc.Add
            Add(1, 2) --> 3
            Add(2, 2) --> 4

        Lib.Calc.Neg
            Neg(1) --> -1
        """;

    private const string DocKey = "M:Lib.Calc.Add(System.Int32,System.Int32)#1.1";

    // Two runs of line 3, one each of 4 and 7, a doc comment's claim, a file that is gone, and a key whose line the file
    // no longer holds as a claim (line 1, a comment above every header).
    private static readonly TimingRow[] Rows =
    [
        new("claims/calc.claims#1.1", 40, 10, 3),
        new("claims/calc.claims#1.1", 60, 10, 3),
        new("claims/calc.claims#1.2", 1000, 500, 4),
        new("claims/calc.claims#2.1", 5, 5, 7),
        new(DocKey, 200, 100, 12),
        new("claims/gone.claims#1.1", 1, 1, 3),
        new("claims/calc.claims#9.9", 0, 1, 1),
    ];

    // ── profile ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Profile_lists_each_claim_s_mean_times_slowest_first()
    {
        using var tool = Project();

        Assert.Equal(0, await tool.Run("profile", "Lib.Tests"));

        Assert.Equal(
            $"""
            claim                                                    runs  parse µs  call µs  check µs  total µs
            Lib.Tests/claims/calc.claims:4                              1       2.0   1000.0     500.0    1502.0
            {DocKey} (line 12)     1       0.0    200.0     100.0     300.0
            Lib.Tests/claims/calc.claims:3                              2       2.0     50.0      10.0      62.0
            Lib.Tests/claims/calc.claims:7                              1       2.0      5.0       5.0      12.0
            Lib.Tests/claims/gone.claims:3                              1       0.0      1.0       1.0       2.0
            Lib.Tests/claims/calc.claims:1                              1       0.0      0.0       1.0       1.0
            6 claims; in all, call 1.3 ms, check 0.6 ms per run
            Lib.Tests/Lib.Tests.csproj: 6 claims timed over 1 run on net11.0

            """,
            tool.Out);
        var request = Assert.Single(tool.Timings.Requests);
        Assert.Equal((Path.Combine(tool.Root, "Lib.Tests", "Lib.Tests.csproj"), null, null, 1), (request.Project, request.Configuration, request.Framework, request.Runs));
    }

    [Fact]
    public async Task Top_lists_only_the_slowest_and_the_build_options_reach_the_runs()
    {
        using var tool = Project();

        Assert.Equal(0, await tool.Run("profile", "Lib.Tests/Lib.Tests.csproj", "--top", "2", "--runs", "3", "-c", "Debug", "-f", "net10.0", "-p:X=1"));

        Assert.Contains("the 2 slowest of 6 claims; in all", tool.Out, StringComparison.Ordinal);
        Assert.Contains("6 claims timed over 3 runs on net11.0", tool.Out, StringComparison.Ordinal);
        Assert.Equal(5, tool.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        var request = Assert.Single(tool.Timings.Requests);
        Assert.Equal(("Debug", "net10.0", 3), (request.Configuration, request.Framework, request.Runs));
        Assert.Equal(["X=1"], request.Properties);
    }

    [Fact]
    public async Task A_claims_file_runs_its_project_s_tests_and_keeps_only_its_own_claims()
    {
        using var tool = Project();

        Assert.Equal(0, await tool.Run("profile", "Lib.Tests/claims/calc.claims", "--top", "0"));

        Assert.Contains("Lib.Tests/Lib.Tests.csproj: 4 claims timed over 1 run", tool.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("gone", tool.Out, StringComparison.Ordinal);
        Assert.DoesNotContain(DocKey, tool.Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 1, "Lib.Tests/Lib.Tests.csproj: dotnet test failed (exit code 1) and timed no claim: error CS1002")]
    [InlineData(true, 0, "Lib.Tests/Lib.Tests.csproj: 6 claims timed over 1 run; dotnet test failed (exit code 1) and timed no claim: error CS1002")]
    public async Task A_failed_run_is_named_and_one_that_timed_nothing_exits_1(bool timed, int exit, string note)
    {
        using var tool = Project();
        // A run that timed claims names its framework when it knows it; this one does not.
        tool.Timings.Answer = _ => new TimingResult(timed ? Rows : [], timed ? null : "net11.0", "dotnet test failed (exit code 1) and timed no claim: error CS1002");

        Assert.Equal(exit, await tool.Run("profile", "Lib.Tests"));

        Assert.EndsWith($"\n{note}\n", tool.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_claims_file_under_no_project_is_timed_by_no_test()
    {
        using var tool = new ToolHarness();
        _ = tool.Write("loose.claims", Calc);

        Assert.Equal(1, await tool.Run("profile", "loose.claims"));

        Assert.EndsWith("0 claims; in all, call 0.0 ms, check 0.0 ms per run\nloose.claims: under no project, so no test runs it\n", tool.Out, StringComparison.Ordinal);
        Assert.Empty(tool.Timings.Requests);
    }

    [Theory]
    [InlineData("name at least one path")]
    [InlineData("--runs takes a whole number of at least 1, not '0'", "Lib.Tests", "--runs", "0")]
    [InlineData("--runs takes a whole number of at least 1, not 'x'", "Lib.Tests", "--runs", "x")]
    [InlineData("--top takes a whole number of at least 0, not '-1'", "Lib.Tests", "--top", "-1")]
    [InlineData("--runs takes a whole number of at least 1, not '0'", "Lib.Tests", "--runs", "0", "--top", "x")]
    [InlineData("missing is no file or directory", "missing")]
    [InlineData("'--write' is no option of this command", "Lib.Tests", "--write")]
    public async Task A_profile_usage_error_names_the_mistake_with_exit_code_2(string error, params string[] args)
    {
        using var tool = Project();

        Assert.Equal(2, await tool.Run(["profile", .. args]));

        Assert.StartsWith($"proofmark: {error}\n", tool.Error, StringComparison.Ordinal);
        Assert.Empty(tool.Timings.Requests);
    }

    [Fact]
    public void Parsing_a_line_is_timed_by_the_clock_over_several_parses()
    {
        Assert.Equal(2.0, ClaimProfiles.Parse("Add(1, 2) --> 3", new FakeClock()));
        Assert.True(ClaimProfiles.Parse("Add(1, 2) --> 3", TimeProvider.System) >= 0);
    }

    // ── flamegraph ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_flame_graph_is_an_svg_of_each_claim_s_stack_over_its_parse_call_and_check()
    {
        using var tool = Project();

        Assert.Equal(0, await tool.Run("flamegraph", "Lib.Tests", "-o", "out.svg"));

        Assert.Equal("wrote out.svg: 6 claims\nLib.Tests/Lib.Tests.csproj: 6 claims timed over 1 run on net11.0\n", tool.Out);
        var svg = XDocument.Parse(await File.ReadAllTextAsync(Path.Combine(tool.Root, "out.svg"), TestContext.Current.CancellationToken));
        XNamespace ns = "http://www.w3.org/2000/svg";
        var titles = svg.Descendants(ns + "title").Select(static title => title.Value).ToList();
        Assert.Equal("all (1879.0 µs, 100.0%)", titles[0]);
        Assert.Contains("Lib.Tests/Lib.Tests.csproj (1879.0 µs, 100.0%)", titles);
        Assert.Contains("claims/calc.claims (1577.0 µs, 83.9%)", titles);
        Assert.Contains("Lib.Calc.Add (1564.0 µs, 83.2%)", titles);
        Assert.Contains("line 4 (1502.0 µs, 79.9%)", titles);
        Assert.Contains($"{DocKey[..DocKey.IndexOf('#', StringComparison.Ordinal)]} (300.0 µs, 16.0%)", titles);
        Assert.Contains("claims/gone.claims (2.0 µs, 0.1%)", titles);
        Assert.Equal(3, titles.Count(static title => title.StartsWith("parse ", StringComparison.Ordinal)));
        // A frame too narrow for its name shows the name's start, and one too narrow for that shows none.
        var labels = svg.Descendants(ns + "text").Select(static text => text.Value).ToList();
        Assert.Contains("proofmark flamegraph: 6 claims, µs per run", labels);
        Assert.Contains(labels, static label => label.EndsWith("..", StringComparison.Ordinal));
        Assert.True(svg.Descendants(ns + "g").Count() > labels.Count - 1);
    }

    [Fact]
    public async Task A_flame_graph_in_json_is_a_speedscope_profile_weighed_in_microseconds()
    {
        using var tool = Project();

        Assert.Equal(0, await tool.Run("flamegraph", "Lib.Tests", "--output", "out.json"));

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(tool.Root, "out.json"), TestContext.Current.CancellationToken));
        var frames = json.RootElement.GetProperty("shared").GetProperty("frames").EnumerateArray().Select(static frame => frame.GetProperty("name").GetString()!).ToList();
        var profile = json.RootElement.GetProperty("profiles")[0];
        Assert.Equal(("sampled", "microseconds", 1879.0), (profile.GetProperty("type").GetString(), profile.GetProperty("unit").GetString(), profile.GetProperty("endValue").GetDouble()));
        var samples = profile.GetProperty("samples").EnumerateArray().Select(sample => string.Join(";", sample.EnumerateArray().Select(at => frames[at.GetInt32()]))).ToList();
        var weights = profile.GetProperty("weights").EnumerateArray().Select(static weight => weight.GetDouble()).ToList();
        Assert.Equal(15, samples.Count);
        Assert.Equal(samples.Count, weights.Count);
        Assert.Equal(1000.0, weights[samples.IndexOf("Lib.Tests/Lib.Tests.csproj;claims/calc.claims;Lib.Calc.Add;line 4;call")]);
        Assert.Contains($"Lib.Tests/Lib.Tests.csproj;M:Lib.Calc.Add(System.Int32,System.Int32);line 12;check", samples);
        Assert.Contains("Lib.Tests/Lib.Tests.csproj;claims/calc.claims;line 1;check", samples);
    }

    [Fact]
    public async Task Claims_that_took_no_time_still_draw_every_frame()
    {
        using var tool = Project();
        tool.Timings.Answer = _ => new TimingResult([new("claims/gone.claims#1.1", 0, 0, 3)], "net11.0", null);

        Assert.Equal(0, await tool.Run("flamegraph", "Lib.Tests", "-o", "out.svg"));

        var svg = await File.ReadAllTextAsync(Path.Combine(tool.Root, "out.svg"), TestContext.Current.CancellationToken);
        Assert.Contains("<title>check (0.0 µs, 100.0%)</title>", svg, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_no_claim_timed_nothing_is_written()
    {
        using var tool = Project();
        tool.Timings.Answer = _ => new TimingResult([], "net11.0", "dotnet test failed (exit code 1) and timed no claim: x");

        Assert.Equal(1, await tool.Run("flamegraph", "Lib.Tests", "-o", "out.svg"));

        Assert.StartsWith("no claim was timed, so nothing is written\n", tool.Out, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(tool.Root, "out.svg")));
    }

    [Fact]
    public async Task A_flame_graph_of_a_project_that_timed_nothing_beside_one_that_did_exits_1()
    {
        using var tool = Project();
        _ = tool.Write("Other.Tests/Other.Tests.csproj", "<Project />");
        tool.Timings.Answer = request => request.Project.Contains("Other", StringComparison.Ordinal)
            ? new TimingResult([], null, "evaluating the project failed (exit code 1): x")
            : new TimingResult(Rows, "net11.0", null);

        Assert.Equal(1, await tool.Run("flamegraph", ".", "-o", "out.svg"));

        Assert.EndsWith("Other.Tests/Other.Tests.csproj: evaluating the project failed (exit code 1): x\n", tool.Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("name the file to write with -o out.svg or -o out.json", "Lib.Tests")]
    [InlineData("out.png is no .svg or .json file", "Lib.Tests", "-o", "out.png")]
    [InlineData("name at least one path", "-o", "out.svg")]
    [InlineData("--runs takes a whole number of at least 1, not '0'", "Lib.Tests", "-o", "out.svg", "--runs", "0")]
    [InlineData("missing is no file or directory", "missing", "-o", "out.svg")]
    public async Task A_flamegraph_usage_error_names_the_mistake_with_exit_code_2(string error, params string[] args)
    {
        using var tool = Project();

        Assert.Equal(2, await tool.Run(["flamegraph", .. args]));

        Assert.StartsWith($"proofmark: {error}\n", tool.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("profile", "--help")]
    [InlineData("help", "profile")]
    [InlineData("flamegraph", "--help")]
    [InlineData("help", "flamegraph")]
    public async Task Help_shows_each_command_s_options(params string[] args)
    {
        using var tool = new ToolHarness();

        Assert.Equal(0, await tool.Run(args));

        Assert.Equal((args[0] == "help" ? args[1] : args[0]) == "profile" ? ProfileCommand.Help + "\n" : FlamegraphCommand.Help + "\n", tool.Out);
    }

    // ── dotnet test ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Each_run_is_dotnet_test_on_the_project_s_first_framework_with_a_fresh_timings_file()
    {
        var runner = new FakeRunner(
            new ProcessResult(0, """{ "Properties": { "TargetFramework": "", "TargetFrameworks": "net10.0; net11.0" } }"""),
            new ProcessResult(0, "passed"),
            new ProcessResult(0, "passed"));
        var files = new List<string>();
        runner.OnRun = (arguments, environment) =>
        {
            if (environment.TryGetValue(TestTimings.Variable, out var file))
            {
                files.Add(file);
                File.WriteAllText(file, $"claims/calc.claims#1.1\t{files.Count * 10}\t5\t3\nnot a row\n");
            }
        };

        var result = await new TestTimings(runner, "dotnet").Time(new TimingRequest("/repo/Lib.Tests/Lib.Tests.csproj", "Debug", null, ["X=1"], 2), TestContext.Current.CancellationToken);

        Assert.Equal(["msbuild", "/repo/Lib.Tests/Lib.Tests.csproj", "-nologo", "-getProperty:TargetFramework", "-getProperty:TargetFrameworks", "-c", "Debug", "-p:X=1"], runner.Calls[0].Arguments);
        Assert.Equal(["test", "--project", "/repo/Lib.Tests/Lib.Tests.csproj", "-f", "net10.0", "-c", "Debug", "-p:X=1"], runner.Calls[1].Arguments);
        Assert.Equal("/repo/Lib.Tests", runner.Calls[1].Directory);
        Assert.Equal(2, files.Distinct(StringComparer.Ordinal).Count());
        Assert.All(files, static file => Assert.False(File.Exists(file)));
        Assert.Equal(("net10.0", null), (result.Framework, result.Failure));
        Assert.Equal([10L, 20L], result.Rows.Select(static row => row.Call));
    }

    [Theory]
    [InlineData(true, "some tests failed (dotnet test exit code 2); their times are kept")]
    [InlineData(false, "dotnet test failed (exit code 2) and timed no claim: one / two")]
    public async Task A_failing_run_ends_the_runs(bool timed, string failure)
    {
        var runner = new FakeRunner(new ProcessResult(2, "one\ntwo\n"));
        runner.OnRun = (_, environment) =>
        {
            if (timed)
            {
                File.WriteAllText(environment[TestTimings.Variable], "k#1.1\t1\t1\t3\n");
            }
        };

        var result = await new TestTimings(runner, "dotnet").Time(new TimingRequest("/repo/T/T.csproj", null, "net11.0", [], 3), TestContext.Current.CancellationToken);

        Assert.Equal(["test", "--project", "/repo/T/T.csproj", "-f", "net11.0"], Assert.Single(runner.Calls).Arguments);
        Assert.Equal((timed ? 1 : 0, "net11.0", failure), (result.Rows.Count, result.Framework, result.Failure));
    }

    [Theory]
    [InlineData(1, "{ }", "evaluating the project failed (exit code 1): { }")]
    [InlineData(0, "no json", "evaluating the project failed (exit code 0): no json")]
    public async Task A_project_that_does_not_evaluate_runs_no_tests(int exit, string output, string failure)
    {
        var runner = new FakeRunner(new ProcessResult(exit, output));

        var result = await new TestTimings(runner, "dotnet").Time(new TimingRequest("/repo/T/T.csproj", null, null, [], 1), TestContext.Current.CancellationToken);

        _ = Assert.Single(runner.Calls);
        Assert.Equal(([], null, failure), (result.Rows, result.Framework, result.Failure));
    }

    [Fact]
    public async Task A_project_that_names_no_framework_runs_without_one()
    {
        var runner = new FakeRunner(new ProcessResult(0, """{ "Properties": { "TargetFramework": "", "TargetFrameworks": "" } }"""), new ProcessResult(0, ""));

        var result = await new TestTimings(runner, "dotnet").Time(new TimingRequest("/repo/T/T.csproj", null, null, [], 1), TestContext.Current.CancellationToken);

        Assert.Equal(["test", "--project", "/repo/T/T.csproj"], runner.Calls[1].Arguments);
        Assert.Equal((null, null), (result.Framework, result.Failure));
    }

    [Theory]
    [InlineData("k#1.1\t1\t2\t3", true)]
    [InlineData("k#1.1\t1\t2", false)]
    [InlineData("k#1.1\tx\t2\t3", false)]
    [InlineData("k#1.1\t1\t-2\t3", false)]
    [InlineData("k#1.1\t1\t2\tthree", false)]
    public void A_timings_file_s_rows_are_its_four_field_lines(string line, bool row) =>
        Assert.Equal(row ? 1 : 0, TestTimings.Read([line]).Count);

    private static ToolHarness Project()
    {
        var tool = new ToolHarness();
        _ = tool.Write("Lib.Tests/Lib.Tests.csproj", "<Project />");
        _ = tool.Write("Lib.Tests/claims/calc.claims", Calc);
        tool.Timings.Answer = _ => new TimingResult(Rows, "net11.0", null);
        return tool;
    }
}
