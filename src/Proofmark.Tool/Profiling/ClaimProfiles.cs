using Proofmark.Claims;
using Proofmark.Expressions;
using Proofmark.Tool.Claims;

namespace Proofmark.Tool.Profiling;

/// <summary>One claim's times, each the mean of its runs, in microseconds.</summary>
/// <param name="Project">The test project that ran it.</param>
/// <param name="Key">Its key: its source, then its block's ordinal and its own (<c>claims/calc.claims#1.2</c>).</param>
/// <param name="File">Its <c>.claims</c> file, or null for a doc comment's claim, whose source is a documentation ID.</param>
/// <param name="Header">The header above it in its file, when the file still has the line.</param>
/// <param name="Line">Its line in its source.</param>
/// <param name="Runs">How many times its test ran.</param>
/// <param name="Parse">Parsing its line, as the tool's own parser takes it; 0 when the tool can't read the line.</param>
/// <param name="Call">The member's call, its inputs included.</param>
/// <param name="Check">The outcome's comparison and verdict: the rest of the test.</param>
internal sealed record ClaimProfile(string Project, string Key, string? File, string? Header, int Line, int Runs, double Parse, double Call, double Check)
{
    /// <summary>Parse, call and check together.</summary>
    public double Total => Parse + Call + Check;

    /// <summary>A doc comment's claim's source: its documentation ID.</summary>
    public string DocumentationId => Key[..Key.LastIndexOf('#')];

    /// <summary>Where it is, as output shows it: <c>file:line</c> (the path as <paramref name="show"/> gives it), or the key
    /// and line of a doc comment's claim.</summary>
    public string Place(Func<string, string> show) => File is { } file ? $"{show(file)}:{Line}" : $"{Key} (line {Line})";
}

/// <summary>Claim tests' rows, gathered per claim.</summary>
internal static class ClaimProfiles
{
    // A claim line is parsed this many times, so one parse's time is above the clock's resolution.
    private const int Parses = 50;

    /// <summary>Each claim's profile from <paramref name="rows"/> of <paramref name="project"/>'s tests; a claim of a
    /// <c>.claims</c> file is found in it (a key's source is the file, relative to the project) and its line parsed.</summary>
    public static List<ClaimProfile> Of(string project, IReadOnlyList<TimingRow> rows, TimeProvider clock)
    {
        var directory = Path.GetDirectoryName(project)!;
        var files = new Dictionary<string, ClaimsText?>(StringComparer.Ordinal);
        ClaimsText? Read(string file)
        {
            if (!files.TryGetValue(file, out var text))
            {
                text = files[file] = System.IO.File.Exists(file) ? ClaimsText.Read(System.IO.File.ReadAllText(file).TrimStart('\uFEFF')) : null;
            }

            return text;
        }

        return
        [
            .. rows.GroupBy(static row => row.Key, StringComparer.Ordinal).Select(group =>
            {
                var (key, line) = (group.Key, group.First().Line);
                var source = key[..Math.Max(key.LastIndexOf('#'), 0)];
                var file = source.EndsWith(".claims", StringComparison.OrdinalIgnoreCase) ? Path.GetFullPath(source, directory) : null;
                var text = file is null ? null : Read(file);
                var claim = text?.Lines.FirstOrDefault(found => found.Number == line && found.Kind == ClaimsLineKind.Body);
                return new ClaimProfile(
                    project,
                    key,
                    file,
                    // A file edited since its tests ran may hold the line above every header.
                    text?.Blocks.LastOrDefault(block => block.Header.Number < line)?.Header.Text,
                    line,
                    group.Count(),
                    claim is null ? 0 : Parse(claim.Text, clock),
                    group.Average(static row => row.Call),
                    group.Average(static row => row.Check));
            }),
        ];
    }

    /// <summary>The microseconds one parse of <paramref name="text"/> takes, by the mean of several after a first.</summary>
    internal static double Parse(string text, TimeProvider clock)
    {
        _ = ClaimParser.ParseLine(text, new Position(1, 1));
        var started = clock.GetTimestamp();
        for (var parse = 0; parse < Parses; parse++)
        {
            _ = ClaimParser.ParseLine(text, new Position(1, 1));
        }

        return clock.GetElapsedTime(started).TotalMicroseconds / Parses;
    }
}
