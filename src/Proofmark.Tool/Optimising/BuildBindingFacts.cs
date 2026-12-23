using System.Text.Json;
using Proofmark.Tool.Binding;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Processes;

namespace Proofmark.Tool.Optimising;

/// <summary>
/// Binding facts from a trial build: the project's <c>.claims</c> files are copied (with the request's texts in place of
/// theirs) to a scratch folder, the build is pointed at the copies by a targets file
/// (<c>CustomAfterMicrosoftCommonTargets</c>), and it compiles into the scratch folder too, so neither the files nor the
/// project's build output change. Restore is the project's own, as <c>dotnet build</c>'s: it writes obj's restore files
/// only when the properties change what it restores, and moving it would have referenced projects share one assets file. The compiled tests' IL and PDB then say what each claim line binds
/// (<see cref="AssemblyFacts"/>), and each copy's lines are read as the real file's.
/// </summary>
internal sealed class BuildBindingFacts(
    IProcessRunner runner, string dotnet, Func<string, IReadOnlyDictionary<(string Document, int Line), IReadOnlyList<string>>> read) : IBindingFacts
{
    /// <summary>The targets file: the ProofmarkClaimsFile AdditionalFiles swapped for their copies under the trial root,
    /// before the generator's options are written.</summary>
    public const string Targets = """
        <Project>
          <Target Name="ProofmarkTrialClaims" Condition="'$(ProofmarkTrialRoot)' != ''"
                  BeforeTargets="GenerateMSBuildEditorConfigFileShouldRun;GenerateMSBuildEditorConfigFileCore;CoreCompile">
            <ItemGroup>
              <_ProofmarkTrialClaims Include="@(AdditionalFiles)" Condition="'%(AdditionalFiles.ProofmarkClaimsFile)' == 'true'" />
              <_ProofmarkTrialClaims>
                <TrialPath>$(ProofmarkTrialRoot)$([MSBuild]::MakeRelative('$(MSBuildProjectDirectory)', '%(FullPath)'))</TrialPath>
              </_ProofmarkTrialClaims>
              <AdditionalFiles Remove="@(_ProofmarkTrialClaims)" />
              <AdditionalFiles Include="@(_ProofmarkTrialClaims->'%(TrialPath)')" ProofmarkClaimsFile="true" />
            </ItemGroup>
          </Target>
        </Project>
        """;

    /// <summary>Trial builds of real processes, read by <see cref="AssemblyFacts.Read"/>.</summary>
    public BuildBindingFacts(IProcessRunner runner, string dotnet)
        : this(runner, dotnet, AssemblyFacts.Read)
    {
    }

    public async Task<FactsResult> Bind(FactsRequest request, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(request.Project)!;
        List<string> settings = [
            .. request.Configuration is { } configuration ? ["-c", configuration] : Array.Empty<string>(),
            .. request.Properties.Select(static property => $"-p:{property}"),
        ];
        var evaluated = await runner.Run(
            dotnet,
            ["msbuild", request.Project, "-nologo", "-getItem:ProofmarkClaimsFile", "-getProperty:TargetFramework", "-getProperty:TargetFrameworks", "-getProperty:TargetFileName", .. settings],
            directory,
            cancellationToken).ConfigureAwait(false);
        var start = evaluated.Output.IndexOf('{', StringComparison.Ordinal);
        if (evaluated.ExitCode != 0 || start < 0)
        {
            return Failed(request, $"evaluating the project failed (exit code {evaluated.ExitCode}): {Tail(evaluated.Output)}");
        }

        var project = JsonElement.Parse(evaluated.Output[start..]);
        var properties = project.GetProperty("Properties");
        var framework = request.Framework ?? FirstFramework(properties);
        var files = project.GetProperty("Items").TryGetProperty("ProofmarkClaimsFile", out var items)
            ? [.. items.EnumerateArray().Select(static item => Path.GetFullPath(item.GetProperty("FullPath").GetString()!))]
            : new List<string>();

        var scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "proofmark-optimise", Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            // A file above the project (../shared/x.claims) is copied as far below the root as it is above the project.
            var relative = files.Select(file => Path.GetRelativePath(directory, file)).ToList();
            var depth = relative.Select(static path => path.Split(Path.DirectorySeparatorChar).TakeWhile(static part => part == "..").Count()).DefaultIfEmpty(0).Max();
            var root = Path.Combine([scratch, "claims", .. Enumerable.Repeat("_", depth)]) + Path.DirectorySeparatorChar;
            var real = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (file, path) in files.Zip(relative))
            {
                var copy = Path.GetFullPath(Path.Combine(root, path));
                _ = Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                var text = request.Texts.TryGetValue(file, out var given) ? given : await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                await File.WriteAllTextAsync(copy, text, cancellationToken).ConfigureAwait(false);
                real[copy] = file;
            }

            var targets = Path.Combine(scratch, "trial.targets");
            await File.WriteAllTextAsync(targets, Targets, cancellationToken).ConfigureAwait(false);
            var bin = Path.Combine(scratch, "bin") + Path.DirectorySeparatorChar;
            var built = await runner.Run(
                dotnet,
                [
                    "build", request.Project, "-nologo", "-v:q", "-clp:NoSummary", "-m:2",
                    .. framework is null ? Array.Empty<string>() : ["-f", framework],
                    .. settings,
                    $"-p:CustomAfterMicrosoftCommonTargets={targets}",
                    $"-p:ProofmarkTrialRoot={root}",
                    $"-p:OutDir={bin}",
                    "-p:DebugType=portable",
                    $"-p:IntermediateOutputPath={Path.Combine(scratch, "obj")}{Path.DirectorySeparatorChar}",
                ],
                directory,
                cancellationToken).ConfigureAwait(false);

            string Real(string path) => real.GetValueOrDefault(Path.GetFullPath(path), path);
            var diagnostics = MsBuildOutput.Read(built.Output)
                .Select(found => found.Diagnostic with { File = Real(found.Diagnostic.File) })
                .Where(static diagnostic => diagnostic.IsError || diagnostic.Code.StartsWith("PM", StringComparison.Ordinal))
                .DistinctBy(static diagnostic => diagnostic.Key)
                .ToList();
            if (built.ExitCode != 0)
            {
                return new FactsResult(false, diagnostics.Count > 0 ? diagnostics : [Failure(request, $"the build failed (exit code {built.ExitCode}): {Tail(built.Output)}")], new Dictionary<(string, int), IReadOnlyList<string>>());
            }

            var facts = read(Path.Combine(bin, properties.GetProperty("TargetFileName").GetString()!))
                .Where(pair => real.ContainsKey(Path.GetFullPath(pair.Key.Document)))
                .ToDictionary(pair => (Real(pair.Key.Document), pair.Key.Line), static pair => pair.Value);
            return new FactsResult(true, diagnostics, facts);
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    private static FactsResult Failed(FactsRequest request, string message) =>
        new(false, [Failure(request, message)], new Dictionary<(string, int), IReadOnlyList<string>>());

    private static ToolDiagnostic Failure(FactsRequest request, string message) =>
        new(request.Project, 0, 0, ToolDiagnostic.Error, "BUILD", message, Bound: true);

    internal static string Tail(string output) =>
        string.Join(" / ", output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(5));

    /// <summary>A project's one target framework, or the first of its several: what a build without <c>-f</c> picks for
    /// it here, from <c>-getProperty:TargetFramework</c> and <c>-getProperty:TargetFrameworks</c>.</summary>
    internal static string? FirstFramework(JsonElement properties) => properties.GetProperty("TargetFramework").GetString() switch
    {
        "" or null => properties.GetProperty("TargetFrameworks").GetString()!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(),
        var single => single,
    };
}
