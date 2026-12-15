#:sdk Cake.Sdk@7.0.0
#:property TargetFramework=net10.0
#:property TreatWarningsAsErrors=false

var target = Argument("target", "CI");
var configuration = Argument("configuration", "Release");
var isCi = Argument("ci", false);
var aotOutput = Argument("aot-output", "artifacts/aot-smoke");

const string Solution = "Proofmark.slnx";
const string TestProject = "tests/Proofmark.Tests/Proofmark.Tests.csproj";
const string AotSmokeProject = "tests/Proofmark.AotSmoke/Proofmark.AotSmoke.csproj";

void RunDotNet(string args)
{
    var exit = StartProcess("dotnet", new ProcessSettings { Arguments = args });
    if (exit != 0)
    {
        throw new InvalidOperationException($"dotnet {args} failed with exit code {exit}");
    }
}

Task("Restore")
    .Does(() => RunDotNet($"restore {Solution}"));

Task("Format")
    .IsDependentOn("Restore")
    .Does(() => RunDotNet($"format {Solution} --no-restore --verify-no-changes"));

Task("Build")
    .IsDependentOn("Restore")
    .Does(() =>
    {
        var ciProp = isCi ? " -p:ContinuousIntegrationBuild=true" : "";
        RunDotNet($"build {Solution} --configuration {configuration} --no-restore{ciProp}");
    });

Task("Test")
    .IsDependentOn("Build")
    .Does(() => RunDotNet($"test {TestProject} --configuration {configuration} --no-build"));

Task("AotSmoke")
    .IsDependentOn("Build")
    .Does(() =>
    {
        var ciProp = isCi ? " -p:ContinuousIntegrationBuild=true" : "";
        RunDotNet($"publish {AotSmokeProject} --configuration {configuration} -o {aotOutput}{ciProp}");
        var exe = System.IO.Path.Combine(
            aotOutput,
            OperatingSystem.IsWindows() ? "Proofmark.AotSmoke.exe" : "Proofmark.AotSmoke");
        var exit = StartProcess(exe, new ProcessSettings());
        if (exit != 0)
        {
            throw new InvalidOperationException($"{exe} failed with exit code {exit}");
        }
    });

Task("CI")
    .IsDependentOn("Format")
    .IsDependentOn("Test");

Task("Default")
    .IsDependentOn("CI");

RunTarget(target);
