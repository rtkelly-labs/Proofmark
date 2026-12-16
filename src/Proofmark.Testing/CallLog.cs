namespace Proofmark.Testing;

/// <summary>
/// The calls a test's stand-ins received, in order. A generated stand-in (<c>f</c>, <c>g</c>, a parameter name, a
/// fake's member) records each call here, so the claim can check <c>f(1) runs</c> and <c>(g not called)</c>.
/// <code>
/// log.Record("f", [1]); log.Record("g", ["a", 2]) ── CallsTo("f") ──▶ [f(1)]
/// log.Record("f", [1])                            ── WasCalled("g") ──▶ false
/// </code>
/// Arguments are always passed as an array, never as <c>params</c>: an argument that is itself an array (or null)
/// must stay one argument.
/// <code>
/// log.Record("f", [new[] { "a", "b" }]) ──▶ f(["a", "b"])
/// </code>
/// </summary>
public sealed class CallLog
{
    private readonly List<RecordedCall> calls = [];

    /// <summary>Every call, in the order it was made.</summary>
    public IReadOnlyList<RecordedCall> Calls => calls;

    /// <summary>
    /// Records a call to <paramref name="name"/> and returns it; a stand-in that gives a value naming its call returns
    /// the call's text.
    /// <code>
    /// Record("f", [1, "a"]) ──▶ f(1, "a")
    /// Record("log", [])     ──▶ log()
    /// </code>
    /// </summary>
    /// <param name="name">The stand-in's name.</param>
    /// <param name="arguments">The arguments it was called with.</param>
    public RecordedCall Record(string name, object?[] arguments)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(arguments);
        var call = new RecordedCall(name, [.. arguments]);
        calls.Add(call);
        return call;
    }

    /// <summary>The calls to <paramref name="name"/>, in order.</summary>
    /// <param name="name">The stand-in's name.</param>
    public IReadOnlyList<RecordedCall> CallsTo(string name) => [.. calls.Where(call => call.Name == name)];

    /// <summary>Whether <paramref name="name"/> was called at all.</summary>
    /// <param name="name">The stand-in's name.</param>
    public bool WasCalled(string name) => calls.Exists(call => call.Name == name);
}

/// <summary>
/// One call a stand-in received. Its text is the call in claim notation, which is also the value a stand-in gives
/// when its result is text.
/// <code>
/// f called with (1, "a") ── ToString() ──▶ "f(1, \"a\")"
/// </code>
/// </summary>
public sealed class RecordedCall
{
    internal RecordedCall(string name, IReadOnlyList<object?> arguments) => (Name, Arguments) = (name, arguments);

    /// <summary>The stand-in's name.</summary>
    public string Name { get; }

    /// <summary>The arguments, in order.</summary>
    public IReadOnlyList<object?> Arguments { get; }

    /// <summary>The arguments in claim notation, in parentheses: <c>(1, "a")</c>.</summary>
    public string ArgumentText => "(" + string.Join(", ", Arguments.Select(Notation.Describe)) + ")";

    /// <summary>
    /// Whether this call's arguments are <paramref name="arguments"/>, compared in claim notation written in full (the
    /// bounds that keep messages short never make two different values match).
    /// </summary>
    /// <param name="arguments">The arguments the claim names.</param>
    public bool Matches(object?[] arguments) =>
        arguments is not null && arguments.Length == Arguments.Count
        && arguments.Select(Notation.Full).SequenceEqual(Arguments.Select(Notation.Full), StringComparer.Ordinal);

    /// <inheritdoc/>
    public override string ToString() => Name + ArgumentText;
}
