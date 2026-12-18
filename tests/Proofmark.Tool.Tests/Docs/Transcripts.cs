using Proofmark.Tool.Binding;
using Proofmark.Tool.Processes;
using Proofmark.Tool.Shell;
using Xunit;

namespace Proofmark.Tool.Tests.Docs;

/// <summary>
/// docs/17-cli.md's examples are excerpts of the transcripts here (<c>```bash from tests/Proofmark.Tool.Tests/Docs/*.transcript</c>),
/// and each transcript runs: every <c>$ proofmark …</c> line runs in <c>Docs/examples</c>, and what follows it, up to
/// <c># exit N</c>, is exactly what it printed. A <c># the build prints &lt;file&gt;</c> line makes the next command's build
/// print that real recorded output (Binding/testdata), so a build example reads real MSBuild lines without building.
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
        foreach (var (command, expected, exit) in Read(await File.ReadAllLinesAsync(Path.Combine(Docs, transcript), TestContext.Current.CancellationToken)))
        {
            if (command.StartsWith("# the build prints ", StringComparison.Ordinal))
            {
                build = command["# the build prints ".Length..];
                continue;
            }

            var output = new StringWriter();
            var recorded = build is null ? "" : (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, build), TestContext.Current.CancellationToken)).Replace("{root}", examples.Replace('\\', '/'), StringComparison.Ordinal);
            var binding = new BuildBindingSource(new FakeRunner(new ProcessResult(0, recorded), new ProcessResult(0, recorded)), "dotnet");
            var context = new ToolContext(output, TextWriter.Null, examples, binding);

            var code = await Cli.Run(command.Split(" ", StringSplitOptions.RemoveEmptyEntries)[2..], context, TestContext.Current.CancellationToken);

            Assert.Equal((expected, exit), (output.ToString().Replace("\r\n", "\n", StringComparison.Ordinal), code));
            build = null;
        }
    }

    /// <summary>Each command (or build line) of a transcript, with the output and exit code it shows.</summary>
    private static IEnumerable<(string Command, string Output, int Exit)> Read(string[] lines)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("# the build prints ", StringComparison.Ordinal))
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
