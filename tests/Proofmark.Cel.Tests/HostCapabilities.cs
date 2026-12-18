using System.Text.RegularExpressions;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// What the code that reads untrusted text may reach of its host (docs/16-security.md, trust tiers). Proofmark.Cel,
/// Proofmark.Scenarios and Proofmark.Hosting share src/Proofmark.Cel/BannedSymbols.txt, so a file, network, process,
/// environment, reflection, clock or randomness API is a build error there (RS0030). Two host touches are allowed, each
/// in one file: the time-zone database, for named zones, and a stopwatch, which meters a run's patterns and never
/// reaches a value. This suite holds them to those files, so a new host dependence is a reviewed change to it.
/// </summary>
public sealed partial class HostCapabilities
{
    private static readonly string[] Projects = ["Proofmark.Cel", "Proofmark.Scenarios", "Proofmark.Hosting"];

    [Fact]
    public void Only_the_named_files_touch_the_host_and_only_as_named()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "global.json")))
        {
            root = Path.GetDirectoryName(root)!;
        }

        var touches = Projects
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(root, "src", project), "*.cs", SearchOption.AllDirectories))
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(path => File.ReadLines(path)
                .Select(static line => line.Split("//")[0])
                .SelectMany(static code => HostApi().Matches(code).Select(static m => m.Value))
                .Select(api => $"{Path.GetRelativePath(root, path).Replace('\\', '/')}: {api}"))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            ["src/Proofmark.Cel/Evaluation/Evaluator.cs: Stopwatch", "src/Proofmark.Cel/Values/Time.cs: TimeZoneInfo"],
            touches);
    }

    [GeneratedRegex(@"\b(TimeZoneInfo|Stopwatch|TimeProvider|System\.IO|File\.|Directory\.|Process|Environment\.|Random|DateTime(Offset)?\.(Now|UtcNow|Today)|Activator|Assembly\.|GetMethod|GetProperty|InvokeMember|HttpClient|Socket|Thread|Task\.Run|Marshal\.|DllImport|unsafe)\b")]
    private static partial Regex HostApi();
}
