using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Proofmark.Backends.Protocol;

/// <summary>
/// A backend running as a child process: messages on its standard input and output, its standard error passed on. A
/// request that outlasts its time stops the process, and every process it started, so a claim that never returns fails.
/// </summary>
internal sealed class BackendProcess : IBackendChannel
{
    /// <summary>The variable that tells a test binary to serve claims rather than run its tests.</summary>
    public const string Variable = "PROOFMARK_BACKEND";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Process _process;
    private readonly TimeSpan _limit;
    private TimeSpan _allowed;
    private readonly Action<string> _print;
    private readonly Timer _clock;
    private bool _begun;
    private volatile bool _late;

    /// <summary>Starts <paramref name="command"/> in <paramref name="directory"/>; PM1001 when it can't start.</summary>
    /// <param name="command">The program and its arguments, run without a shell.</param>
    /// <param name="directory">Where it runs.</param>
    /// <param name="starting">The most time it may take to start and answer its first request, however short a call's is.</param>
    /// <param name="limit">The most time each later request may take.</param>
    /// <param name="print">Takes each line the backend or the code under test prints.</param>
    public BackendProcess(IReadOnlyList<string> command, string directory, TimeSpan starting, TimeSpan limit, Action<string> print)
    {
        _allowed = starting;
        _limit = limit;
        _print = print;
        var start = new ProcessStartInfo(command[0], command.Skip(1))
        {
            WorkingDirectory = directory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
        };
        start.Environment[Variable] = BackendConnection.Version.ToString(CultureInfo.InvariantCulture);
        _process = new Process { StartInfo = start };
        _process.ErrorDataReceived += (_, line) =>
        {
            if (line.Data is { Length: > 0 } text)
            {
                print(text);
            }
        };
        try
        {
            _ = _process.Start();
        }
        catch (Win32Exception missing)
        {
            _process.Dispose();
            throw new ClaimRefusedException("PM1001", $"the backend did not start: '{Excerpt.Of(command[0])}' can't run ({missing.Message})");
        }

        _process.BeginErrorReadLine();
        _clock = new Timer(_ => Late(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <inheritdoc/>
    public void Begin()
    {
        _allowed = _begun ? _limit : _allowed;
        _begun = true;
        _ = _clock.Change(_allowed, Timeout.InfiniteTimeSpan);
    }

    /// <inheritdoc/>
    public void Send(string line)
    {
        try
        {
            _process.StandardInput.Write(line);
            _process.StandardInput.Write('\n');
            _process.StandardInput.Flush();
        }
        catch (IOException)
        {
            // It has stopped reading, so it is stopping: the next Receive says so, with its exit code.
        }
    }

    /// <inheritdoc/>
    public string? Receive() => _process.StandardOutput.ReadLine();

    /// <inheritdoc/>
    public void Print(string text) => _print(text);

    /// <inheritdoc/>
    public string Ending()
    {
        if (_late)
        {
            return $"took more than {_allowed.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} s";
        }

        // Its output has ended, so it is exiting; one that closed its output and stays is stopped.
        return _process.WaitForExit(1000)
            ? $"exited with code {_process.ExitCode.ToString(CultureInfo.InvariantCulture)}"
            : "closed its output";
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // Once this returns, the clock is not stopping the process and won't.
        using (var idle = new ManualResetEvent(false))
        {
            _ = _clock.Dispose(idle);
            _ = idle.WaitOne();
        }

        _clock.Dispose();

        try
        {
            _process.StandardInput.Close();
        }
        catch (IOException)
        {
            // Already gone.
        }

        // A backend ends when its input does; one that doesn't is stopped.
        if (!_process.WaitForExit(1000))
        {
            _process.Kill(entireProcessTree: true);
        }

        _process.Dispose();
    }

    private void Late()
    {
        _late = true;
        _process.Kill(entireProcessTree: true);
    }
}
