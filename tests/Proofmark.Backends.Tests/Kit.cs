using Proofmark.Backends.Protocol;
using Proofmark.Backends.Running;

namespace Proofmark.Backends.Tests;

/// <summary>A real backend process over the kit's library in C# (tests/Proofmark.KitBackend).</summary>
internal static class Kit
{
    public static readonly IReadOnlyList<string> Command = ["dotnet", Path.Combine(AppContext.BaseDirectory, "Proofmark.KitBackend.dll")];

    /// <summary>Starts one.</summary>
    public static BackendConnection Start(double seconds = 30, Action<string>? print = null) =>
        new(new BackendProcess(Command, AppContext.BaseDirectory, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(seconds), print ?? (static _ => { })));

    /// <summary>The results of claims under one header, over a runner.</summary>
    public static List<ClaimResult> Run(ClaimRunner runner, string header, params string[] lines) =>
        [.. runner.Run(Source(header, lines), CancellationToken.None)];

    /// <summary>A file of one block, its lines numbered from 2.</summary>
    public static ClaimsSource Source(string header, params string[] lines) =>
        new("kit.claims", ["Kit"], [new ClaimsSourceBlock(header, [.. lines.Select(static (line, i) => new ClaimsSourceLine(i + 2, 5, line, false))])]);
}

/// <summary>A backend made of a function: each message the engine sends gives the lines the backend writes next.</summary>
internal sealed class Script(Func<string, IEnumerable<string>> answer) : IBackendChannel
{
    /// <summary>What a backend answers to <c>hello</c>.</summary>
    public const string Hello = "\u001e{\"hello\":{\"protocol\":1,\"language\":\"Script\"}}";

    private readonly Queue<string> _lines = new();

    /// <summary>Every message the engine sent.</summary>
    public List<string> Sent { get; } = [];

    /// <summary>Everything told apart from a message.</summary>
    public List<string> Printed { get; } = [];

    public bool Disposed { get; private set; }

    public void Begin()
    {
    }

    public void Send(string line)
    {
        Sent.Add(line);
        foreach (var next in answer(line))
        {
            _lines.Enqueue(next);
        }
    }

    public string? Receive() => _lines.TryDequeue(out var line) ? line : null;

    public string Ending() => "exited with code 9";

    public void Print(string text) => Printed.Add(text);

    public void Dispose() => Disposed = true;
}
