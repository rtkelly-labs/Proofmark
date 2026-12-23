using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json.Nodes;
using CsCheck;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Optimising;
using Proofmark.Tool.Processes;
using Xunit;

namespace Proofmark.Tool.Tests.Optimising;

/// <summary>
/// <c>proofmark optimise</c>: what a compiled test binds, read from its IL and PDB; the trial builds that give it without
/// touching the project; and the command, which keeps a rewrite only where the line binds the same.
/// </summary>
public sealed class Optimise
{
    private const string Claims = """
        using Lib.Text

        M:Lib.Calc.Add(System.Int32,System.Int32)
            Calc.Add(1, 2) --> 3
            Lib.Calc.Add(1, 2) --> 3
            1 + 2 --> 3
            Lib.Text --> 1

        M:Lib.Calc.Parse(System.String)
            Calc.Parse("x") --> throws Lib.Text.BadInput

        """;

    private const string Rewritten = """
        using Lib.Text

        M:Lib.Calc.Add(System.Int32,System.Int32)
            Add(1, 2) --> 3
            Add(1, 2) --> 3
            1 + 2 --> 3
            Lib.Text --> 1

        M:Lib.Calc.Parse(System.String)
            Parse("x") --> throws BadInput

        """;

    private const string Listed = """
        lib.claims:4: R2 drops 'Calc.'{0}
        lib.claims:5: R2 drops 'Lib.Calc.'{1}
        lib.claims:10: R2 drops 'Calc.', R1 drops 'Lib.Text.'{2}
        {3}

        """;

    // ── What a compiled test binds ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Each_claim_line_binds_what_its_instructions_name_lambdas_and_state_machine_included()
    {
        using var fixture = Fixture.Compile();
        var facts = AssemblyFacts.Read(fixture.Assembly);
        IReadOnlyList<string> At(int line) => facts[(fixture.Claims, line)];

        Assert.Equal(["ldc 1", "Calc::Twice(System.Int32):System.Int32", "System.Func`1<System.Int32>::.ctor(System.Object, System.IntPtr):System.Void"], At(1));
        Assert.Equal(["ldc 1", "Calc::Twice(System.Int64):System.Int64"], At(2));
        Assert.Contains("System.Type::GetTypeFromHandle(System.RuntimeTypeHandle):System.Type", At(3));
        Assert.Contains("System.String", At(3));
        Assert.Contains("System.Environment+SpecialFolder", At(4));
        Assert.Contains("System.Collections.Generic.List`1<System.Int32>::.ctor():System.Void", At(5));
        Assert.Contains("System.Collections.Generic.List`1<System.Int32>::Add(!0):System.Void", At(5));
        Assert.Equal(["System.Array::Empty`1():!!0[]<System.Int32>"], At(6));
        Assert.Equal(["ldc 2", "ldc 3", "System.Int32[,]::.ctor(System.Int32, System.Int32):System.Void"], At(7));
        Assert.Equal(["ldstr \"1\"", "System.Int32::TryParse(System.String, System.Int32&):System.Boolean"], At(8));
        Assert.Equal(["System.String::Empty:System.String"], At(9));
        Assert.Equal(["Calc::Counter:System.Int32", "ldc 1", "Calc::Counter:System.Int32"], At(10));
        Assert.Equal(["Calc+Inner::.ctor():System.Void"], At(11));
        Assert.Equal(["ldc 1", "Calc::Counter:System.Int32", "ldc 2", "Calc::Counter:System.Int32", "ldc 3", "Calc::Counter:System.Int32", "ldc 4", "Calc::Counter:System.Int32"], At(13));
        Assert.Contains("System.Threading.Tasks.Task::Yield():System.Runtime.CompilerServices.YieldAwaitable", At(14));
        Assert.Contains("System.Collections.Generic.List`1<System.Int32>", At(16));
        Assert.Contains("Calc", At(16));

        // A const or an enum member compiles to its value, so the value is what the line binds, with what it loads.
        Assert.Equal(["ldc 5"], At(17));
        Assert.Contains("ldc 7", At(18));
        Assert.Contains("ldc 1.5f", At(18));
        Assert.Contains("ldc 2.5d", At(18));
        Assert.Contains("ldc -100", At(18));
        Assert.Contains("ldc 100000", At(18));
        Assert.Contains("ldc -1", At(18));
        Assert.Contains("ldstr \"a\"", At(18));
        Assert.Contains("System.Environment+SpecialFolder", At(18));
        Assert.Equal(["ldc 9000000000000L", "Calc::Twice(System.Int64):System.Int64", "ldnull"], At(19));

        // The local function and the primary constructor's captured field are compiler-made: only the 3 passed is left.
        Assert.Equal(["ldc 3"], At(12));
        Assert.False(facts.ContainsKey((fixture.Claims, 40)));

        // A hidden line credits nothing, and a line in another file is that file's.
        Assert.Equal(["ldc 10", "Calc::Counter:System.Int32"], facts[(fixture.Other, 15)]);
        Assert.DoesNotContain(facts.Values, static found => found.Any(static name => name.Contains('<', StringComparison.Ordinal) && !name.Contains('`', StringComparison.Ordinal)));
    }

    [Fact]
    public void A_type_a_signature_names_is_written_as_its_kind_shows_it()
    {
        using var fixture = Fixture.Compile();
        using var file = File.OpenRead(fixture.Assembly);
        using var pe = new PEReader(file);
        var metadata = pe.GetMetadataReader();
        var names = new AssemblyFacts.SignatureNames(metadata);
        var list = Enumerable.Range(1, metadata.GetTableRowCount(TableIndex.TypeSpec)).Select(MetadataTokens.TypeSpecificationHandle).First(spec => names.GetTypeFromSpecification(metadata, null, spec, 0).StartsWith("System.Collections.Generic.List", StringComparison.Ordinal));

        Assert.Equal("System.Collections.Generic.List`1<System.Int32>", names.GetTypeFromSpecification(metadata, null, list, 0));
        Assert.Equal("Int32*", names.GetPointerType("Int32"));
        Assert.Equal("Int32 pinned", names.GetPinnedType("Int32"));
        Assert.Equal("!1", names.GetGenericTypeParameter(null, 1));
        Assert.Equal("Int32 modreq(IsVolatile)", names.GetModifiedType("IsVolatile", "Int32", isRequired: true));
        Assert.Equal("Int32 modopt(IsConst)", names.GetModifiedType("IsConst", "Int32", isRequired: false));
        Assert.Equal(
            "delegate*`1(Int32):Void",
            names.GetFunctionPointerType(new MethodSignature<string>(default, "Void", 1, 1, ImmutableArray.Create("Int32"))));
    }

    // ── Trial builds ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_trial_builds_copies_of_the_claims_into_scratch_and_reads_their_lines_as_the_real_files()
    {
        using var tool = new ToolHarness();
        var project = tool.Write("Lib.Tests/Lib.Tests.csproj", "<Project />");
        var claims = tool.Write("Lib.Tests/claims/lib.claims", Claims);
        var shared = tool.Write("shared/more.claims", "M:Lib.Calc.Add(System.Int32,System.Int32)\n    1 --> 1\n");
        string? trial = null;
        var copies = new Dictionary<string, string>();
        var runner = new ScriptedRunner(arguments => arguments[0] == "msbuild"
            ? new ProcessResult(0, "warning: noise\n" + Evaluated("net10.0", "", claims, shared))
            : Build(arguments));
        ProcessResult Build(IReadOnlyList<string> arguments)
        {
            trial = Property(arguments, "ProofmarkTrialRoot");
            foreach (var copy in Directory.EnumerateFiles(Path.GetDirectoryName(Property(arguments, "CustomAfterMicrosoftCommonTargets"))!, "*.claims", SearchOption.AllDirectories))
            {
                copies[Path.GetRelativePath(trial, copy)] = File.ReadAllText(copy);
            }

            return new ProcessResult(0, $"{Path.Combine(trial, "claims", "lib.claims")}(4,5): warning PM0527: about [{project}::TargetFramework=net10.0]\n");
        }

        var read = new Dictionary<(string, int), IReadOnlyList<string>>();
        var source = new BuildBindingFacts(runner, "dotnet", assembly =>
        {
            Assert.EndsWith("Lib.Tests.dll", assembly, StringComparison.Ordinal);
            return new Dictionary<(string, int), IReadOnlyList<string>>
            {
                [(Path.Combine(trial!, "claims", "lib.claims"), 4)] = ["Lib.Calc::Add"],
                [(Path.Combine(trial!, "..", "shared", "more.claims"), 2)] = ["Int32"],
                [("/elsewhere/Generated.cs", 4)] = ["other"],
            };
        });

        var result = await source.Bind(new FactsRequest(project, "Release", null, ["A=1"], new Dictionary<string, string> { [claims] = Rewritten }), TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal([(claims, 4), (shared, 2)], result.Facts.Keys);
        Assert.Equal(["Lib.Calc::Add"], result.Facts[(claims, 4)]);
        Assert.Equal((claims, 4, "PM0527"), (result.Diagnostics.Single().File, result.Diagnostics.Single().Line, result.Diagnostics.Single().Code));
        Assert.Equal(Rewritten, copies[Path.Combine("claims", "lib.claims")]);
        Assert.Equal("M:Lib.Calc.Add(System.Int32,System.Int32)\n    1 --> 1\n", copies[Path.Combine("..", "shared", "more.claims")]);

        // The file above the project is copied as far below the trial root as it is above the project, all inside scratch.
        Assert.EndsWith($"{Path.DirectorySeparatorChar}_{Path.DirectorySeparatorChar}", trial, StringComparison.Ordinal);
        Assert.False(Directory.Exists(trial));
        var build = runner.Calls[1];
        Assert.Equal(["build", project, "-nologo", "-v:q", "-clp:NoSummary", "-m:2", "-f", "net10.0", "-c", "Release", "-p:A=1"], build[..11]);
        Assert.Contains("-p:DebugType=portable", build);
        Assert.Equal(["msbuild", project, "-nologo", "-getItem:ProofmarkClaimsFile", "-getProperty:TargetFramework", "-getProperty:TargetFrameworks", "-getProperty:TargetFileName", "-c", "Release", "-p:A=1"], runner.Calls[0]);
        Assert.Equal(Claims, await File.ReadAllTextAsync(claims, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("", "net10.0;net11.0", null, "net10.0")]
    [InlineData("", "net10.0;net11.0", "net11.0", "net11.0")]
    [InlineData("", "", null, null)]
    public async Task A_trial_builds_one_framework_the_project_s_first_unless_one_is_named(string one, string several, string? named, string? built)
    {
        using var tool = new ToolHarness();
        var project = tool.Write("Lib.Tests/Lib.Tests.csproj", "<Project />");
        var runner = new ScriptedRunner(arguments => arguments[0] == "msbuild"
            ? new ProcessResult(0, Evaluated(one, several))
            : new ProcessResult(0, ""));
        var source = new BuildBindingFacts(runner, "dotnet", static _ => new Dictionary<(string, int), IReadOnlyList<string>>());

        var result = await source.Bind(new FactsRequest(project, null, named, [], new Dictionary<string, string>()), TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(built, runner.Calls[1].SkipWhile(static argument => argument != "-f").Skip(1).FirstOrDefault());
    }

    [Theory]
    [InlineData(1, "MSBUILD : error MSB1009: Project file does not exist.", "evaluating the project failed (exit code 1): MSBUILD : error MSB1009: Project file does not exist.")]
    [InlineData(0, "no json here", "evaluating the project failed (exit code 0): no json here")]
    public async Task A_project_that_does_not_evaluate_gives_no_facts(int exit, string output, string message)
    {
        var runner = new ScriptedRunner(_ => new ProcessResult(exit, output));
        var source = new BuildBindingFacts(runner, "dotnet", static _ => throw new InvalidOperationException("never read"));

        var result = await source.Bind(new FactsRequest("/x/Lib.Tests.csproj", null, null, [], new Dictionary<string, string>()), TestContext.Current.CancellationToken);

        Assert.Equal((false, "BUILD", message), (result.Succeeded, result.Diagnostics.Single().Code, result.Diagnostics.Single().Message));
        Assert.Empty(result.Facts);
    }

    [Fact]
    public async Task A_trial_that_does_not_build_gives_its_errors_at_the_real_lines_or_its_last_words()
    {
        using var tool = new ToolHarness();
        var project = tool.Write("Lib.Tests/Lib.Tests.csproj", "<Project />");
        var claims = tool.Write("Lib.Tests/claims/lib.claims", Claims);
        var said = "";
        var runner = new ScriptedRunner(arguments => arguments[0] == "msbuild"
            ? new ProcessResult(0, Evaluated("net10.0", "", claims))
            : new ProcessResult(1, said.Replace("{trial}", Path.Combine(Property(arguments, "ProofmarkTrialRoot"), "claims", "lib.claims"), StringComparison.Ordinal)));
        var source = new BuildBindingFacts(runner, "dotnet", static _ => throw new InvalidOperationException("never read"));
        var request = new FactsRequest(project, null, null, [], new Dictionary<string, string>());

        said = "{trial}(5,5): error PM0524: 'Add' does not compile\n";
        var located = await source.Bind(request, TestContext.Current.CancellationToken);
        said = "Build FAILED.\n";
        var unlocated = await source.Bind(request, TestContext.Current.CancellationToken);

        Assert.Equal((false, claims, 5, "PM0524"), (located.Succeeded, located.Diagnostics.Single().File, located.Diagnostics.Single().Line, located.Diagnostics.Single().Code));
        Assert.Equal((false, "the build failed (exit code 1): Build FAILED."), (unlocated.Succeeded, unlocated.Diagnostics.Single().Message));
    }

    // ── The command ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Each_rewrite_that_binds_the_same_is_listed_and_the_files_are_untouched()
    {
        using var tool = Project(out var claims);
        tool.Facts.Answer = request => Bound(request, claims, Same);

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests"));

        Assert.Equal(Show(tool, claims, "", "", "", "3 lines bind the same when rewritten (--write applies them); 0 not rewritten"), tool.Out);
        Assert.Equal(Claims, await File.ReadAllTextAsync(claims, TestContext.Current.CancellationToken));
        Assert.Equal([[], [claims]], tool.Facts.Requests.Select(static request => request.Texts.Keys.ToArray()));
        Assert.Equal(Rewritten, tool.Facts.Requests[1].Texts[claims]);
        Assert.Equal(Path.Combine(tool.Root, "Lib.Tests", "Lib.Tests.csproj"), tool.Facts.Requests[0].Project);
    }

    [Fact]
    public async Task Write_applies_the_rewrites_and_keeps_the_byte_order_mark()
    {
        using var tool = Project(out var claims);
        await File.WriteAllBytesAsync(claims, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Claims)], TestContext.Current.CancellationToken);
        tool.Facts.Answer = request => Bound(request, claims, Same);

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests/claims/lib.claims", "--write", "-c", "Release", "-f", "net10.0", "-p:A=1", "--import", "Other"));

        Assert.Equal([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Rewritten)], await File.ReadAllBytesAsync(claims, TestContext.Current.CancellationToken));
        Assert.EndsWith("3 lines bind the same when rewritten, written; 0 not rewritten\n", tool.Out, StringComparison.Ordinal);
        Assert.Equal(("Release", "net10.0", "A=1"), (tool.Facts.Requests[0].Configuration, tool.Facts.Requests[0].Framework, tool.Facts.Requests[0].Properties.Single()));
    }

    [Fact]
    public async Task A_line_that_binds_differently_is_refused_and_the_rest_are_built_again_without_it()
    {
        using var tool = Project(out var claims);
        tool.Facts.Answer = request => Bound(request, claims, (line, text) => line == 5 && text.Contains("    Add", StringComparison.Ordinal) ? "another Add" : Same(line, text));

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests", "--write"));

        Assert.Equal(Show(tool, claims, "", ": refused: binds differently", "", "2 lines bind the same when rewritten, written; 1 not rewritten"), tool.Out);
        Assert.Equal(3, tool.Facts.Requests.Count);
        Assert.Equal(Rewritten.Replace("    Add(1, 2) --> 3\n    1 + 2", "    Lib.Calc.Add(1, 2) --> 3\n    1 + 2", StringComparison.Ordinal), await File.ReadAllTextAsync(claims, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_string_of_the_line_s_own_text_is_not_what_it_binds_but_a_constant_it_rebinds_is()
    {
        using var tool = Project(out var claims);
        var elsewhere = Path.Combine(tool.Root, "Lib.Tests", "Other.cs");
        tool.Facts.Answer = request =>
        {
            var bound = Bound(request, claims, Same);
            var lines = (request.Texts.GetValueOrDefault(claims) ?? File.ReadAllText(claims)).Split('\n');
            var facts = bound.Facts.ToDictionary(
                static pair => pair.Key,
                pair => (IReadOnlyList<string>)[.. pair.Value, $"ldstr \"{lines[pair.Key.Line - 1].Trim()}\"", "ldstr \"\"", "ldstr \"2\"", $"ldstr \"Test {lines[pair.Key.Line - 1].Trim()} at 1\""]);

            // Line 10's rewrite rebinds a const string: Lib.Text.BadInput's message, then another's.
            facts[(claims, 10)] = [.. facts[(claims, 10)], lines[9].Contains("Lib.Text.", StringComparison.Ordinal) ? "ldstr \"bad input\"" : "ldstr \"other input\""];
            facts[(elsewhere, 1)] = ["ldstr \"x\""];
            facts[(claims, 99)] = ["ldstr \"y\""];
            return bound with { Facts = facts };
        };

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests"));

        Assert.Equal(Show(tool, claims, "", "", ": refused: binds differently", "2 lines bind the same when rewritten (--write applies them); 1 not rewritten"), tool.Out);
    }

    // Claim lines that write their member and types qualified as far as they like, under the headers they claim on.
    private static readonly Gen<string> Qualified = Gen.Select(
        Gen.OneOf([.. new[] { "Lib.Calc.Add", "Lib.Calc.Parse", "Calc.Add" }.Select(Gen.Const)]),
        Gen.Select(
            Gen.OneOf([.. new[] { "", "Calc.", "Lib.Calc." }.Select(Gen.Const)]),
            Gen.OneOf([.. new[] { "Add(1, 2)", "Parse(\"x\")", "Twice(1)" }.Select(Gen.Const)]),
            Gen.OneOf([.. new[] { "3", "throws Lib.Text.BadInput", "throws BadInput", "Lib.Text.Max" }.Select(Gen.Const)]),
            static (qualifier, call, outcome) => $"    {qualifier}{call} --> {outcome}").Array[1, 4],
        static (header, lines) => $"{header}\n{string.Join("\n", lines)}\n").Array[1, 3].Select(static blocks => $"using Lib.Text\n\n{string.Join("\n", blocks)}");

    [Fact]
    public void Optimising_what_optimise_wrote_finds_nothing_more_to_drop() => Qualified.Sample(static text =>
    {
        using var tool = Project(out var claims);
        File.WriteAllText(claims, text);
        tool.Facts.Answer = request => Bound(request, claims, static (_, _) => "the same");

        Assert.Equal(0, tool.Run("optimise", "Lib.Tests", "--write").GetAwaiter().GetResult());
        var written = File.ReadAllText(claims);
        Assert.Equal(0, tool.Run("optimise", "Lib.Tests", "--no-build").GetAwaiter().GetResult());

        Assert.EndsWith("0 lines bind the same when rewritten; 0 not rewritten\n", tool.Out, StringComparison.Ordinal);
        Assert.Equal(written, File.ReadAllText(claims));
    }, iter: 40);

    [Fact]
    public async Task A_line_whose_rewrite_gives_an_error_is_refused_with_it()
    {
        using var tool = Project(out var claims);
        var error = new ToolDiagnostic(claims, 10, 5, ToolDiagnostic.Error, "PM0524", "'Parse' does not compile", Bound: true);
        tool.Facts.Answer = request => Bound(request, claims, Same, request.Texts.Count > 0 && request.Texts[claims].Contains("    Parse", StringComparison.Ordinal) ? [error] : []);

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests"));

        Assert.Equal(Show(tool, claims, "", "", ": refused, PM0524: 'Parse' does not compile", "2 lines bind the same when rewritten (--write applies them); 1 not rewritten"), tool.Out);
    }

    [Fact]
    public async Task A_line_no_test_binds_is_not_proven()
    {
        using var tool = Project(out var claims);
        tool.Facts.Answer = request => Bound(request, claims, Same, without: 4);

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests"));

        Assert.Equal(Show(tool, claims, ": not proven: no test binds this line", "", "", "2 lines bind the same when rewritten (--write applies them); 1 not rewritten"), tool.Out);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rewrites_that_change_what_another_line_binds_are_all_refused(bool lost)
    {
        using var tool = Project(out var claims);
        tool.Facts.Answer = request => Bound(request, claims, Same, without: (request.Texts.Count > 0) == lost ? 6 : 0);

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests"));

        const string Disturbed = ": refused: the file's rewrites change what another line binds";
        Assert.Equal(Show(tool, claims, Disturbed, Disturbed, Disturbed, "0 lines bind the same when rewritten; 3 not rewritten"), tool.Out);
    }

    [Fact]
    public async Task Rewrites_whose_build_fails_with_no_line_to_blame_are_all_refused()
    {
        using var tool = Project(out var claims);
        tool.Facts.Answer = request => request.Texts.Count == 0 ? Bound(request, claims, Same) : Bound(request, claims, Same) with { Succeeded = false };

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests"));

        const string Failed = ": the rewritten files do not build";
        Assert.Equal(Show(tool, claims, Failed, Failed, Failed, "0 lines bind the same when rewritten; 3 not rewritten"), tool.Out);
    }

    [Fact]
    public async Task A_project_that_does_not_build_proves_nothing_and_says_why()
    {
        using var tool = Project(out var claims);
        var error = new ToolDiagnostic(claims, 4, 5, ToolDiagnostic.Error, "PM0520", "no Add", Bound: true);
        var warning = error with { Severity = ToolDiagnostic.Warning, Code = "PM0527" };
        tool.Facts.Answer = _ => new FactsResult(false, [error, warning], new Dictionary<(string, int), IReadOnlyList<string>>());

        Assert.Equal(1, await tool.Run("optimise", "Lib.Tests"));

        const string NotBuilt = ": not proven: the project does not build";
        Assert.Equal("Lib.Tests/claims/lib.claims:4:5: error PM0520: no Add\n" + Show(tool, claims, NotBuilt, NotBuilt, NotBuilt, "0 lines bind the same when rewritten; 3 not rewritten"), tool.Out);
        _ = Assert.Single(tool.Facts.Requests);
    }

    [Fact]
    public async Task No_build_lists_the_rewrites_unproven_and_a_file_under_no_project_cannot_be_proven()
    {
        using var tool = Project(out var claims);
        _ = tool.Write("loose/one.claims", "M:Lib.Calc.Add(System.Int32,System.Int32)\n    Calc.Add(1, 2) --> 3\n");
        _ = tool.Write("Lib.Tests/claims/plain.claims", "M:Lib.Calc.Add(System.Int32,System.Int32)\n    1 + 2 --> 3\n");

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests", "--no-build"));
        Assert.Equal(0, await tool.Run("optimise", "loose", "Lib.Tests/claims/plain.claims"));

        const string Unproven = ": not proven (--no-build)";
        Assert.Equal(
            Show(tool, claims, Unproven, Unproven, Unproven, "0 lines bind the same when rewritten; 3 not rewritten")
            + "loose/one.claims:2: R2 drops 'Calc.': not proven: no project builds this file\n0 lines bind the same when rewritten; 1 not rewritten\n",
            tool.Out);
        Assert.Empty(tool.Facts.Requests);
    }

    [Fact]
    public async Task One_line_reads_in_the_singular()
    {
        using var tool = new ToolHarness();
        _ = tool.Write("Lib.Tests/Lib.Tests.csproj", "<Project />");
        var claims = tool.Write("Lib.Tests/claims/one.claims", "M:Lib.Calc.Add(System.Int32,System.Int32)\n    Calc.Add(1, 2) --> 3\n");
        tool.Facts.Answer = request => Bound(request, claims, Same);

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests", "--write"));

        Assert.Equal("Lib.Tests/claims/one.claims:2: R2 drops 'Calc.'\n1 line binds the same when rewritten, written; 0 not rewritten\n", tool.Out);
    }

    [Theory]
    [InlineData("--write --no-build x.claims", "--write needs the build that proves each rewrite: drop --no-build")]
    [InlineData("", "name at least one path")]
    [InlineData("x.claims --docs missing.xml", "missing.xml is no file")]
    [InlineData("missing.claims", "missing.claims is no file or directory")]
    public async Task A_usage_error_says_what_is_wrong_and_shows_the_help(string args, string error)
    {
        using var tool = new ToolHarness();
        _ = tool.Write("x.claims", "");

        Assert.Equal(2, await tool.Run(["optimise", .. args.Split(' ', StringSplitOptions.RemoveEmptyEntries)]));

        Assert.StartsWith($"proofmark: {error}\n", tool.Error, StringComparison.Ordinal);
        Assert.Contains("Needs a build", tool.Error, StringComparison.Ordinal);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────────────────────────

    private static ToolHarness Project(out string claims)
    {
        var tool = new ToolHarness();
        _ = tool.Write("Lib.Tests/Lib.Tests.csproj", "<Project />");
        _ = tool.Write("Lib.Tests/Registration.cs", "[assembly: ProofmarkNamespace(\"Lib\")]\n");
        claims = tool.Write("Lib.Tests/claims/lib.claims", Claims);
        return tool;
    }

    private static string Show(ToolHarness tool, string claims, string first, string second, string third, string summary) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, Listed.Replace("lib.claims", tool.Context.Show(claims), StringComparison.Ordinal), first, second, third, summary);

    // A claim line binds its text without the qualifiers the rewrites drop: what binding the same looks like.
    private static string Same(int line, string text) =>
        text.Replace("Lib.Text.", "", StringComparison.Ordinal).Replace("Lib.", "", StringComparison.Ordinal).Replace("Calc.", "", StringComparison.Ordinal).Trim();

    private static FactsResult Bound(FactsRequest request, string claims, Func<int, string, string> bind, IReadOnlyList<ToolDiagnostic>? diagnostics = null, int without = 0)
    {
        var text = request.Texts.GetValueOrDefault(claims) ?? File.ReadAllText(claims).TrimStart('\uFEFF');
        var facts = text.Split('\n')
            .Select(static (line, index) => (Line: index + 1, Text: line))
            .Where(found => found.Text.StartsWith("    ", StringComparison.Ordinal) && found.Line != without)
            .ToDictionary(found => (claims, found.Line), found => (IReadOnlyList<string>)[bind(found.Line, found.Text)]);
        return new FactsResult(true, diagnostics ?? [], facts);
    }

    private static string Evaluated(string one, string several, params string[] files) => new JsonObject
    {
        ["Properties"] = new JsonObject { ["TargetFramework"] = one, ["TargetFrameworks"] = several, ["TargetFileName"] = "Lib.Tests.dll" },
        ["Items"] = files.Length == 0 ? new JsonObject() : new JsonObject
        {
            ["ProofmarkClaimsFile"] = new JsonArray([.. files.Select(static file => (JsonNode)new JsonObject { ["FullPath"] = file })]),
        },
    }.ToJsonString();

    private static string Property(IReadOnlyList<string> arguments, string name) =>
        arguments.Single(argument => argument.StartsWith($"-p:{name}=", StringComparison.Ordinal))[$"-p:{name}=".Length..];

    /// <summary>A runner that answers each call with what its function makes of the arguments.</summary>
    private sealed class ScriptedRunner(Func<IReadOnlyList<string>, ProcessResult> answer) : IProcessRunner
    {
        public List<string[]> Calls { get; } = [];

        public Task<ProcessResult> Run(string program, IReadOnlyList<string> arguments, string directory, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
        {
            Calls.Add([.. arguments]);
            return Task.FromResult(answer(arguments));
        }
    }

    /// <summary>A small assembly compiled with its portable PDB, its methods' lines put in a .claims file by #line.</summary>
    private sealed class Fixture : IDisposable
    {
        private Fixture(string directory) => Directory_ = directory;

        private string Directory_ { get; }

        public string Assembly => Path.Combine(Directory_, "Fixture.dll");

        public string Claims => Path.Combine(Directory_, "lib.claims");

        public string Other => Path.Combine(Directory_, "other.cs");

        public static Fixture Compile()
        {
            var fixture = new Fixture(Path.Combine(Path.GetTempPath(), "proofmark-facts", Guid.NewGuid().ToString("N")));
            _ = Directory.CreateDirectory(fixture.Directory_);
            var source = $$"""
                using System;
                using System.Collections.Generic;
                using System.Threading.Tasks;

                public class Calc
                {
                    public static int Counter;
                    public const int Max = 7;
                    public static int Twice(int x) => x * 2;
                    public static long Twice(long x) => x * 2;
                    public class Inner { }
                }

                public class Holder(int x)
                {
                    public int X() =>
                #line 40 "{{fixture.Claims}}"
                        x;
                #line default
                }

                public static class Tests
                {
                    public static async Task Line_1()
                    {
                #line 1 "{{fixture.Claims}}"
                        Func<int> f = () => Calc.Twice(1);
                #line 2 "{{fixture.Claims}}"
                        var l = Calc.Twice(1L);
                #line 3 "{{fixture.Claims}}"
                        var t = typeof(string);
                #line 4 "{{fixture.Claims}}"
                        var e = typeof(Environment.SpecialFolder);
                #line 5 "{{fixture.Claims}}"
                        var list = new List<int> { 1 };
                #line 6 "{{fixture.Claims}}"
                        var empty = Array.Empty<int>();
                #line 7 "{{fixture.Claims}}"
                        var grid = new int[2, 3];
                #line 8 "{{fixture.Claims}}"
                        int.TryParse("1", out var parsed);
                #line 9 "{{fixture.Claims}}"
                        var s = string.Empty;
                #line 10 "{{fixture.Claims}}"
                        Calc.Counter++;
                #line 11 "{{fixture.Claims}}"
                        var inner = new Calc.Inner();
                #line 12 "{{fixture.Claims}}"
                        var id = Id(3);
                #line 13 "{{fixture.Claims}}"
                        switch (parsed) { case 0: Calc.Counter = 1; break; case 1: Calc.Counter = 2; break; case 2: Calc.Counter = 3; break; case 3: Calc.Counter = 4; break; }
                #line 14 "{{fixture.Claims}}"
                        await Task.Yield();
                #line 16 "{{fixture.Claims}}"
                        var g = typeof(List<int>) == typeof(Calc);
                #line 17 "{{fixture.Claims}}"
                        var captured = 5;
                        int Captured() => captured;
                        var c = Captured();
                #line 18 "{{fixture.Claims}}"
                        object[] k = [Calc.Max, Environment.SpecialFolder.Desktop, 3000000000L, 1.5f, 2.5d, null, (sbyte)-100, 100000, -1, "a"];
                #line 19 "{{fixture.Claims}}"
                        var big = Calc.Twice(9000000000000L); string? none = null;
                #line hidden
                        Calc.Counter = 9;
                #line 15 "{{fixture.Other}}"
                        Calc.Counter = 10;
                #line default
                        static T Id<T>(T v) => v;
                    }
                }
                """;
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(static path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create(
                "Fixture",
                [CSharpSyntaxTree.ParseText(source, path: Path.Combine(fixture.Directory_, "Fixture.cs"), encoding: Encoding.UTF8)],
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug));
            using var pe = File.Create(fixture.Assembly);
            using var pdb = File.Create(Path.ChangeExtension(fixture.Assembly, ".pdb"));
            var emitted = compilation.Emit(pe, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
            Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
            return fixture;
        }

        public void Dispose() => Directory.Delete(Directory_, recursive: true);
    }
}
