using System.Text.Json;
using Proofmark.Backends.Protocol;
using Proofmark.Tool.Shell;
using Xunit;

namespace Proofmark.Tool.Tests.Backends;

/// <summary><c>proofmark run</c> over a real backend process (tests/Proofmark.KitBackend): what it prints, its exit code and its options.</summary>
public sealed class BackendRuns : IDisposable
{
    private static readonly string[] Backend = ["--", "dotnet", Path.Combine(AppContext.BaseDirectory, "Proofmark.KitBackend.dll")];

    private static readonly string[] Counts = ["passed", "failed", "refused"];

    private readonly ToolHarness _tool = new();

    public void Dispose() => _tool.Dispose();

    [Fact]
    public async Task Each_claim_that_does_not_hold_is_an_error_at_its_line()
    {
        _ = _tool.Write("claims/kit.claims", """
            # What the kit adds and splits.
            using Kit

            Kit.add
                2, 3 -- add() --> 5
                2, 3 -- add() --> 6
                2 plus 3 is 5
            split
                "a,b" -- split() --> ["a", "b"]
                "a,b" -- join() --> 1
            """);

        var exit = await Run("claims");

        Assert.Equal((1, """
            claims/kit.claims:6:5: error PM0501: 2, 3 -- add() --> 6 does not hold: it gave 5
            claims/kit.claims:7:5: error PM0530: '2 plus 3 is 5' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment
            claims/kit.claims:10:5: error PM1004: the claim never calls split, the member it is under; move it under the member it calls
            5 claims in 1 file: 2 passed, 1 failed, 2 refused

            """), (exit, _tool.Out));
    }

    [Fact]
    public async Task Claims_that_all_hold_exit_0()
    {
        var file = _tool.Write("a.claims", "Kit.add\n    2, 3 -- add() --> 5\n");

        Assert.Equal((0, "1 claim in 1 file: 1 passed, 0 failed, 0 refused\n"), (await Run(file), _tool.Out));
    }

    [Fact]
    public async Task Claims_in_comments_and_pages_run_at_their_own_lines()
    {
        _ = _tool.Write("src/kit.kit", """
            class Other {
              /**
               * Adds.
               *
               * @example
               * (two = 2)
               * (two = 3)
               * two, 3 -- add() --> 5
               * [2, 3, 4,
               *  5] -- add() --> 6
               * 2, 3 -- add()
               *   --> 6
               */
              static add(a, b) {}

              /** @example
               * 1 -- lost() --> 2
               */
              static other() {}

              /** @example
               * [1] -- sum() --> 1
               * [2] -- sum() --> 2
               */
              static sum(x) {}
            }
            """);
        _ = _tool.Write("src/open.kit", "// ```claims\n// Kit.add\nfunc Add() {}\n");
        _ = _tool.Write("src/plain.kit", "class Plain {}\n");
        _ = _tool.Write("src/other.py", "# ```claims\n# never read\n# ```\n");
        _ = _tool.Write("src/README.md", """
            ```claims
            Kit.add
                2, 3 -- add() --> 5
            ```

            ```claims refuses PM0501
            Kit.add
                2, 3 -- add() --> 7
            ```

            ```claims fails
            Kit.add
                2, 3 -- add() --> 7
            ```
            """);

        var exit = await Run("src");

        Assert.Equal((1, """
            src/kit.kit:7:7: error PM0628: 'two' is already defined at 6:7; give each definition its own name
            src/kit.kit:9:6: error PM1005: ([2, 3, 4, 5]) does not fit Kit.add(a: int, b: int) -> int: 'b' is missing
            src/kit.kit:11:6: error PM0501: 2, 3 -- add() --> 6 does not hold: it gave 5
            src/kit.kit:17:6: error PM0529: '1 -- lost() --> 2' is under no member; put the member's name above it at the margin, such as Calc.Add
            src/kit.kit:22:6: error PM1004: these claims may be about Kit.sum or Lab.sum, so none is run; write the one they are about above them
            src/open.kit:1:4: error PM1010: this claims block never closes, so its claims are not run: line 3 does not start as this one does, with '// '; close it under its first line
            10 claims in 3 files: 4 passed, 1 failed, 5 refused

            """), (exit, _tool.Out));
    }

    [Fact]
    public async Task A_comments_claims_run_the_overload_under_it()
    {
        _ = _tool.Write("a.kit", """
            /** @example
             * 7 -- wide() --> "int"
             */
            static wide(int x) {}

            /** @example
             * 7 -- wide() --> "long"
             */
            static wide(
                final long x) {}

            /** @example
             * 7 -- wide() --> "int"
             * "a" -- wide() --> "text"
             */
            static wide(const std::string& x) {}

            /** @example
             * 7 -- wide() --> "int"
             */
            static wide(short x) {}

            /** @example
             * 7 -- wide() --> "int"
             */
            class wide {}

            /** @example
             * Lab.wide(long)
             *     7 -- wide() --> "long"
             */
            static wide(short x) {}
            """);

        var exit = await Run("a.kit");

        const string All = "Lab.wide(x: int) -> string or Lab.wide(x: long) -> string or Lab.wide(x: std::string) -> string";
        Assert.Equal((1, $"""
            a.kit:13:4: error PM1005: (7) does not fit Lab.wide(x: std::string) -> string: 'x' is std::string, not 7
            a.kit:19:4: error PM1012: these claims are on wide(short), which is none of {All}; write the one they call above them, such as Lab.wide(int)
            a.kit:24:4: error PM1006: (7) fits more than one overload of Lab.wide: {All}; name the one the block documents, such as Lab.wide(int)
            7 claims in 1 file: 4 passed, 0 failed, 3 refused

            """), (exit, _tool.Out));
    }

    [Fact]
    public async Task A_block_that_shows_claims_failing_is_held_to_it()
    {
        _ = _tool.Write("a.md", """
            ```claims fails
            Kit.add
                2, 3 -- add() --> 5
                2, 3 -- add() --> 6
                2 -- add() --> 2
            ```

            ```claims fails
            ```

            ```claims refuses PM1005 PM1004
            Kit.add
                2 -- add() --> 2
                2, 3 -- add() --> 5
                2, 3 -- add() --> 7
            ```
            """);

        Assert.Equal((1, """
            a.md:3:5: error PM1011: 2, 3 -- add() --> 5 holds, and its block says it fails
            a.md:5:5: error PM1005: (2) does not fit Kit.add(a: int, b: int) -> int: 'b' is missing
            a.md:8:1: error PM1011: this block has no claim, and says its claims fail
            a.md:11:1: error PM1011: this block says it refuses a claim with PM1004, and none is
            a.md:15:5: error PM0501: 2, 3 -- add() --> 7 does not hold: it gave 5
            8 claims in 1 file: 3 passed, 4 failed, 1 refused

            """), (await Run("a.md"), _tool.Out));
    }

    [Theory]
    [InlineData("1", 0, "1 claim in 1 file: 1 passed, 0 failed, 0 refused\n")]
    [InlineData("2", 1, "1 claim in 1 file: 1 passed, 0 failed, 0 refused; --minimum is 2\n")]
    [InlineData("0", 2, "")]
    [InlineData("two", 2, "")]
    public async Task Fewer_claims_than_the_minimum_exit_1(string minimum, int exit, string text)
    {
        _ = _tool.Write("a.claims", "Kit.add\n    2, 3 -- add() --> 5\n");

        Assert.Equal((exit, text), (await Run("a.claims", "--minimum", minimum), _tool.Out));
        Assert.Equal(exit == 2, _tool.Error.Contains($"--minimum is a number of claims from 1, not '{minimum}'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_source_file_of_another_language_is_a_usage_error()
    {
        _ = _tool.Write("a.py", "x = 1\n");

        Assert.Equal(2, await Run("a.py"));
        Assert.Contains("a.py is no .claims, .md, .kit file", _tool.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_backend_that_can_t_start_can_t_say_which_files_have_claims()
    {
        _ = _tool.Write("a.kit", "class A {}\n");

        Assert.Equal(1, await _tool.Run(["run", "a.kit", "--", "proofmark-no-such-backend"]));
        Assert.StartsWith("a.kit:1:1: error PM1001: the backend did not start: ", _tool.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_claims_at_all_exit_1()
    {
        _ = _tool.Write("a.claims", "# Nothing yet.\n");

        Assert.Equal((1, "0 claims in 1 file: 0 passed, 0 failed, 0 refused\n"), (await Run("a.claims"), _tool.Out));
    }

    [Fact]
    public async Task Json_gives_every_claim_s_result()
    {
        _ = _tool.Write("a.claims", "Kit.add\n    2, 3 -- add() --> 5\n    2, 3 -- add() --> 6\n    2 -- add() --> 2\n");

        var exit = await Run("a.claims", "--format", "json");
        var report = JsonElement.Parse(_tool.Out);

        Assert.Equal(1, exit);
        Assert.Equal([1, 1, 1], Counts.Select(name => report.GetProperty(name).GetInt32()));
        Assert.Equal(
            ["a.claims:2:5 Kit.add passed  2, 3 -- add() --> 5", "a.claims:3:5 Kit.add failed PM0501 2, 3 -- add() --> 6", "a.claims:4:5 Kit.add refused PM1005 2 -- add() --> 2"],
            report.GetProperty("claims").EnumerateArray().Select(static claim => $"{claim.GetProperty("file")}:{claim.GetProperty("line")}:{claim.GetProperty("column")} {claim.GetProperty("member")} {claim.GetProperty("outcome")} {claim.GetProperty("code")} {claim.GetProperty("claim")}"));
    }

    [Fact]
    public async Task What_the_code_prints_goes_to_the_error_stream()
    {
        _ = _tool.Write("a.claims", "Kit.shout\n    \"hi\" -- shout() --> \"HI\"\n");

        Assert.Equal(0, await Run("a.claims"));
        Assert.Equal("hi\nhi\n", _tool.Error);
    }

    [Fact]
    public async Task A_header_the_syntax_refuses_is_one_result_and_its_claims_do_not_run()
    {
        _ = _tool.Write("a.claims", "Kit..add\n    2, 3 -- add() --> 5\n");

        Assert.Equal(1, await Run("a.claims"));
        Assert.StartsWith("a.claims:1:1: error PM", _tool.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_past_the_timeout_fails_its_claim_alone()
    {
        _ = _tool.Write("a.claims", "Kit.sleep\n    600000 -- sleep() --> 1\n    1 -- sleep() --> 1\n");

        Assert.Equal(1, await Run("a.claims", "--timeout", "2.5"));
        Assert.Contains("PM1002: 600000 -- sleep() --> 1 does not hold: the backend stopped: it took more than 2.5 s", _tool.Out, StringComparison.Ordinal);
        Assert.Contains("1 passed, 1 failed, 0 refused", _tool.Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("name at least one path", "--", "x")]
    [InlineData("name the backend's command after --", "a.claims")]
    [InlineData("name the backend's command after --", "a.claims", "--")]
    [InlineData("--format is text or json, not 'xml'", "a.claims", "--format", "xml", "--timeout", "0", "--", "x")]
    [InlineData("--timeout is a number of seconds, not 'soon'", "a.claims", "--timeout", "soon", "--", "x")]
    [InlineData("--timeout is a number of seconds, not '0'", "a.claims", "--timeout", "0", "--", "x")]
    [InlineData("--timeout is a number of seconds, not '86401'", "a.claims", "--timeout", "86401", "--", "x")]
    [InlineData("--watch", "a.claims", "--watch", "--timeout", "0", "--", "x")]
    [InlineData("missing.claims", "missing.claims", "--", "x")]
    public async Task A_command_it_can_t_run_is_a_usage_error(string message, params string[] args)
    {
        _ = _tool.Write("a.claims", "Kit.add\n");

        Assert.Equal(2, await _tool.Run(["run", .. args]));
        Assert.Contains(message, _tool.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("conform")]
    public async Task Help_is_its_own_and_never_the_backend_s(string command)
    {
        Assert.Equal(0, await _tool.Run(command, "--help"));
        Assert.Equal(0, await _tool.Run("help", command));
        Assert.Equal(2, await _tool.Run(command, "missing.claims", "--", "x", "--help"));
        Assert.Equal(2, _tool.Out.Split($"proofmark {command} ").Length - 1 - (command == "run" ? 4 : 0));
    }

    [Fact]
    public async Task A_kit_backend_conforms()
    {
        Assert.Equal((0, "conforms: 77 claims hold and 28 are refused, as the kit says\n"), (await _tool.Run(["conform", "--timeout", "3", .. Backend]), _tool.Out));
    }

    [Fact]
    public async Task A_backend_that_gives_every_call_the_same_answer_does_not_conform()
    {
        using var tool = new ToolHarness();
        var context = tool.Context with { Backend = static (_, _) => new BackendConnection(new Yes()) };

        Assert.Equal(1, await Cli.Run(["conform", "--", "yes"], context, TestContext.Current.CancellationToken));
        Assert.Contains("holds.claims:", tool.Out, StringComparison.Ordinal);
        Assert.Contains("must hold: ", tool.Out, StringComparison.Ordinal);
        Assert.Contains("must be PM", tool.Out, StringComparison.Ordinal);
        Assert.Contains("    it passed\n", tool.Out, StringComparison.Ordinal);
        Assert.Contains("does not conform: ", tool.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_backend_that_can_t_start_is_said_once()
    {
        Assert.Equal(1, await _tool.Run("conform", "--", "proofmark-no-such-backend"));
        Assert.StartsWith("does not conform: the backend did not start: 'proofmark-no-such-backend' can't run", _tool.Out, StringComparison.Ordinal);
        _ = Assert.Single(_tool.Out.TrimEnd('\n').Split('\n'));
    }

    [Theory]
    [InlineData("'x.claims' is no option; the kit is built in", "x.claims", "--", "x")]
    [InlineData("name the backend's command after --")]
    [InlineData("--timeout is a number", "--timeout", "never", "--", "x")]
    public async Task Conform_takes_a_backend_and_nothing_else(string message, params string[] args)
    {
        Assert.Equal(2, await _tool.Run(["conform", .. args]));
        Assert.Contains(message, _tool.Error, StringComparison.Ordinal);
    }

    private Task<int> Run(params string[] args) => _tool.Run(["run", .. args, .. Backend]);

    /// <summary>A backend with every member, each giving 5 whatever it is called with.</summary>
    private sealed class Yes : IBackendChannel
    {
        private string _next = "";

        public void Begin()
        {
        }

        public void Send(string line) => _next = "\u001e" + (line.Contains("\"hello\"", StringComparison.Ordinal) ? """{"hello":{"protocol":1,"language":"Yes"}}"""
            : line.Contains("\"bind\"", StringComparison.Ordinal) ? """{"bound":[{"parameters":[{"name":"rest","variadic":true}]}]}"""
            : """{"value":{"int":"5"}}""");

        public string? Receive() => _next;

        public string Ending() => "never ends";

        public void Print(string text)
        {
        }

        public void Dispose()
        {
        }
    }
}
