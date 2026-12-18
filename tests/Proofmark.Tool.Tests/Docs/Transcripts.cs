using Proofmark.Tool.Binding;
using Proofmark.Tool.Optimising;
using Proofmark.Tool.Processes;
using Proofmark.Tool.Profiling;
using Proofmark.Tool.Shell;
using Xunit;

namespace Proofmark.Tool.Tests.Docs;

/// <summary>
/// docs/17-cli.md's examples are excerpts of the transcripts here (<c>```bash from tests/Proofmark.Tool.Tests/Docs/*.transcript</c>),
/// and each transcript runs: every <c>$ proofmark …</c> line runs in <c>Docs/examples</c>, and what follows it, up to
/// <c># exit N</c>, is exactly what it printed. A <c># the build prints &lt;file&gt;</c> line makes the next command's build
/// print that real recorded output (Binding/testdata), so a build example reads real MSBuild lines without building.
/// <c># the builds bind each line the same</c> stands in for optimise's two trial builds: each claim line of the
/// project's files binds one thing, rewritten or not, as the IL of a rewrite that changes nothing shows.
/// <c># the build binds &lt;fact&gt; | &lt;fact&gt;</c> stands in for explain's build: each claim line binds those facts.
/// <c># the tests time &lt;key&gt; &lt;call&gt; &lt;check&gt; &lt;line&gt; | …</c> stands in for profile's test runs: those rows,
/// as ClaimTiming writes them, with a clock under which every parse takes 2 µs.
/// </summary>
public sealed class Transcripts
{
    private static readonly string Docs = Path.Combine(AppContext.BaseDirectory, "Docs");

    public static TheoryData<string> Files => [.. Directory.GetFiles(Docs, "*.transcript").Select(static file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Each_command_prints_what_the_transcript_shows(string transcript)
    {
        var examples = Path.Combine(Docs, "examples");
        string? build = null;
        IReadOnlyList<string>? same = null;
        IReadOnlyList<TimingRow>? timed = null;
        foreach (var (command, expected, exit) in Read(await File.ReadAllLinesAsync(Path.Combine(Docs, transcript), TestContext.Current.CancellationToken)))
        {
            if (command.StartsWith("# the build prints ", StringComparison.Ordinal))
            {
                build = command["# the build prints ".Length..];
                continue;
            }

            if (command.StartsWith(Times, StringComparison.Ordinal))
            {
                timed = [.. TestTimings.Read(command[Times.Length..].Split(" | ").Select(static row => row.Replace(' ', '\t')))];
                continue;
            }

            if (command == SameBuilds || command.StartsWith(Binds, StringComparison.Ordinal))
            {
                same = command == SameBuilds ? ["the same"] : command[Binds.Length..].Split(" | ");
                continue;
            }

            var output = new StringWriter();
            var recorded = build is null ? "" : (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, build), TestContext.Current.CancellationToken)).Replace("{root}", examples.Replace('\\', '/'), StringComparison.Ordinal);
            var binding = new BuildBindingSource(new FakeRunner(new ProcessResult(0, recorded), new ProcessResult(0, recorded)), "dotnet");
            var context = new ToolContext(output, TextWriter.Null, examples, binding)
            {
                Facts = new FakeFacts { Answer = same is { } facts ? request => Bound(request, facts) : static _ => throw new InvalidOperationException("no build stands in") },
                Timings = new FakeTimings { Answer = timed is { } rows ? _ => new TimingResult(rows, "net11.0", null) : static _ => throw new InvalidOperationException("no test run stands in") },
                Clock = new FakeClock(),
            };

            var code = await Cli.Run(command.Split(" ", StringSplitOptions.RemoveEmptyEntries)[2..], context, TestContext.Current.CancellationToken);

            Assert.Equal((expected, exit), (output.ToString().Replace("\r\n", "\n", StringComparison.Ordinal), code));
            (build, same, timed) = (null, null, null);
        }
    }

    private const string SameBuilds = "# the builds bind each line the same";

    private const string Binds = "# the build binds ";

    private const string Times = "# the tests time ";

    private static FactsResult Bound(FactsRequest request, IReadOnlyList<string> facts) => new(true, [], Directory
        .EnumerateFiles(Path.GetDirectoryName(request.Project)!, "*.claims", SearchOption.AllDirectories)
        .SelectMany(static file => File.ReadAllLines(file).Select((line, index) => (File: file, Line: index + 1, Text: line)))
        .Where(static found => found.Text.StartsWith("    ", StringComparison.Ordinal))
        .ToDictionary(static found => (found.File, found.Line), _ => facts));

    /// <summary>Each command (or build line) of a transcript, with the output and exit code it shows.</summary>
    private static IEnumerable<(string Command, string Output, int Exit)> Read(string[] lines)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("# the build prints ", StringComparison.Ordinal) || lines[i] == SameBuilds || lines[i].StartsWith(Binds, StringComparison.Ordinal) || lines[i].StartsWith(Times, StringComparison.Ordinal))
            {
                yield return (lines[i], "", 0);
            }
            else if (lines[i].StartsWith("$ proofmark ", StringComparison.Ordinal))
            {
                var command = lines[i];
                var output = new List<string>();
                while (!lines[++i].StartsWith("# exit ", StringComparison.Ordinal))
                {
                    output.Add(lines[i]);
                }

                yield return (command, string.Concat(output.Select(static line => line + "\n")), int.Parse(lines[i]["# exit ".Length..], System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }
}
