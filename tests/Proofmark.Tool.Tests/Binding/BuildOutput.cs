using Proofmark.Tool.Binding;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Processes;
using Xunit;

namespace Proofmark.Tool.Tests.Binding;

/// <summary>
/// Reading a build's diagnostics. The canonical MSBuild line is the contract between the build and <c>proofmark check</c>,
/// so it is read here from real output: testdata/*.txt are <c>dotnet build -v:q -clp:NoSummary</c> of a test project that
/// runs the packed generator over a <c>.claims</c> file and a referenced library's doc claims, on the .NET 10 SDK (a
/// net9.0;net10.0 library) and the .NET 11 SDK (net10.0;net11.0 throughout), with errors, with
/// <c>ProofmarkClaimSeverity=warning</c>, and with a warning the library makes an error. The fixture's folder is
/// <c>{root}</c>.
/// </summary>
public sealed class BuildOutput
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "fixture"));

    private static string Captured(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Binding", "testdata", name)).Replace("{root}", Root.Replace('\\', '/'), StringComparison.Ordinal);

    private static string At(string path) => Path.GetFullPath(Path.Combine(Root, path));

    public static TheoryData<string, string[]> Captures => new()
    {
        {
            "sdk11-claims.txt",
            [
                "Lib.Tests/claims/calc.claims:1:1 error PM0529 Lib.Tests",
                "Lib.Tests/claims/calc.claims:4:23 error PM0520 Lib.Tests",
                "Lib/Calc.cs:8:27 error PM0520 Lib.Tests",
            ]
        },
        {
            "sdk10-claims.txt",
            [
                "Lib.Tests/claims/calc.claims:1:1 error PM0529 Lib.Tests",
                "Lib.Tests/claims/calc.claims:4:23 error PM0520 Lib.Tests",
                "Lib/Calc.cs:8:27 error PM0520 Lib.Tests",
            ]
        },
        {
            "sdk11-warnings.txt",
            [
                "Lib.Tests/claims/calc.claims:4:23 warning PM0520 Lib.Tests",
                "Lib/Calc.cs:8:27 warning PM0520 Lib.Tests",
            ]
        },
        { "sdk11-warnaserror.txt", ["Lib/Calc.cs:12:10 error CS1030 Lib"] },
        { "sdk10-warnaserror.txt", ["Lib/Calc.cs:12:10 error CS1030 Lib"] },
    };

    [Theory]
    [MemberData(nameof(Captures))]
    public void Each_diagnostic_of_real_output_is_read_with_the_project_that_reported_it(string capture, string[] expected)
    {
        var read = MsBuildOutput.Read(Captured(capture));

        var distinct = read.Select(found =>
            $"{Path.GetRelativePath(Root, found.Diagnostic.File).Replace('\\', '/')}:{found.Diagnostic.Line}:{found.Diagnostic.Column} {found.Diagnostic.Severity} {found.Diagnostic.Code} {Path.GetFileNameWithoutExtension(found.Project)}")
            .Distinct(StringComparer.Ordinal);
        Assert.Equal(expected, distinct);
        Assert.All(read, static found => Assert.True(found.Diagnostic.Bound));
    }

    [Fact]
    public void The_message_is_read_whole_and_the_framework_is_dropped_from_the_project()
    {
        var (diagnostic, project) = MsBuildOutput.Read(Captured("sdk11-claims.txt"))[1];

        Assert.Equal("'Twice' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]", diagnostic.Message);
        Assert.Equal(At("Lib.Tests/Lib.Tests.csproj"), Path.GetFullPath(project!));
    }

    public static TheoryData<string, string, int, int, string?> Shapes => new()
    {
        { "MSBUILD : error MSB1009: Project file does not exist.", "MSBUILD", 0, 0, null },
        { "/p/x.csproj : error NU1101: Unable to find package Nope. [/p/x.csproj]", "/p/x.csproj", 0, 0, "/p/x.csproj" },
        { "/p/a.cs(3): warning CS0168: unused [/p/x.csproj]", "/p/a.cs", 3, 0, "/p/x.csproj" },
        { "/p/a.cs(3,4,3,9): info PM0535: hint", "/p/a.cs", 3, 4, null },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void A_line_may_lack_its_position_or_its_project(string line, string file, int at, int column, string? project)
    {
        var (diagnostic, owner) = Assert.Single(MsBuildOutput.Read(line + "\r\nBuild FAILED.\n"));

        Assert.Equal((file, at, column, project), (diagnostic.File, diagnostic.Line, diagnostic.Column, owner));
    }

    [Fact]
    public void A_relative_file_is_the_project_s()
    {
        var project = At("p/x.csproj");

        var (diagnostic, _) = Assert.Single(MsBuildOutput.Read($"claims/a.claims(2,5): error PM0520: m [{project}::TargetFramework=net10.0]"));

        Assert.Equal(At("p/claims/a.claims"), diagnostic.File);
    }

    private static readonly string Project = At("Lib.Tests/Lib.Tests.csproj");

    private static BindingRequest Request(string? configuration = null, string? framework = null, params string[] properties) =>
        new(Project, configuration, framework, properties);

    [Fact]
    public async Task A_build_that_reports_the_project_s_diagnostics_runs_once_and_keeps_its_claim_codes_and_errors()
    {
        var output = Captured("sdk11-claims.txt") + $"{At("Lib.Tests/x.cs")}(1,1): warning CS0168: unused [{Project}]\n";
        var runner = new FakeRunner(new ProcessResult(1, output));

        var result = await new BuildBindingSource(runner, "dotnet").Bind(Request("Release", "net11.0", "A=1", "B=2"), TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Equal(["PM0529", "PM0520", "PM0520"], result.Diagnostics.Select(static d => d.Code));
        var (program, arguments, directory) = Assert.Single(runner.Calls);
        Assert.Equal(("dotnet", Path.GetDirectoryName(Project)), (program, directory));
        Assert.Equal(["build", Project, "-nologo", "-v:q", "-clp:NoSummary", "-m:2", "-c", "Release", "-f", "net11.0", "-p:A=1", "-p:B=2"], arguments);
    }

    [Fact]
    public async Task A_build_that_compiled_nothing_rebuilds_the_project_alone_to_have_its_diagnostics_again()
    {
        var runner = new FakeRunner(new ProcessResult(0, "\n"), new ProcessResult(0, Captured("sdk11-warnings.txt")));

        var result = await new BuildBindingSource(runner, "dotnet").Bind(Request(), TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(["Lib.Tests/claims/calc.claims", "Lib/Calc.cs"], result.Diagnostics.Select(static d => Path.GetRelativePath(Root, d.File).Replace('\\', '/')));
        Assert.Equal(["build", Project, "-nologo", "-v:q", "-clp:NoSummary", "-m:2", "--no-restore", "--no-dependencies", "-t:Rebuild"], runner.Calls[1].Arguments);
    }

    [Fact]
    public async Task Only_the_project_s_own_diagnostics_show_its_build_compiled_it()
    {
        var others = $"MSBUILD : warning PM0001: no project\n{At("Lib/x.cs")}(1,1): warning PM0002: another project [{At("Lib/Lib.csproj")}]\n";
        var rebuilt = new FakeRunner(new ProcessResult(0, others), new ProcessResult(0, ""));
        var once = new FakeRunner(new ProcessResult(0, Captured("sdk11-warnings.txt")));

        _ = await new BuildBindingSource(rebuilt, "dotnet").Bind(Request(), TestContext.Current.CancellationToken);
        _ = await new BuildBindingSource(once, "dotnet").Bind(Request(), TestContext.Current.CancellationToken);

        Assert.Equal((2, 1), (rebuilt.Calls.Count, once.Calls.Count));
    }

    [Fact]
    public async Task A_referenced_project_s_error_is_kept_and_the_project_is_not_rebuilt_after_a_failure()
    {
        var runner = new FakeRunner(new ProcessResult(1, Captured("sdk10-warnaserror.txt")));

        var result = await new BuildBindingSource(runner, "dotnet").Bind(Request(), TestContext.Current.CancellationToken);

        Assert.Equal(("CS1030", 1), (Assert.Single(result.Diagnostics).Code, runner.Calls.Count));
    }

    [Fact]
    public async Task A_failure_with_no_error_line_is_one_BUILD_error_with_the_output_s_last_lines()
    {
        var runner = new FakeRunner(new ProcessResult(3, "one\ntwo\n\nthree\nfour\nfive\nsix\n"));

        var result = await new BuildBindingSource(runner, "dotnet").Bind(Request(), TestContext.Current.CancellationToken);

        var failure = Assert.Single(result.Diagnostics);
        Assert.Equal(new ToolDiagnostic(Project, 0, 0, "error", "BUILD", "the build failed (exit code 3): two / three / four / five / six", Bound: true), failure);
    }

    [Fact]
    public async Task The_runner_runs_a_real_process_and_gives_its_exit_code_and_output()
    {
        IProcessRunner runner = new ProcessRunner();

        var result = await runner.Run(DotNet.Host(), ["--version"], AppContext.BaseDirectory, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Matches(@"^\d+\.\d+\.\d+", result.Output);
    }

    [Fact]
    public async Task The_runner_adds_to_the_environment_the_process_inherits()
    {
        // The host traces to standard error when DOTNET_HOST_TRACE is set, and the runner interleaves both streams.
        var result = await new ProcessRunner().Run(DotNet.Host(), ["--version"], AppContext.BaseDirectory, new Dictionary<string, string>(StringComparer.Ordinal) { ["DOTNET_HOST_TRACE"] = "1" }, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Tracing enabled", result.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "dotnet")]
    [InlineData(" ", "dotnet")]
    [InlineData("/usr/share/dotnet/dotnet", "/usr/share/dotnet/dotnet")]
    public void The_host_is_the_one_the_SDK_names(string? named, string host) => Assert.Equal(host, DotNet.Host(named));
}
