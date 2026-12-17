using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Proofmark.Testing;

/// <summary>
/// What generated tests call when a claim fails. Each throws <see cref="ClaimFailedException"/> with the claim's
/// message, and is hidden from the stack trace, so the top frame is the generated line, which <c>#line</c> maps to the
/// claim's own doc line.
/// <code>
/// Some(2) -- Map(x => x + 1) --> Some(4), it gave Some(3) ──▶ PM0501 Some(2) -- Map(x => x + 1) --> Some(4) does not hold: it gave Some(3)
/// (f not called), f was called with (1)                    ──▶ PM0502 f was called once, with (1); the claim says it was not called
/// </code>
/// </summary>
public static class Verdict
{
    /// <summary>The claim gave <paramref name="actual"/>, which is not what it says.</summary>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="actual">What the call gave.</param>
    [StackTraceHidden]
    [DoesNotReturn]
    public static void Gave(string claim, object? actual) =>
        throw new ClaimFailedException("PM0501", $"{claim} does not hold: it gave {Notation.Describe(actual)}");

    /// <summary>The call threw <paramref name="thrown"/>, and the claim says it gives a value or throws something else.</summary>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="thrown">What the call threw.</param>
    [StackTraceHidden]
    [DoesNotReturn]
    public static void Threw(string claim, Exception thrown) => throw ThrewFailure(claim, thrown);

    /// <summary>The failure <see cref="Threw"/> throws, for a caller that must <c>throw</c> it itself.</summary>
    internal static ClaimFailedException ThrewFailure(string claim, Exception thrown)
    {
        ArgumentNullException.ThrowIfNull(thrown);
        return new ClaimFailedException("PM0501", $"{claim} does not hold: it threw {thrown.GetType().Name}: {thrown.Message}", thrown);
    }

    /// <summary>The claim says the call throws, and it returned instead.</summary>
    /// <param name="claim">The claim line, as written.</param>
    [StackTraceHidden]
    [DoesNotReturn]
    public static void DidNotThrow(string claim) =>
        throw new ClaimFailedException("PM0501", $"{claim} does not hold: it threw nothing");

    /// <summary>
    /// The claim says <c>name(…) runs</c>, and no call to <paramref name="name"/> had those arguments.
    /// <code>
    /// f(1) runs, no calls      ──▶ … does not hold: f was not called
    /// f(1) runs, f called (2)  ──▶ … does not hold: f was called once, with (2)
    /// </code>
    /// </summary>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="log">The test's call log.</param>
    /// <param name="name">The stand-in the claim says runs.</param>
    [StackTraceHidden]
    [DoesNotReturn]
    public static void DidNotRun(string claim, CallLog log, string name)
    {
        ArgumentNullException.ThrowIfNull(log);
        throw new ClaimFailedException("PM0501", $"{claim} does not hold: {Calls(log, name)}");
    }

    /// <summary>
    /// Checks a <c>(name not called)</c> note: passes when <paramref name="name"/> has no call in <paramref name="log"/>.
    /// <code>
    /// no calls to f       ──▶ passes
    /// f called with (1)   ──▶ PM0502 f was called once, with (1); the claim says it was not called
    /// </code>
    /// </summary>
    /// <param name="log">The test's call log.</param>
    /// <param name="name">The stand-in the note names.</param>
    [StackTraceHidden]
    public static void NotCalled(CallLog log, string name)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (log.WasCalled(name))
        {
            throw new ClaimFailedException("PM0502", $"{Calls(log, name)}; the claim says it was not called");
        }
    }

    private static string Calls(CallLog log, string name)
    {
        var calls = log.CallsTo(name);
        var times = calls.Count switch
        {
            0 => null,
            1 => "once",
            2 => "twice",
            var n => $"{n} times",
        };
        return times is null ? $"{name} was not called" : $"{name} was called {times}, with {Notation.Prose([.. calls.Select(c => c.ArgumentText)])}";
    }
}

/// <summary>
/// A claim that does not hold. Its message starts with the stable code (<c>PM0501</c>), then says what the claim says
/// and what happened instead.
/// </summary>
public sealed class ClaimFailedException : Exception
{
    /// <summary>Creates the exception from a code and a message.</summary>
    /// <param name="code">The stable code, such as <c>PM0501</c>.</param>
    /// <param name="message">The message, without the code.</param>
    /// <param name="inner">What the call threw, if it threw.</param>
    public ClaimFailedException(string code, string message, Exception? inner = null)
        : base($"{code} {message}", inner) => Code = code;

    /// <summary>The stable code, such as <c>PM0501</c>.</summary>
    public string Code { get; }
}
