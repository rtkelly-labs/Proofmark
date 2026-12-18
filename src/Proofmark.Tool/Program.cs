using Proofmark.Tool.Shell;

namespace Proofmark.Tool;

/// <summary>The process boundary only: everything below takes its writers, its directory and its build as arguments,
/// so the suites run every command in-process.</summary>
internal static class Program
{
    /// <summary>Runs one command with the process's streams and directory, and gives its exit code.</summary>
    internal static Task<int> Main(string[] args) => Cli.Run(args, ToolContext.ForProcess(Console.Out, Console.Error));
}
