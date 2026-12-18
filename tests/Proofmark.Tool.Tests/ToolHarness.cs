using Proofmark.Tool.Binding;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Optimising;
using Proofmark.Tool.Processes;
using Proofmark.Tool.Profiling;
using Proofmark.Tool.Shell;
using Xunit;

namespace Proofmark.Tool.Tests;

/// <summary>A temporary folder to run the tool in, with its output captured and a fake build behind binding.</summary>
internal sealed class ToolHarness : IDisposable
{
    private readonly StringWriter _out = new();
    private readonly StringWriter _error = new();

    public ToolHarness()
    {
        Root = Path.Combine(Path.GetTempPath(), "proofmark-tool-tests", Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(Root);
        _ = Directory.CreateDirectory(Path.Combine(Root, ".git"));
        Context = new ToolContext(_out, _error, Root, Binding) { Facts = Facts, Timings = Timings, Clock = new FakeClock() };
    }

    /// <summary>The folder, which holds a .git folder so it is a repository root.</summary>
    public string Root { get; }

    public FakeBinding Binding { get; } = new();

    public FakeFacts Facts { get; } = new();

    public FakeTimings Timings { get; } = new();

    public ToolContext Context { get; }

    public string Out => _out.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);

    public string Error => _error.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>Writes <paramref name="text"/> to <paramref name="path"/> under the root, and gives its full path.</summary>
    public string Write(string path, string text)
    {
        var full = Path.Combine(Root, path);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    public Task<int> Run(params string[] args) => Cli.Run(args, Context, TestContext.Current.CancellationToken);

    public void Dispose()
    {
        _out.Dispose();
        _error.Dispose();
        Directory.Delete(Root, recursive: true);
    }
}

/// <summary>Binding that builds nothing: it records each request and answers with the diagnostics set for its project.</summary>
internal sealed class FakeBinding : IBindingSource
{
    public List<BindingRequest> Requests { get; } = [];

    public Dictionary<string, List<ToolDiagnostic>> Results { get; } = new(StringComparer.Ordinal);

    public Task<BindingResult> Bind(BindingRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        var found = Results.GetValueOrDefault(request.Project) ?? [];
        return Task.FromResult(new BindingResult(!found.Any(static diagnostic => diagnostic.IsError), found));
    }
}

/// <summary>Binding facts that build nothing: each request is recorded and answered by <see cref="Answer"/>.</summary>
internal sealed class FakeFacts : IBindingFacts
{
    public List<FactsRequest> Requests { get; } = [];

    public Func<FactsRequest, FactsResult> Answer { get; set; } = static _ => new FactsResult(true, [], new Dictionary<(string, int), IReadOnlyList<string>>());

    public Task<FactsResult> Bind(FactsRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(Answer(request));
    }
}

/// <summary>Timings that run no tests: each request is recorded and answered by <see cref="Answer"/>.</summary>
internal sealed class FakeTimings : ITimingSource
{
    public List<TimingRequest> Requests { get; } = [];

    public Func<TimingRequest, TimingResult> Answer { get; set; } = static _ => new TimingResult([], "net11.0", null);

    public Task<TimingResult> Time(TimingRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(Answer(request));
    }
}

/// <summary>A clock of a microsecond tick that advances 100 µs each time it is read, so a timing of anything is 100 µs.</summary>
internal sealed class FakeClock : TimeProvider
{
    private long _now;

    public override long TimestampFrequency => 1_000_000;

    public override long GetTimestamp() => _now += 100;
}

/// <summary>A process runner that runs nothing: it records each call and gives the next scripted result.</summary>
internal sealed class FakeRunner(params ProcessResult[] results) : IProcessRunner
{
    private readonly Queue<ProcessResult> _results = new(results);

    public List<(string Program, IReadOnlyList<string> Arguments, string Directory)> Calls { get; } = [];

    /// <summary>The environment each call added, in order.</summary>
    public List<IReadOnlyDictionary<string, string>> Environments { get; } = [];

    /// <summary>Runs as each call is made, as the program would (writing a file it was told of, say).</summary>
    public Action<IReadOnlyList<string>, IReadOnlyDictionary<string, string>> OnRun { get; set; } = static (_, _) => { };

    public Task<ProcessResult> Run(string program, IReadOnlyList<string> arguments, string directory, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
    {
        Calls.Add((program, arguments, directory));
        Environments.Add(environment);
        OnRun(arguments, environment);
        return Task.FromResult(_results.Dequeue());
    }
}
