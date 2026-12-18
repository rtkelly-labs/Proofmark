using System.Diagnostics;
using System.Text;

namespace Proofmark.Tool.Processes;

/// <summary>Runs a program to completion and gives its exit code and its output, standard output and error interleaved
/// as they arrived.</summary>
internal interface IProcessRunner
{
    /// <summary>Runs <paramref name="program"/> with <paramref name="arguments"/> in <paramref name="directory"/>.</summary>
    Task<ProcessResult> Run(string program, IReadOnlyList<string> arguments, string directory, CancellationToken cancellationToken) =>
        Run(program, arguments, directory, new Dictionary<string, string>(StringComparer.Ordinal), cancellationToken);

    /// <summary>Runs <paramref name="program"/> with <paramref name="arguments"/> in <paramref name="directory"/>, with
    /// <paramref name="environment"/> added to the environment it inherits (and passes to the processes it starts).</summary>
    Task<ProcessResult> Run(string program, IReadOnlyList<string> arguments, string directory, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken);
}

/// <summary>A finished program: its exit code and everything it wrote.</summary>
internal sealed record ProcessResult(int ExitCode, string Output);

/// <summary>Starts real processes; nothing is loaded into this one.</summary>
internal sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> Run(string program, IReadOnlyList<string> arguments, string directory, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        var output = new StringBuilder();
        using var process = new Process { StartInfo = start };
        void Append(object sender, DataReceivedEventArgs line)
        {
            if (line.Data is { } data)
            {
                lock (output)
                {
                    _ = output.Append(data).Append('\n');
                }
            }
        }

        process.OutputDataReceived += Append;
        process.ErrorDataReceived += Append;
        _ = process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        lock (output)
        {
            return new ProcessResult(process.ExitCode, output.ToString());
        }
    }
}

/// <summary>Where the <c>dotnet</c> host is.</summary>
internal static class DotNet
{
    /// <summary>The host the SDK names in <c>DOTNET_HOST_PATH</c> when it runs a tool, else <c>dotnet</c> on the path.</summary>
    public static string Host() => Host(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH"));

    /// <summary>The host <paramref name="named"/> names, or <c>dotnet</c> when it names none.</summary>
    public static string Host(string? named) => string.IsNullOrWhiteSpace(named) ? "dotnet" : named;
}
