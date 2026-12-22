using System.Collections;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;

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
/// Stand-ins may be called from many tasks at once: recording is safe, and every read is a snapshot.
/// </summary>
public sealed class CallLog
{
    private readonly List<RecordedCall> calls = [];
    private readonly Lock gate = new();

    /// <summary>Every call so far, in the order it was made.</summary>
    public IReadOnlyList<RecordedCall> Calls
    {
        get
        {
            lock (gate)
            {
                return [.. calls];
            }
        }
    }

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
        var call = new RecordedCall(name, arguments);
        lock (gate)
        {
            calls.Add(call);
        }

        return call;
    }

    /// <summary>The calls to <paramref name="name"/>, in order.</summary>
    /// <param name="name">The stand-in's name.</param>
    public IReadOnlyList<RecordedCall> CallsTo(string name)
    {
        lock (gate)
        {
            return [.. calls.Where(call => call.Name == name)];
        }
    }

    /// <summary>Whether <paramref name="name"/> was called at all.</summary>
    /// <param name="name">The stand-in's name.</param>
    public bool WasCalled(string name)
    {
        lock (gate)
        {
            return calls.Exists(call => call.Name == name);
        }
    }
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
    internal RecordedCall(string name, IReadOnlyList<object?> arguments)
    {
        Name = name;
        Arguments = new ReadOnlyCollection<object?>([.. arguments]);
    }

    /// <summary>The stand-in's name.</summary>
    public string Name { get; }

    /// <summary>The arguments, in order.</summary>
    public IReadOnlyList<object?> Arguments { get; }

    /// <summary>The arguments in claim notation, in parentheses: <c>(1, "a")</c>.</summary>
    public string ArgumentText => "(" + string.Join(", ", Arguments.Select(Notation.Describe)) + ")";

    /// <summary>
    /// Whether this call's arguments are <paramref name="arguments"/>: each the same type and an equal value, compared
    /// item by item inside sequences, tuples and maps. Claim notation is only for messages: <c>1</c>, <c>1L</c> and
    /// <c>1m</c> all read <c>1</c> and are three different arguments.
    /// </summary>
    /// <param name="arguments">The arguments the claim names.</param>
    public bool Matches(object?[] arguments) =>
        arguments is not null && arguments.Length == Arguments.Count && arguments.Zip(Arguments, Same).All(same => same);

    private static bool Same(object? expected, object? actual)
    {
        if (expected is null || actual is null)
        {
            return expected is null && actual is null;
        }

        if (expected is string || actual is string)
        {
            return expected.Equals(actual);
        }

        return expected switch
        {
            IDictionary map => actual is IDictionary other && map.Count == other.Count
                && map.Keys.Cast<object>().All(key => other.Contains(key) && Same(map[key], other[key])),
            ITuple tuple => actual is ITuple other && tuple.Length == other.Length
                && Enumerable.Range(0, tuple.Length).All(index => Same(tuple[index], other[index])),
            IEnumerable items => actual is IEnumerable other && SameItems(items, other),
            _ => expected.GetType() == actual.GetType() && expected.Equals(actual),
        };
    }

    private static bool SameItems(IEnumerable expected, IEnumerable actual)
    {
        var left = expected.Cast<object?>().ToList();
        var right = actual.Cast<object?>().ToList();
        return left.Count == right.Count && left.Zip(right, Same).All(same => same);
    }

    /// <inheritdoc/>
    public override string ToString() => Name + ArgumentText;
}
