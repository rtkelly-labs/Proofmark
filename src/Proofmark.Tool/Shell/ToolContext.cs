using Proofmark.Backends.Protocol;
using Proofmark.Tool.Binding;
using Proofmark.Tool.Optimising;
using Proofmark.Tool.Processes;
using Proofmark.Tool.Profiling;

namespace Proofmark.Tool.Shell;

/// <summary>What a command reads and writes besides its arguments: the output, the error stream, the directory paths
/// are relative to, and where binding comes from.</summary>
/// <param name="Out">Results: diagnostics, tables, JSON.</param>
/// <param name="Error">Usage errors and progress.</param>
/// <param name="Directory">The working directory; paths in arguments and in output are relative to it.</param>
/// <param name="Binding">Where a project's bound diagnostics come from.</param>
internal sealed record ToolContext(TextWriter Out, TextWriter Error, string Directory, IBindingSource Binding)
{
    /// <summary>Where what each claim line binds comes from (optimise): trial builds of real processes unless set.</summary>
    public IBindingFacts Facts { get; init; } = new BuildBindingFacts(new ProcessRunner(), DotNet.Host());

    /// <summary>Where each claim test's times come from (profile, flamegraph): real <c>dotnet test</c> runs unless set.</summary>
    public ITimingSource Timings { get; init; } = new TestTimings(new ProcessRunner(), DotNet.Host());

    /// <summary>How run and conform start a backend, from its command and the time a call may take: a real process,
    /// with a minute at least to start, unless set.</summary>
    public Func<IReadOnlyList<string>, TimeSpan, BackendConnection> Backend { get; init; } =
        (command, limit) => new BackendConnection(new BackendProcess(command, Directory, TimeSpan.FromSeconds(Math.Max(60, limit.TotalSeconds)), limit, Error.WriteLine));

    /// <summary>The clock the tool times its own work by (profile's parse times).</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>The context of the running process: its streams and directory, and binding from <c>dotnet build</c>.</summary>
    public static ToolContext ForProcess(TextWriter output, TextWriter error) =>
        new(output, error, Environment.CurrentDirectory, new BuildBindingSource(new ProcessRunner(), DotNet.Host()));

    /// <summary>A path as output shows it: relative to <see cref="Directory"/> when under it, with forward slashes.</summary>
    public string Show(string path)
    {
        var relative = Path.GetRelativePath(Directory, path);
        var shown = relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative;
        return shown.Replace('\\', '/');
    }

    /// <summary>A path from an argument, made absolute against <see cref="Directory"/>.</summary>
    public string Full(string path) => Path.GetFullPath(path, Directory);
}
