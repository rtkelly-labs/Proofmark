using System.Collections.ObjectModel;

namespace Proofmark.Testing.Fakes;

/// <summary>
/// What a generated fake knows: its scenario name, the exact conditions it answers, and every call it received.
/// Generated fakes record each call here, answer the calls a condition covers, and fail the rest. A fake may be called
/// from many tasks at once: recording is safe, and every read is a snapshot.
/// </summary>
/// <remarks>
/// <code>
/// Given _inventory.Stock("tea") == 0, then _inventory.Stock("mug")
///   ──▶ PM0801 _inventory.Stock("mug") has no Given; the conditions cover Stock("tea")
/// Then _payments.Charge not called, but it ran with (card, 120)
///   ──▶ PM0502 _payments.Charge was called once, with (card, 120); the claim says it was not called
/// </code>
/// </remarks>
/// <param name="name">The fake's scenario name, such as <c>_inventory</c>.</param>
/// <param name="conditions">The exact conditions the fake answers.</param>
public sealed class FakeRecord(string name, params FakeCondition[] conditions)
{
    private const string Uncovered801 = "PM0801";

    private readonly List<FakeCall> _calls = [];
    private readonly Lock _gate = new();
    private FakeCall? _firstUncovered;

    /// <summary>The fake's scenario name: <c>_inventory</c>.</summary>
    public string Name { get; } = name;

    /// <summary>The exact conditions the fake answers, in the order the scenario gave them.</summary>
    public IReadOnlyList<FakeCondition> Conditions { get; } = new ReadOnlyCollection<FakeCondition>([.. conditions]);

    /// <summary>Every call the fake received so far, in order.</summary>
    public IReadOnlyList<FakeCall> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>Records a call before the fake answers it.</summary>
    /// <param name="member">The interface member called.</param>
    /// <param name="arguments">The arguments, in order.</param>
    /// <returns>The recorded call.</returns>
    public FakeCall Record(string member, params object?[] arguments)
    {
        return Add(new FakeCall(member, arguments));
    }

    private FakeCall Add(FakeCall call)
    {
        lock (_gate)
        {
            _calls.Add(call);
        }

        return call;
    }

    /// <summary>Records a property read before the fake answers it: <c>_clock.Now</c>.</summary>
    /// <param name="property">The interface property read.</param>
    /// <returns>The recorded call, shown as <c>Now</c>.</returns>
    public FakeCall RecordGet(string property) => Add(new FakeCall(property, [], FakeCall.CallKind.Get));

    /// <summary>Records a property assignment: <c>_clock.Zone = "UTC"</c>.</summary>
    /// <param name="property">The interface property assigned.</param>
    /// <param name="value">The value assigned.</param>
    /// <returns>The recorded call, shown as <c>Zone = "UTC"</c>.</returns>
    public FakeCall RecordSet(string property, object? value) => Add(new FakeCall(property, [value], FakeCall.CallKind.Set));

    /// <summary>
    /// The failure for a call no condition covers, naming the nearest conditions: those for the same member, or
    /// all of them when none is. <see cref="Verify"/> fails with it too, in case the code under test swallowed it.
    /// </summary>
    /// <param name="call">The call no condition covered.</param>
    /// <returns>
    /// <c>Stock("mug")</c> given <c>Stock("tea")</c> ──▶
    /// <c>PM0801 _inventory.Stock("mug") has no Given; the conditions cover Stock("tea")</c>
    /// </returns>
    public ClaimFailedException Uncovered(FakeCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        lock (_gate)
        {
            _firstUncovered ??= call;
        }

        return new ClaimFailedException(Uncovered801, UncoveredMessage(call));
    }

    /// <summary>
    /// Checks <c>_payments.Charge not called</c> against the calls received. A property not called was neither read
    /// nor set.
    /// </summary>
    /// <param name="member">The member the scenario says was not called.</param>
    /// <exception cref="ClaimFailedException">
    /// <c>PM0502 _payments.Charge was called twice, with (1) and (2); the claim says it was not called</c>, or
    /// <c>PM0502 _clock.Zone was read once and set once (_clock.Zone = "UTC"); the claim says it was not called</c>
    /// </exception>
    public void NotCalled(string member)
    {
        var calls = Calls.Where(call => string.Equals(call.Member, member, StringComparison.Ordinal)).ToList();
        if (calls.Count == 0)
        {
            return;
        }

        if (calls.TrueForAll(call => call.Kind == FakeCall.CallKind.Method))
        {
            var with = Notation.Prose([.. calls.Select(call => FakeText.Bounded(FakeText.Arguments(call.Arguments)))]);
            throw NotCalledFailure($"{Name}.{member} was called {FakeText.Times(calls.Count)}, with {with}");
        }

        var reads = calls.Count(call => call.Kind == FakeCall.CallKind.Get);
        var sets = calls.Where(call => call.Kind == FakeCall.CallKind.Set).Select(call => $"{Name}.{call}").ToList();
        var accesses = new[] { reads > 0 ? "read " + FakeText.Times(reads) : null, sets.Count > 0 ? "set " + FakeText.Times(sets.Count) : null };
        var echoed = sets.Count > 0 ? $" ({Notation.Prose(sets)})" : "";
        throw NotCalledFailure($"{Name}.{member} was {string.Join(" and ", accesses.OfType<string>())}{echoed}");
    }

    private static ClaimFailedException NotCalledFailure(string what) =>
        new("PM0502", what + "; the claim says it was not called");

    /// <summary>
    /// Fails if any call went uncovered, even when the code under test caught the failure it was given.
    /// </summary>
    /// <exception cref="ClaimFailedException">The first uncovered call's <c>PM0801</c> message.</exception>
    public void Verify()
    {
        FakeCall? first;
        lock (_gate)
        {
            first = _firstUncovered;
        }

        if (first is not null)
        {
            throw new ClaimFailedException(Uncovered801, UncoveredMessage(first));
        }
    }

    private string UncoveredMessage(FakeCall call)
    {
        var head = $"{Name}.{call} has no Given";
        if (Conditions.Count == 0)
        {
            return $"{head}, and no Given names {Name}";
        }

        var nearest = Conditions
            .Where(condition => string.Equals(condition.Member, call.Member, StringComparison.Ordinal))
            .Select(condition => FakeText.Bounded(condition.Text))
            .ToList();
        return nearest.Count > 0
            ? $"{head}; the conditions cover {Notation.Prose(nearest)}"
            : $"{head}; no condition names {call.Member}, and the conditions cover "
              + Notation.Prose([.. Conditions.Select(condition => FakeText.Bounded(condition.Text))]);
    }
}
