using Proofmark.Tool.Shell;
using Xunit;

namespace Proofmark.Tool.Tests;

/// <summary>The command line itself: picking a command, help, and the process entry point.</summary>
public sealed class Commands
{
    [Theory]
    [InlineData("help")]
    [InlineData("--help")]
    [InlineData("-h")]
    public async Task Help_lists_the_commands(string help)
    {
        using var tool = new ToolHarness();

        Assert.Equal(0, await tool.Run(help));
        Assert.StartsWith("proofmark <command> [options]", tool.Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("help", "check", "proofmark check <paths> [options]", "Needs a build")]
    [InlineData("check", "--help", "proofmark check <paths> [options]", "Needs a build")]
    [InlineData("help", "format", "proofmark format <paths> [--check]", "No build")]
    [InlineData("format", "--help", "proofmark format <paths> [--check]", "No build")]
    [InlineData("help", "measure", "proofmark measure <paths> [options]", "No build")]
    [InlineData("measure", "--help", "proofmark measure <paths> [options]", "No build")]
    [InlineData("help", "optimise", "proofmark optimise <paths> [options]", "Needs a build")]
    [InlineData("optimise", "--help", "proofmark optimise <paths> [options]", "Needs a build")]
    public async Task A_command_s_help_says_whether_it_needs_a_build(string first, string second, string usage, string build)
    {
        using var tool = new ToolHarness();

        Assert.Equal(0, await tool.Run(first, second));
        Assert.StartsWith(usage, tool.Out, StringComparison.Ordinal);
        Assert.Contains(build, tool.Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new string[0], "name a command")]
    [InlineData(new[] { "prove" }, "'prove' is no command")]
    public async Task No_command_or_an_unknown_one_exits_2(string[] args, string reason)
    {
        using var tool = new ToolHarness();

        Assert.Equal(2, await tool.Run(args));
        Assert.StartsWith($"proofmark: {reason}\n\nproofmark <command> [options]", tool.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_process_entry_point_runs_a_command_in_the_current_directory()
    {
        var context = ToolContext.ForProcess(TextWriter.Null, TextWriter.Null);

        Assert.Equal(Environment.CurrentDirectory, context.Directory);
        Assert.Equal(0, await Program.Main(["help"]));
    }
}
