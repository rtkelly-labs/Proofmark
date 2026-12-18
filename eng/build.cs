#:sdk Cake.Sdk@7.0.0
#:property TargetFramework=net10.0
#:property TreatWarningsAsErrors=false
#:package NuGet.Versioning@7.9.0

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NuGet.Versioning;

// Analyze, format, tests and the coverage ratchet run in foundations' reusable dotnet-ci.yml (see AGENTS.md). This
// script keeps what it does not cover: the NativeAOT smoke check, packing, the suites against the packed package,
// and the release targets.
var target = Argument("target", "TestPacked");
var configuration = Argument("configuration", "Release");
var isCi = Argument("ci", false);
var runId = EnvironmentVariable("GITHUB_RUN_ID") ?? "local";
var runAttempt = EnvironmentVariable("GITHUB_RUN_ATTEMPT") ?? "1";
var tempRoot = EnvironmentVariable("RUNNER_TEMP") ?? System.IO.Path.GetFullPath(System.IO.Path.Combine("temp", "proofmark-build"));
var artifactsDir = Argument("artifacts", "artifacts");
var aotOutput = Argument("aot-output", "artifacts/aot-smoke");

const string Solution = "Proofmark.slnx";
// The suites TestPacked runs against the packed packages: tests/Directory.Build.* swaps each src project they reference
// for its package. Proofmark.Claims reads the spec forms through Proofmark.Cel's internals, so the two are tested packed together;
// Proofmark.Hosting's suite runs on the Hosting package, which references no other (and on Cel, which every suite takes).
var packedSuites = new[]
{
    "tests/Proofmark.Cel.Tests/Proofmark.Cel.Tests.csproj",
    "tests/Proofmark.Claims.Tests/Proofmark.Claims.Tests.csproj",
    "tests/Proofmark.Hosting.Tests/Proofmark.Hosting.Tests.csproj",
};
const string AotSmokeProject = "tests/Proofmark.AotSmoke/Proofmark.AotSmoke.csproj";
var targetFrameworks = new[] { "net10.0", "net11.0" };

void RunDotNet(string args)
{
    var exit = StartProcess("dotnet", new ProcessSettings { Arguments = args });
    if (exit != 0)
    {
        throw new InvalidOperationException($"dotnet {args} failed with exit code {exit}");
    }
}

// Every package in .github/release-packages.json, by key, with its project; a release run packs only the planned ones.
IReadOnlyList<(string Key, string PackageId, string Project)> Packages(bool planned)
{
    var manifest = ReadReleaseManifest();
    var keys = planned && Environment.GetEnvironmentVariable("PLAN_JSON") is { Length: > 0 }
        ? ReadReleasePlan().Select(p => p.Key)
        : manifest.Keys;
    return [.. keys.Select(k => (k, manifest[k].PackageId, $"src/{k}/{k}.csproj"))];
}

string WritePackedNuGetConfig(string configPath, string sourceDir, IEnumerable<string> packageIds)
{
    var patterns = string.Concat(packageIds.Select(id => $"\n          <package pattern=\"{id}\" />"));
    var fullSource = System.IO.Path.GetFullPath(sourceDir);
    var escapedSource = System.Security.SecurityElement.Escape(fullSource) ?? fullSource;
    var xml = $"""
        <?xml version="1.0" encoding="utf-8"?>
        <configuration>
          <packageSources>
            <clear />
            <add key="packed" value="{escapedSource}" />
            <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
          </packageSources>
          <packageSourceMapping>
            <packageSource key="packed">{patterns}
            </packageSource>
            <packageSource key="nuget.org">
              <package pattern="*" />
            </packageSource>
          </packageSourceMapping>
        </configuration>
        """;
    EnsureDirectoryExists(System.IO.Path.GetDirectoryName(configPath)!);
    System.IO.File.WriteAllText(configPath, xml);
    return configPath;
}

void RunAotSmoke(string outputDir)
{
    var exe = System.IO.Path.Combine(
        outputDir,
        OperatingSystem.IsWindows() ? "Proofmark.AotSmoke.exe" : "Proofmark.AotSmoke");
    var exit = StartProcess(exe, new ProcessSettings());
    if (exit != 0)
    {
        throw new InvalidOperationException($"{exe} failed with exit code {exit}");
    }
}

// Directory.Build.props imports files Paket restores, so Paket runs before MSBuild evaluates any project.
Task("Restore")
    .Does(() =>
    {
        RunDotNet("tool restore");
        RunDotNet("paket restore");
        RunDotNet($"restore {Solution}");
    });

Task("Build")
    .IsDependentOn("Restore")
    .Does(() =>
    {
        var ciProp = isCi ? " -p:ContinuousIntegrationBuild=true" : "";
        foreach (var package in Packages(planned: false))
        {
            RunDotNet($"build {package.Project} --configuration {configuration} -m:2 --no-restore{ciProp}");
        }
    });

Task("AotSmoke")
    .IsDependentOn("Build")
    .Does(() =>
    {
        var ciProp = isCi ? " -p:ContinuousIntegrationBuild=true" : "";
        foreach (var tfm in targetFrameworks)
        {
            var outputDir = System.IO.Path.Combine(aotOutput, tfm);
            RunDotNet($"publish {AotSmokeProject} --configuration {configuration} -m:2 -f {tfm} -o \"{outputDir}\"{ciProp}");
            RunAotSmoke(outputDir);
        }
    });

Task("Pack")
    .IsDependentOn("Build")
    .Does(() =>
    {
        // artifacts/<key>/ per package, the layout ReleaseCheckArtifacts requires.
        var ciProp = isCi ? " -p:ContinuousIntegrationBuild=true" : "";
        foreach (var package in Packages(planned: true))
        {
            var output = System.IO.Path.Combine(artifactsDir, package.Key);
            EnsureDirectoryExists(output);
            RunDotNet($"pack {package.Project} --configuration {configuration} -m:2 --no-build{ciProp} -o \"{output}\"");
        }
    });

Task("TestPacked")
    .IsDependentOn("Pack")
    .Does(() =>
    {
        var suffix = $"ci.{runId}.{runAttempt}";
        var version = $"0.0.0-{suffix}";
        var rid = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
        var packedRoot = System.IO.Path.Combine(tempRoot, "packed");
        var sourceDir = System.IO.Path.Combine(packedRoot, "source");
        var packagesDir = System.IO.Path.Combine(packedRoot, "packages");
        CleanDirectory(packedRoot);
        EnsureDirectoryExists(sourceDir);

        var ciProp = isCi ? " -p:ContinuousIntegrationBuild=true" : "";
        var packages = Packages(planned: false);
        foreach (var package in packages)
        {
            RunDotNet($"pack {package.Project} --configuration {configuration} -m:2 --no-build{ciProp} -p:VersionSuffix={suffix} -o \"{sourceDir}\"");
        }

        var config = WritePackedNuGetConfig(System.IO.Path.Combine(packedRoot, "nuget.config"), sourceDir, packages.Select(p => p.PackageId));
        var props = $"-p:UsePackedPackage=true -p:ProofmarkPackageVersion={version}";

        foreach (var suite in packedSuites)
        {
            RunDotNet($"restore {suite} --configfile \"{config}\" --packages \"{packagesDir}\" {props}");
            RunDotNet($"build {suite} --configuration {configuration} -m:2 --no-restore {props}");
            foreach (var tfm in targetFrameworks)
            {
                RunDotNet($"run --project {suite} --configuration {configuration} --no-build -f {tfm} {props}");
            }
        }

        RunDotNet($"restore {AotSmokeProject} --configfile \"{config}\" --packages \"{packagesDir}\" -r {rid} {props}");
        foreach (var tfm in targetFrameworks)
        {
            var outputDir = System.IO.Path.Combine(packedRoot, "aot-smoke", tfm);
            RunDotNet($"publish {AotSmokeProject} --configuration {configuration} -m:2 --no-restore -f {tfm} -r {rid} -o \"{outputDir}\" {props}{ciProp}");
            RunAotSmoke(outputDir);
        }
    });

Task("Default")
    .IsDependentOn("TestPacked");

// The walking skeleton (Spec/Evidence.md, rung 5): Proofmark as a user installs it. tests/Skeleton holds a library with a
// doc claim (multi-targeted, as most libraries are) and its test project, which installs the freshly packed
// Proofmark.Testing and opts the library in with <ProofmarkDocProject>. It is copied out of the repository and run three ways, asserting the code, file and line of
// each outcome (never the arrow glyph, which the notation may change): the claim as written passes; the claim altered
// fails its test with PM0501 at the library's doc line; a claim that can't bind fails the build with a PM code at its
// line and no CS diagnostic. A generator that throws (CS8785) is a build error there, not a warning that drops every test.
// Then Lib is packed too, and Lib.Claims.Tests, which installs it as a package it does not own, runs its claims/calc.claims
// (<ProofmarkClaimsFile>) the same three ways: an unresolved header is PM0523 at the .claims line.
Task("Skeleton")
    .IsDependentOn("Restore")
    .Does(() =>
    {
        var suffix = $"skeleton.{runId}.{runAttempt}";
        var version = $"0.0.0-{suffix}";
        var root = System.IO.Path.Combine(tempRoot, "skeleton");
        var sourceDir = System.IO.Path.Combine(root, "source");
        var work = System.IO.Path.Combine(root, "work");
        CleanDirectory(root);
        EnsureDirectoryExists(sourceDir);
        var ciProp = isCi ? " -p:ContinuousIntegrationBuild=true" : "";
        RunDotNet($"pack src/Proofmark.Testing/Proofmark.Testing.csproj --configuration {configuration} -m:2{ciProp} -p:VersionSuffix={suffix} -o \"{sourceDir}\"");
        CopyDirectory("tests/Skeleton", work);
        WritePackedNuGetConfig(System.IO.Path.Combine(work, "nuget.config"), sourceDir, ["Proofmark.Testing"]);
        var packages = System.IO.Path.Combine(root, "packages");
        var tests = System.IO.Path.Combine(work, "Lib.Tests", "Lib.Tests.csproj");
        var calc = System.IO.Path.Combine(work, "Lib", "Calc.cs");
        var claim = System.IO.File.ReadAllText(calc);
        var props = $"-p:ProofmarkPackageVersion={version} -p:RestorePackagesPath=\"{packages}\"";

        RunDotNet($"restore \"{tests}\" {props}");
        var (_, errors) = Capture($"msbuild \"{tests}\" {props} -getProperty:WarningsAsErrors");
        Require(errors.Split(';', '\n').Any(static code => code.Trim() == "CS8785"), "the package makes a generator throw (CS8785) a build error", errors);

        var (passed, passOutput) = Capture($"test --project \"{tests}\" {props}");
        Require(passed == 0 && passOutput.Contains("succeeded: 1", StringComparison.Ordinal), "the claim as written passes, as its one test", passOutput);

        System.IO.File.WriteAllText(calc, claim.Replace(" 5\n", " 6\n", StringComparison.Ordinal));
        var (failed, failOutput) = Capture($"test --project \"{tests}\" {props}");
        Require(failed != 0 && failOutput.Contains("PM0501", StringComparison.Ordinal)
            && System.Text.RegularExpressions.Regex.IsMatch(failOutput, @"Lib[/\\]Calc\.cs:(line )?8\b"),
            "the altered claim fails with PM0501 at Lib/Calc.cs:8", failOutput);

        System.IO.File.WriteAllText(calc, claim.Replace(" 5\n", " Sum(5)\n", StringComparison.Ordinal));
        var (broken, buildOutput) = Capture($"build \"{tests}\" {props}");
        Require(broken != 0 && System.Text.RegularExpressions.Regex.IsMatch(buildOutput, @"Lib[/\\]Calc\.cs\(8,\d+\): error PM0520") 
            && !System.Text.RegularExpressions.Regex.IsMatch(buildOutput, @"\b(error|warning) CS\d{4}"),
            "the unbindable claim fails the build with PM0520 at Calc.cs(8,…) and no CS diagnostic", buildOutput);

        // <ProofmarkClaimSeverity>warning</ProofmarkClaimSeverity>: the same claim is a warning at its line, kept a warning under
        // the project's TreatWarningsAsErrors, and the build succeeds.
        var (lenient, lenientOutput) = Capture($"build \"{tests}\" {props} -p:ProofmarkClaimSeverity=warning");
        Require(lenient == 0 && System.Text.RegularExpressions.Regex.IsMatch(lenientOutput, @"Lib[/\\]Calc\.cs\(8,\d+\): warning PM0520")
            && !System.Text.RegularExpressions.Regex.IsMatch(lenientOutput, @"\berror\b|\bwarning CS\d{4}"),
            "with ProofmarkClaimSeverity=warning the unbindable claim is warning PM0520 at Calc.cs(8,…) and the build succeeds", lenientOutput);
        Information("Walking skeleton: the claim passes, the altered claim fails with PM0501 at its line, the unbindable claim is PM0520 at its line, a warning with ProofmarkClaimSeverity=warning.");

        // Central package management (docs/02-getting-started.md): tests/SkeletonCpm laid over a fresh copy gives a
        // Directory.Packages.props and a test project whose PackageReferences carry no version, and the claim passes.
        var cpm = System.IO.Path.Combine(root, "cpm");
        CopyDirectory("tests/Skeleton", cpm);
        CopyDirectory("tests/SkeletonCpm", cpm);
        WritePackedNuGetConfig(System.IO.Path.Combine(cpm, "nuget.config"), sourceDir, ["Proofmark.Testing"]);
        var cpmTests = System.IO.Path.Combine(cpm, "Lib.Tests", "Lib.Tests.csproj");
        RunDotNet($"restore \"{cpmTests}\" {props}");
        var (_, central) = Capture($"msbuild \"{cpmTests}\" {props} -getProperty:ManagePackageVersionsCentrally");
        Require(central.Trim() == "true", "the CPM variant manages its package versions centrally", central);
        var (cpmPassed, cpmOutput) = Capture($"test --project \"{cpmTests}\" {props}");
        Require(cpmPassed == 0 && cpmOutput.Contains("succeeded: 1", StringComparison.Ordinal), "under central package management the claim passes, as its one test", cpmOutput);
        Information("Walking skeleton: under central package management the claim passes.");

        // The same three ways for a library the test project installs as a package and does not own: its claims are in
        // a .claims file (<ProofmarkClaimsFile>), and an unresolved member is PM0523 at the file's header line.
        System.IO.File.WriteAllText(calc, claim);
        RunDotNet($"pack \"{System.IO.Path.Combine(work, "Lib", "Lib.csproj")}\" --configuration {configuration} -m:2 -p:Version={version} -o \"{sourceDir}\"");
        WritePackedNuGetConfig(System.IO.Path.Combine(work, "nuget.config"), sourceDir, ["Proofmark.Testing", "Lib"]);
        var claimsTests = System.IO.Path.Combine(work, "Lib.Claims.Tests", "Lib.Claims.Tests.csproj");
        var claimsFile = System.IO.Path.Combine(work, "Lib.Claims.Tests", "claims", "calc.claims");
        var claims = System.IO.File.ReadAllText(claimsFile);
        var claimsProps = $"{props} -p:LibPackageVersion={version}";

        RunDotNet($"restore \"{claimsTests}\" {claimsProps}");
        var (claimsPassed, claimsPassOutput) = Capture($"test --project \"{claimsTests}\" {claimsProps}");
        Require(claimsPassed == 0 && claimsPassOutput.Contains("succeeded: 1", StringComparison.Ordinal), "the .claims file's claim passes against the packed Lib, as its one test", claimsPassOutput);

        System.IO.File.WriteAllText(claimsFile, claims.Replace(" 5\n", " 6\n", StringComparison.Ordinal));
        var (claimsFailed, claimsFailOutput) = Capture($"test --project \"{claimsTests}\" {claimsProps}");
        Require(claimsFailed != 0 && claimsFailOutput.Contains("PM0501", StringComparison.Ordinal)
            && System.Text.RegularExpressions.Regex.IsMatch(claimsFailOutput, @"claims[/\\]calc\.claims:(line )?3\b"),
            "the altered .claims claim fails with PM0501 at claims/calc.claims:3", claimsFailOutput);

        System.IO.File.WriteAllText(claimsFile, claims.Replace("M:Lib.Calc.Add(", "M:Lib.Calc.Ad(", StringComparison.Ordinal));
        var (unresolved, unresolvedOutput) = Capture($"build \"{claimsTests}\" {claimsProps}");
        Require(unresolved != 0 && System.Text.RegularExpressions.Regex.IsMatch(unresolvedOutput, @"claims[/\\]calc\.claims\(2,1\): error PM0523")
            && !System.Text.RegularExpressions.Regex.IsMatch(unresolvedOutput, @"\b(error|warning) CS\d{4}"),
            "the unresolved header fails the build with PM0523 at calc.claims(2,1) and no CS diagnostic", unresolvedOutput);
        Information("Claims-file skeleton: the claim passes against the packed Lib, the altered claim fails with PM0501 at its .claims line, the unresolved header is PM0523 at its line.");
    });

// Dogfood (Spec/Evidence.md, rung 8; Spec/Sweep/Dogfooding, L1): Proofmark.Cel's own doc claims, run as a user runs
// theirs. tests/Proofmark.DocTests installs the freshly packed Proofmark.Cel and Proofmark.Testing and opts
// src/Proofmark.Cel in with <ProofmarkDocProject>, so the claims come from the repository's sources and the code under
// test is the packed package. It is copied out of the repository, like the skeleton, and every claim must pass: the
// count is pinned, so a claim the generator stops reading fails here. Claim mutation runs in process
// (tests/Proofmark.Generator.Tests/Dogfood).
Task("DocTests")
    .IsDependentOn("Restore")
    .Does(() =>
    {
        const int Claims = 8;
        var suffix = $"doctests.{runId}.{runAttempt}";
        var version = $"0.0.0-{suffix}";
        var root = System.IO.Path.Combine(tempRoot, "doctests");
        var sourceDir = System.IO.Path.Combine(root, "source");
        var work = System.IO.Path.Combine(root, "work");
        CleanDirectory(root);
        EnsureDirectoryExists(sourceDir);
        var ciProp = isCi ? " -p:ContinuousIntegrationBuild=true" : "";
        string[] packages = ["Proofmark.Cel", "Proofmark.Testing"];
        foreach (var package in packages)
        {
            RunDotNet($"pack src/{package}/{package}.csproj --configuration {configuration} -m:2{ciProp} -p:VersionSuffix={suffix} -o \"{sourceDir}\"");
        }

        CopyDirectory("tests/Proofmark.DocTests", work);
        WritePackedNuGetConfig(System.IO.Path.Combine(work, "nuget.config"), sourceDir, packages);
        var tests = System.IO.Path.Combine(work, "Proofmark.DocTests.csproj");
        var cel = System.IO.Path.GetFullPath("src/Proofmark.Cel/Proofmark.Cel.csproj");
        var props = $"-p:ProofmarkPackageVersion={version} -p:ProofmarkCelProject=\"{cel}\" -p:RestorePackagesPath=\"{System.IO.Path.Combine(root, "packages")}\"";

        var (exit, output) = Capture($"test --project \"{tests}\" {props}");
        if (exit != 0 || !output.Contains($"succeeded: {Claims}", StringComparison.Ordinal) || !output.Contains("failed: 0", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"DocTests: expected Proofmark.Cel's {Claims} doc claims to pass.\n{output}");
        }

        Information($"DocTests: Proofmark.Cel's {Claims} doc claims pass against the packed packages.");
    });

// Samples (samples/README.md): small libraries whose doc claims run through the packed Proofmark.Testing, as a user's
// would. samples/Samples.Tests installs the freshly packed package and opts each sample in with <ProofmarkDocProject>;
// it is copied out of the repository, like the skeleton, and every claim must pass. The count comes from the samples'
// scoreboard (tests/Proofmark.Generator.Tests/Samples/samples.ladder.txt), so a passing claim that stops passing, or one
// the generator stops reading, fails here; claim mutation and the pending blocks are counted in process (SampleLadder).
Task("Samples")
    .IsDependentOn("Restore")
    .Does(() =>
    {
        var row = System.IO.File.ReadLines("tests/Proofmark.Generator.Tests/Samples/samples.ladder.txt")
            .Single(static line => line.StartsWith("… passing ", StringComparison.Ordinal));
        var claims = int.Parse(row["… passing".Length..].Trim(), CultureInfo.InvariantCulture);
        var suffix = $"samples.{runId}.{runAttempt}";
        var version = $"0.0.0-{suffix}";
        var root = System.IO.Path.Combine(tempRoot, "samples");
        var sourceDir = System.IO.Path.Combine(root, "source");
        var work = System.IO.Path.Combine(root, "work");
        CleanDirectory(root);
        EnsureDirectoryExists(sourceDir);
        var ciProp = isCi ? " -p:ContinuousIntegrationBuild=true" : "";
        RunDotNet($"pack src/Proofmark.Testing/Proofmark.Testing.csproj --configuration {configuration} -m:2{ciProp} -p:VersionSuffix={suffix} -o \"{sourceDir}\"");
        CopyDirectory("samples", work);
        WritePackedNuGetConfig(System.IO.Path.Combine(work, "nuget.config"), sourceDir, ["Proofmark.Testing"]);
        var tests = System.IO.Path.Combine(work, "Samples.Tests", "Samples.Tests.csproj");
        var props = $"-p:ProofmarkPackageVersion={version} -p:RestorePackagesPath=\"{System.IO.Path.Combine(root, "packages")}\"";

        var (exit, output) = Capture($"test --project \"{tests}\" {props}");
        if (exit != 0 || !output.Contains($"succeeded: {claims}", StringComparison.Ordinal) || !output.Contains("failed: 0", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Samples: expected the samples' {claims} passing claims to pass.\n{output}");
        }

        Information($"Samples: the samples' {claims} claims pass against the packed Proofmark.Testing.");
    });

(int Exit, string Output) Capture(string args)
{
    var exit = StartProcess("dotnet", new ProcessSettings { Arguments = args, RedirectStandardOutput = true, RedirectStandardError = true }, out var stdout, out var stderr);
    var output = string.Join("\n", stdout.Concat(stderr));
    Information(output);
    return (exit, output);
}

void Require(bool holds, string what, string output)
{
    if (!holds)
    {
        throw new InvalidOperationException($"Walking skeleton: expected {what}.\n{output}");
    }
}

// Culture reruns: every suite again under each culture (xUnit's --culture, for the whole run), named in
// PROOFMARK_TEST_CULTURE so each suite's CultureCheck proves the culture took effect. tr-TR breaks casing ('i' ──▶ 'İ'),
// de-DE number printing (1,5), so a culture-sensitive message or printer fails here.
//   dotnet run eng/build.cs -- --target=Cultures [--cultures=tr-TR,de-DE]
Task("Cultures")
    .IsDependentOn("Restore")
    .Does(() =>
    {
        var cultures = Argument("cultures", "tr-TR,de-DE").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var suites = new[]
        {
            "tests/Proofmark.Cel.Tests/Proofmark.Cel.Tests.csproj",
            "tests/Proofmark.Claims.Tests/Proofmark.Claims.Tests.csproj",
            "tests/Proofmark.Generator.Tests/Proofmark.Generator.Tests.csproj",
            "tests/Proofmark.Hosting.Tests/Proofmark.Hosting.Tests.csproj",
            "tests/Proofmark.Regression.Tests/Proofmark.Regression.Tests.csproj",
        };
        var ciProp = isCi ? " -p:ContinuousIntegrationBuild=true" : "";
        foreach (var suite in suites)
        {
            RunDotNet($"build {suite} --configuration {configuration} -m:2 --no-restore -f net11.0{ciProp}");
            foreach (var culture in cultures)
            {
                // A report that names no test fails the run, so a culture rerun can't pass by running nothing.
                var args = $"test --project {suite} --configuration {configuration} --no-build -f net11.0 --culture {culture} "
                    + $"--minimum-expected-tests 1 --report-trx --report-trx-filename {System.IO.Path.GetFileNameWithoutExtension(suite)}.{culture}.trx";
                var exit = StartProcess("dotnet", new ProcessSettings
                {
                    Arguments = args,
                    EnvironmentVariables = new Dictionary<string, string> { ["PROOFMARK_TEST_CULTURE"] = culture },
                });
                if (exit != 0)
                {
                    throw new InvalidOperationException($"dotnet {args} failed with exit code {exit}");
                }
            }
        }
    });

// Benchmarks (benchmarks.yml): the BenchmarkDotNet suites, in-process. --smoke=true runs each benchmark once.
//   dotnet run eng/build.cs -- --target=Benchmarks --smoke=true --filter=*Generator*
Task("Benchmarks")
    .Does(() =>
    {
        RunDotNet("tool restore");
        RunDotNet("paket restore");
        var smoke = Argument("smoke", false) ? " --smoke" : "";
        var output = System.IO.Path.GetFullPath(System.IO.Path.Combine(artifactsDir, "benchmarks"));
        RunDotNet($"run --project benchmarks/Proofmark.Benchmarks/Proofmark.Benchmarks.csproj --configuration {configuration} -- "
            + $"--filter \"{Argument("filter", "*")}\" --artifacts \"{output}\"{smoke}");
    });

// BenchmarksCompare (benchmarks.yml, labelled pull requests): times the same benchmarks built from the base checkout
// and from this one, in one job, in --pairs pairs whose order alternates, and writes each benchmark's median head/base
// ratio to compare.md. A benchmark slower by more than --threshold in at least all but one pair is flagged with a
// warning, never a failure: timings on shared runners are advisory. Allocations and cache steps are the gates (the
// test suites), and every generator benchmark checks its own work in setup.
//   dotnet run eng/build.cs -- --target=BenchmarksCompare --base-dir=../base --compare-filter="*Macro* *CorpusBuild*"
Task("BenchmarksCompare")
    .Does(() =>
    {
        const string Project = "benchmarks/Proofmark.Benchmarks/Proofmark.Benchmarks.csproj";
        var output = System.IO.Path.GetFullPath(System.IO.Path.Combine(artifactsDir, "benchmarks", "compare"));
        var report = System.IO.Path.Combine(output, "compare.md");
        System.IO.Directory.CreateDirectory(output);
        var baseDir = System.IO.Path.GetFullPath(Argument<string>("base-dir"));
        if (!System.IO.File.Exists(System.IO.Path.Combine(baseDir, Project)))
        {
            System.IO.File.WriteAllText(report, "Base/head timing: the base has no benchmarks, so there is nothing to compare.\n");
            Information("::notice::the base has no benchmarks; nothing to compare");
            return;
        }

        var pairs = Argument("pairs", 5);
        var threshold = Argument("threshold", 0.15);
        var filter = string.Join(" ", Argument("compare-filter", "*").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(glob => $"\"{glob}\""));
        var sides = new[] { ("base", baseDir), ("head", System.IO.Path.GetFullPath(".")) };
        foreach (var (_, dir) in sides)
        {
            foreach (var step in new[] { "tool restore", "paket restore", $"build {Project} --configuration {configuration}" })
            {
                if (StartProcess("dotnet", new ProcessSettings { Arguments = step, WorkingDirectory = dir }) != 0)
                {
                    throw new InvalidOperationException($"dotnet {step} failed in {dir}");
                }
            }
        }

        // FullName -> side -> each pair's median, in nanoseconds.
        var medians = new Dictionary<string, Dictionary<string, List<double>>>(StringComparer.Ordinal);
        for (var pair = 0; pair < pairs; pair++)
        {
            foreach (var (side, dir) in pair % 2 == 0 ? sides : [sides[1], sides[0]])
            {
                var results = System.IO.Path.Combine(output, $"{side}-{pair}");
                RunDotNet($"run --project \"{dir}/{Project}\" --configuration {configuration} --no-build -- --filter {filter} --artifacts \"{results}\"");
                foreach (var file in System.IO.Directory.GetFiles(System.IO.Path.Combine(results, "results"), "*-report-full.json"))
                {
                    foreach (var benchmark in JsonNode.Parse(System.IO.File.ReadAllText(file))!["Benchmarks"]!.AsArray())
                    {
                        if (benchmark?["Statistics"]?["Median"]?.GetValue<double>() is { } median)
                        {
                            var name = benchmark["FullName"]!.GetValue<string>();
                            var bySide = medians.TryGetValue(name, out var found) ? found : medians[name] = new(StringComparer.Ordinal);
                            (bySide.TryGetValue(side, out var list) ? list : bySide[side] = []).Add(median);
                        }
                    }
                }
            }
        }

        var text = new StringBuilder()
            .Append($"### Base/head timing ({pairs} pairs, order alternating; advisory)\n\n")
            .Append($"A ratio over 1 is slower on head; flagged when more than {threshold:P0} slower in at least {pairs - 1} of {pairs} pairs.\n\n")
            .Append("| Benchmark | Median ratio | Slower pairs | |\n|---|---:|---:|---|\n");
        var flagged = 0;
        foreach (var (name, bySide) in medians.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            if (!bySide.TryGetValue("base", out var before) || !bySide.TryGetValue("head", out var after) || before.Count != after.Count)
            {
                text.Append(CultureInfo.InvariantCulture, $"| {name} | | | {(!bySide.ContainsKey("base") ? "head only" : !bySide.ContainsKey("head") ? "base only" : "a run failed")} |\n");
                continue;
            }

            var ratios = before.Zip(after, (b, h) => h / b).Order().ToList();
            var median = ratios[ratios.Count / 2];
            var slower = ratios.Count(r => r > 1 + threshold);
            var flag = slower >= Math.Max(1, ratios.Count - 1);
            flagged += flag ? 1 : 0;
            text.Append(CultureInfo.InvariantCulture, $"| {name} | {median:F2} | {slower} of {ratios.Count} | {(flag ? "flagged" : "")} |\n");
            if (flag)
            {
                Information($"::warning::{name} is {median:F2}x the base's time, slower by more than {threshold:P0} in {slower} of {ratios.Count} pairs");
            }
        }

        System.IO.File.WriteAllText(report, text.Append($"\n{flagged} flagged.\n").ToString());
        Information(text.ToString());
    });

// Parity: rewrites the raw Resultful snapshot from a local Resultful clone (read with git show, never changed). Then
// run the generator suites with PROOFMARK_UPDATE_PARITY=1 to re-pin the rewritten lines.
//   dotnet run eng/build.cs -- --target=ParitySnapshot --resultful=<path to the Resultful repo>
Task("ParitySnapshot")
    .Does(() => RunDotNet($"run eng/parity/snapshot.cs -- \"{Argument<string>("resultful")}\" {Argument("resultful-commit", "6d71010")}"));

// CoverageFrameworks: dotnet-ci measures the suites on net11.0 only. This runs them on another framework or against
// the netstandard2.0 builds (the polyfill paths, through tests/Directory.Build.targets), and holds that run alone to the
// coverage bar, so a gap on one target can't hide behind another's report.
//   dotnet run eng/build.cs -- --target=CoverageFrameworks --coverage-framework=net10.0
//   dotnet run eng/build.cs -- --target=CoverageFrameworks --coverage-framework=net11.0 --assets=netstandard2.0
Task("CoverageFrameworks")
    .IsDependentOn("Restore")
    .Does(() =>
    {
        var framework = Argument<string>("coverage-framework");
        var assets = Argument("assets", "");
        var netStandard = assets == "netstandard2.0";
        // Proofmark.Testing has no netstandard2.0 build; the netstandard2.0 run leaves it out.
        var assemblies = netStandard
            ? new[] { "Proofmark.Cel", "Proofmark.Claims", "Proofmark.Generator", "Proofmark.Hosting" }
            : new[] { "Proofmark.Cel", "Proofmark.Claims", "Proofmark.Generator", "Proofmark.Testing", "Proofmark.Hosting" };
        var suites = new[] { "Proofmark.Cel.Tests", "Proofmark.Claims.Tests", "Proofmark.Generator.Tests", "Proofmark.Hosting.Tests" };
        var results = System.IO.Path.GetFullPath(System.IO.Path.Combine(artifactsDir, "coverage", netStandard ? "netstandard2.0" : framework));
        CleanDirectory(results);
        // Real source paths, not CI's deterministic /_/ ones: coverlet maps /_/ back only for the source roots it saw
        // in the suite's own build, which leaves out the netstandard2.0 references, and the floor merges reports by path.
        var props = (netStandard ? " -p:ProofmarkAssets=netstandard2.0" : "") + " -p:ContinuousIntegrationBuild=false";
        var include = string.Join(" ", assemblies.Select(a => $"--coverlet-include [{a}]*"));
        foreach (var suite in suites)
        {
            var project = $"tests/{suite}/{suite}.csproj";
            RunDotNet($"build {project} --configuration {configuration} -m:2 -f {framework} -p:RunAnalyzers=false{props}");
            // MTP exits non-zero when a run discovers no tests, so a pass means the suite ran.
            RunDotNet($"test --project {project} --no-build --configuration {configuration} --framework {framework}{props} --report-trx --results-directory \"{results}\" --coverlet --coverlet-output-format json {include}");
        }

        var reports = System.IO.Directory.GetFiles(results, "coverage.*.json");
        if (reports.Length != suites.Length || reports.Any(r => new System.IO.FileInfo(r).Length == 0))
        {
            throw new InvalidOperationException($"Expected {suites.Length} non-empty coverage reports in {results}, found {reports.Length}.");
        }

        RunDotNet($"run paket-files/build/rtkelly-labs/foundations/dotnet/scripts/coverage-floor.cs -- {string.Join(" ", reports.Select(r => $"\"{r}\""))}");
    });

// Mutation: Stryker.NET (MTP runner) over one src assembly, from the config beside the suite that owns it. Never with
// --since: it misreads git worktrees. Run by .github/workflows/mutation.yml on a schedule or on demand, never on PRs.
//   dotnet run eng/build.cs -- --target=Mutation --assembly=Proofmark.Claims
Task("Mutation")
    .IsDependentOn("Restore")
    .Does(() =>
    {
        var assembly = Argument<string>("assembly");
        var (suite, config) = assembly switch
        {
            "Proofmark.Cel" => ("Proofmark.Cel.Tests", "stryker-config.json"),
            "Proofmark.Claims" => ("Proofmark.Claims.Tests", "stryker-config.json"),
            "Proofmark.Hosting" => ("Proofmark.Hosting.Tests", "stryker-config.json"),
            "Proofmark.Generator" => ("Proofmark.Generator.Tests", "stryker-generator.json"),
            "Proofmark.Testing" => ("Proofmark.Generator.Tests", "stryker-testing.json"),
            _ => throw new ArgumentException($"No mutation config for '{assembly}'."),
        };
        var output = System.IO.Path.GetFullPath(System.IO.Path.Combine(artifactsDir, "mutation", assembly));
        CleanDirectory(output);
        var exit = StartProcess("dotnet", new ProcessSettings
        {
            Arguments = $"stryker --config-file {config} --output \"{output}\" --skip-version-check",
            WorkingDirectory = $"tests/{suite}",
        });
        if (exit != 0)
        {
            throw new InvalidOperationException($"Stryker failed on {assembly} with exit code {exit}");
        }

        // A run that tested nothing is not a result: require the report and at least one tested mutant.
        var report = System.IO.Path.Combine(output, "reports", "mutation-report.json");
        var mutants = JsonNode.Parse(System.IO.File.ReadAllText(report))!["files"]!.AsObject()
            .SelectMany(f => f.Value!["mutants"]!.AsArray().Select(m => (File: f.Key, Mutant: m!)))
            .ToList();
        int Count(string status) => mutants.Count(m => m.Mutant["status"]!.GetValue<string>() == status);
        var (killed, timeout, survived, noCoverage) = (Count("Killed"), Count("Timeout"), Count("Survived"), Count("NoCoverage"));
        var valid = killed + timeout + survived + noCoverage;
        if (killed + timeout + survived == 0)
        {
            throw new InvalidOperationException($"Stryker tested no mutants of {assembly}; see {report}.");
        }

        var score = 100.0 * (killed + timeout) / valid;
        // A mutant in a static initializer takes effect only if the test host initializes the type while it is active,
        // and the MTP runner reuses hosts (stryker-net#4018), so these survivors are not evidence. The second score
        // leaves static mutants out; review those by hand.
        bool IsStatic(JsonNode m) => m["static"]?.GetValue<bool>() == true;
        bool Is(JsonNode m, params string[] statuses) => statuses.Contains(m["status"]!.GetValue<string>());
        var dynamicValid = mutants.Count(m => !IsStatic(m.Mutant) && Is(m.Mutant, "Killed", "Timeout", "Survived", "NoCoverage"));
        var dynamicDetected = mutants.Count(m => !IsStatic(m.Mutant) && Is(m.Mutant, "Killed", "Timeout"));
        var staticSurvived = mutants.Count(m => IsStatic(m.Mutant) && Is(m.Mutant, "Survived"));
        var dynamicScore = dynamicValid == 0 ? 100.0 : 100.0 * dynamicDetected / dynamicValid;
        var survivors = mutants
            .Where(m => m.Mutant["status"]!.GetValue<string>() is "Survived" or "NoCoverage")
            .Select(m => $"{m.Mutant["status"]}{(IsStatic(m.Mutant) ? " (static)" : "")} {System.IO.Path.GetRelativePath(".", m.File)}:{m.Mutant["location"]!["start"]!["line"]} {m.Mutant["mutatorName"]}: {m.Mutant["replacement"]}")
            .ToList();
        System.IO.File.WriteAllLines(System.IO.Path.Combine(output, "survivors.txt"), survivors);
        survivors.ForEach(Console.WriteLine);
        AppendTo("GITHUB_STEP_SUMMARY", string.Create(CultureInfo.InvariantCulture,
            $"| Assembly | Score | Score without static | Killed | Timeout | Survived (static) | No coverage | Ignored | Compile error |\n|---|---|---|---|---|---|---|---|---|\n| {assembly} | {score:F2}% | {dynamicScore:F2}% | {killed} | {timeout} | {survived} ({staticSurvived}) | {noCoverage} | {Count("Ignored")} | {Count("CompileError")} |\n"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{assembly}: mutation score {score:F2}%, {dynamicScore:F2}% without static mutants ({killed} killed, {timeout} timeout, {survived} survived of which {staticSurvived} static, {noCoverage} no coverage)"));
    });

// Release targets, run by .github/workflows/release.yml in its read-only jobs:
//   ReleasePlan            validate PACKAGES (e.g. "Proofmark.Cel=0.1.0", or JSON {"Proofmark.Cel":"0.1.0"}) against
//                          .github/release-packages.json, nuget.org and the tags; write plan_json to $GITHUB_OUTPUT
//   ReleaseProps           write the gitignored release-versions.props from $PLAN_JSON
//   ReleaseCheckArtifacts  require artifacts/<key>/ to hold exactly the planned packages
const string ManifestPath = ".github/release-packages.json";
const string PropsPath = "release-versions.props";
const string ReleaseArtifactsRoot = "artifacts";

async System.Threading.Tasks.Task AnnotateFailure(Func<System.Threading.Tasks.Task> action)
{
    try { await action(); }
    catch (ReleaseException e)
    {
        Console.Error.WriteLine($"::error::{e.Message}");
        throw;
    }
}

Task("ReleasePlan").Does(() => AnnotateFailure(ReleasePlan));
Task("ReleaseProps").Does(() => AnnotateFailure(() => { ReleaseProps(); return System.Threading.Tasks.Task.CompletedTask; }));
Task("ReleaseCheckArtifacts").Does(() => AnnotateFailure(() => { ReleaseCheckArtifacts(); return System.Threading.Tasks.Task.CompletedTask; }));

async System.Threading.Tasks.Task ReleasePlan()
{
    var dryRun = !string.Equals(Env("DRY_RUN", "true"), "false", StringComparison.OrdinalIgnoreCase);
    var gitRef = Env("GITHUB_REF", "");
    var sha = Env("GITHUB_SHA", "") is { Length: > 0 } s ? s : Git("rev-parse", "HEAD");
    if (!dryRun && gitRef != "refs/heads/main")
    {
        throw new ReleaseException($"a real release runs only on main, not {gitRef}; use dry_run to try another ref.");
    }

    var requested = ParseMap(Env("PACKAGES", ""));
    var manifest = ReadReleaseManifest();

    var tags = Git("tag", "--list").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
    using var http = new HttpClient();
    var plan = new List<ReleasePlanEntry>();
    var failures = new List<string>();

    foreach (var (key, versionText) in requested)
    {
        if (!manifest.TryGetValue(key, out var package))
        {
            failures.Add($"{key} isn't in {ManifestPath} (known: {string.Join(", ", manifest.Keys)}).");
            continue;
        }

        if (!NuGetVersion.TryParseStrict(versionText, out var version) || version.HasMetadata)
        {
            failures.Add($"{key}: '{versionText}' isn't a SemVer 2.0 version (no 'v' prefix, no build metadata), e.g. 0.1.0 or 0.1.0-beta01.");
            continue;
        }

        var normalized = version.ToNormalizedString();
        var tag = $"{key}/v{normalized}";
        var published = await PublishedVersions(http, package.PackageId);
        var isPublished = published.Contains(version);

        string? tagSha = tags.Contains(tag) ? Git("rev-list", "-n", "1", tag) : null;
        if (tagSha is not null && tagSha != sha)
        {
            failures.Add($"{key}: tag {tag} already points at {tagSha}, not {sha}.");
        }

        if (key == "Proofmark" && tags.Contains($"v{normalized}")) // older releases tagged only the package, as v<version>
        {
            failures.Add($"{key}: the older tag v{normalized} already exists; {normalized} was released before this workflow.");
        }

        if (isPublished && tagSha != sha)
        {
            failures.Add($"{key}: {package.PackageId} {normalized} is already on nuget.org and wasn't released from {sha}.");
        }

        // Monotonic within a major.minor line, so a fix to an older line (0.1.2 after 0.2.0) is still allowed.
        var line = published.Where(v => v.Major == version.Major && v.Minor == version.Minor && v != version).ToList();
        if (!isPublished && line.Count > 0 && line.Max()! >= version)
        {
            failures.Add($"{key}: {normalized} isn't above {line.Max()!.ToNormalizedString()}, already published on the {version.Major}.{version.Minor} line.");
        }

        foreach (var coupled in package.CoupledWith.Where(c => !requested.Any(r => r.Key == c)))
        {
            failures.Add($"{key} is coupled with {coupled}; release both together.");
        }

        foreach (var dependency in package.DependsOn.Where(d => !requested.Any(r => r.Key == d)))
        {
            if (manifest.TryGetValue(dependency, out var dep) && (await PublishedVersions(http, dep.PackageId)).Count == 0)
            {
                failures.Add($"{key} depends on {dependency}, which has never been published; release it in the same run.");
            }
        }

        // Package validation against the newest stable on nuget.org that this version must stay compatible with:
        // the same major (>= 1.0), or the same major.minor (0.x, where a minor may break).
        var baseline = published
            .Where(v => !v.IsPrerelease && v < version && v.Major == version.Major && (version.Major > 0 || v.Minor == version.Minor))
            .DefaultIfEmpty()
            .Max();

        // GitHub's Latest moves only to the newest stable, never to a fix on an older line (0.1.2 after 0.2.0).
        var latest = !version.IsPrerelease && !published.Any(v => !v.IsPrerelease && v > version);

        var releaseExists = tagSha is not null && ReleaseExists(tag);
        plan.Add(new ReleasePlanEntry(
            key, package.PackageId, normalized, tag, version.IsPrerelease, latest, baseline?.ToNormalizedString() ?? "",
            tagSha is not null, isPublished, releaseExists, Notes(key, package, version, tags)));
    }

    if (failures.Count > 0)
    {
        throw new ReleaseException("the release map was rejected:%0A" + string.Join("%0A", failures.Select(f => "- " + f)));
    }

    var json = JsonSerializer.Serialize(plan, ReleasePlanJson.Options);
    AppendTo("GITHUB_OUTPUT", $"plan_json={json}\n");
    var summary = new StringBuilder($"### Release plan{(dryRun ? " (dry run)" : "")} for `{sha}`\n\n| Package | Version | Tag | Baseline | State |\n|---|---|---|---|---|\n");
    foreach (var p in plan)
    {
        summary.Append(CultureInfo.InvariantCulture, $"| {p.PackageId} | {p.Version} | `{p.Tag}` | {(p.Baseline is "" ? "none" : p.Baseline)} | {(p.Published ? "published, resuming" : "new")} |\n");
    }

    AppendTo("GITHUB_STEP_SUMMARY", summary.ToString());
    Console.WriteLine(json);
}

void ReleaseProps()
{
    var plan = ReadReleasePlan();
    var xml = new StringBuilder("<Project>\n  <!-- Written by eng/build.cs (ReleaseProps) for one release run; never committed. -->\n");
    foreach (var p in plan)
    {
        var version = SemanticVersion.Parse(p.Version);
        xml.Append(CultureInfo.InvariantCulture, $"  <PropertyGroup Condition=\"'$(MSBuildProjectName)' == '{p.Key}'\">\n");
        xml.Append(CultureInfo.InvariantCulture, $"    <VersionPrefix>{version.Major}.{version.Minor}.{version.Patch}</VersionPrefix>\n");
        xml.Append(CultureInfo.InvariantCulture, $"    <VersionSuffix>{version.Release}</VersionSuffix>\n");
        if (p.Baseline is not "")
        {
            xml.Append(CultureInfo.InvariantCulture, $"    <PackageValidationBaselineVersion>{p.Baseline}</PackageValidationBaselineVersion>\n");
        }

        xml.Append("  </PropertyGroup>\n");
    }
    xml.Append("</Project>\n");
    System.IO.File.WriteAllText(PropsPath, xml.ToString());
    Console.WriteLine(xml);
}

void ReleaseCheckArtifacts()
{
    // The whole tree, not only the planned folders: publish pushes every .nupkg it is handed.
    var expected = ReadReleasePlan()
        .SelectMany(p => new[] { $"{p.Key}/{p.PackageId}.{p.Version}.nupkg", $"{p.Key}/{p.PackageId}.{p.Version}.snupkg" })
        .Order(StringComparer.Ordinal).ToArray();
    var found = System.IO.Directory.Exists(ReleaseArtifactsRoot)
        ? System.IO.Directory.GetFiles(ReleaseArtifactsRoot, "*", System.IO.SearchOption.AllDirectories)
            .Select(f => System.IO.Path.GetRelativePath(ReleaseArtifactsRoot, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToArray()
        : [];
    if (!found.SequenceEqual(expected))
    {
        throw new ReleaseException($"{ReleaseArtifactsRoot}/ holds [{string.Join(", ", found)}], expected exactly [{string.Join(", ", expected)}].");
    }

    Console.WriteLine("artifacts/ holds exactly the planned packages at their planned versions.");
}

static List<KeyValuePair<string, string>> ParseMap(string text)
{
    text = text.Trim();
    var entries = new List<KeyValuePair<string, string>>();
    if (text.StartsWith('{'))
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text); }
        catch (JsonException e) { throw new ReleaseException($"packages isn't valid JSON: {e.Message}"); }
        foreach (var property in doc.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String)
            {
                throw new ReleaseException($"packages: {property.Name}'s version must be a string.");
            }

            entries.Add(new(property.Name, property.Value.GetString()!));
        }
    }
    else
    {
        foreach (var item in text.Split([' ', ',', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = item.Split('=');
            if (parts.Length != 2 || parts[0] == "" || parts[1] == "")
            {
                throw new ReleaseException($"packages: '{item}' isn't Package=version.");
            }

            entries.Add(new(parts[0], parts[1]));
        }
    }

    if (entries.Count == 0)
    {
        throw new ReleaseException("packages is empty; give e.g. Proofmark.Cel=0.1.0.");
    }

    var duplicates = entries.GroupBy(e => e.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
    if (duplicates.Count > 0)
    {
        throw new ReleaseException($"packages names {string.Join(", ", duplicates)} more than once.");
    }

    return entries;
}

static Dictionary<string, ReleasePackage> ReadReleaseManifest()
{
    var root = JsonNode.Parse(System.IO.File.ReadAllText(ManifestPath))!;
    if (root["schema_version"]?.GetValue<int>() != 1)
    {
        throw new ReleaseException($"{ManifestPath}: schema_version must be 1.");
    }
    return root["packages"]!.AsObject().ToDictionary(
        p => p.Key,
        p => new ReleasePackage(
            p.Value!["package_id"]!.GetValue<string>(),
            p.Value["inputs"]?.AsArray().Select(i => i!.GetValue<string>()).ToArray() ?? [p.Value["path"]!.GetValue<string>()],
            p.Value["depends_on"]?.AsArray().Select(i => i!.GetValue<string>()).ToArray() ?? [],
            p.Value["coupled_with"]?.AsArray().Select(i => i!.GetValue<string>()).ToArray() ?? []),
        StringComparer.Ordinal);
}

static async Task<HashSet<NuGetVersion>> PublishedVersions(HttpClient http, string packageId)
{
    var response = await http.GetAsync($"https://api.nuget.org/v3-flatcontainer/{packageId.ToLowerInvariant()}/index.json");
    if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
    {
        return [];
    }

    response.EnsureSuccessStatusCode();
    var index = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    return index["versions"]!.AsArray().Select(v => NuGetVersion.Parse(v!.GetValue<string>())).ToHashSet();
}

// Commits since the package's previous release that touched its inputs.
string Notes(string key, ReleasePackage package, NuGetVersion version, HashSet<string> tags)
{
    var previous = tags
        .Select(t => (Tag: t, Text: t.StartsWith($"{key}/v", StringComparison.Ordinal) ? t[(key.Length + 2)..] : key == "Proofmark" && t.StartsWith('v') ? t[1..] : null))
        .Where(t => t.Text is not null && SemanticVersion.TryParse(t.Text, out var v) && v < version)
        .OrderByDescending(t => SemanticVersion.Parse(t.Text!))
        .Select(t => t.Tag)
        .FirstOrDefault();
    var range = previous is null ? "HEAD" : $"{previous}..HEAD";
    var log = Git(["log", "--no-merges", "--max-count=50", "--format=- %s (%h)", range, "--", .. package.Inputs]);
    var since = previous is null ? "the first release from the release workflow" : previous;
    var body = log.Length == 0 ? "No changes to this package's files." : log;
    return $"Changes to {package.PackageId} since {since}:\n\n{body}";
}

static bool ReleaseExists(string tag)
{
    var repo = Environment.GetEnvironmentVariable("GITHUB_REPOSITORY") ?? "rtkelly-labs/Proofmark";
    var (exit, _) = RunCaptured("gh", ["release", "view", tag, "--repo", repo, "--json", "tagName"], throwOnError: false);
    return exit == 0;
}

static List<ReleasePlanEntry> ReadReleasePlan()
{
    var json = Environment.GetEnvironmentVariable("PLAN_JSON") ?? throw new ReleaseException("PLAN_JSON isn't set.");
    return JsonSerializer.Deserialize<List<ReleasePlanEntry>>(json, ReleasePlanJson.Options) ?? throw new ReleaseException("PLAN_JSON is empty.");
}

static string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) ?? fallback;

static void AppendTo(string variable, string text)
{
    if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } path)
    {
        System.IO.File.AppendAllText(path, text);
    }
}

static string Git(params string[] arguments) => RunCaptured("git", arguments).Output;

static (int Exit, string Output) RunCaptured(string file, string[] arguments, bool throwOnError = true)
{
    var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var argument in arguments)
    {
        start.ArgumentList.Add(argument);
    }

    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEnd();
    var error = process.StandardError.ReadToEnd();
    process.WaitForExit();
    if (throwOnError && process.ExitCode != 0)
    {
        throw new ReleaseException($"{file} {string.Join(' ', arguments)} failed ({process.ExitCode}): {error.Trim()}");
    }

    return (process.ExitCode, output.Trim());
}

RunTarget(target);

sealed record ReleasePackage(string PackageId, string[] Inputs, string[] DependsOn, string[] CoupledWith);

sealed record ReleasePlanEntry(
    string Key, string PackageId, string Version, string Tag, bool Prerelease, bool Latest, string Baseline,
    bool TagExists, bool Published, bool ReleaseExists, string Notes);

static class ReleasePlanJson
{
    public static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
}

sealed class ReleaseException(string message) : Exception(message);
