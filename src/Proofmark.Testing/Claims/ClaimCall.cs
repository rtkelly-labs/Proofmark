using System.Diagnostics;

namespace Proofmark.Testing;

/// <summary>
/// A call under test, from <see cref="ClaimCheck.Of{T}(Func{T})"/>: its return type is fixed by the call alone, so the
/// claim's value is given that type and the call's result is never converted to the claim's.
/// </summary>
/// <typeparam name="T">What the call gives, after a task is awaited.</typeparam>
public sealed class ClaimCall<T>
{
    private readonly Func<string, Task<T>> _run;

    internal ClaimCall(Func<string, Task<T>> run) => _run = run;

    /// <summary>Checks that the call gives what <paramref name="expected"/> gives, as the call's type.</summary>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="expected">The claim's value, which C# converts to the call's type.</param>
    /// <returns>A task that fails with PM0501 when the claim does not hold.</returns>
    [StackTraceHidden]
    public async Task Gives(string claim, Func<T> expected) =>
        await ClaimCheck.Judge(claim, await _run(claim).ConfigureAwait(false), expected).ConfigureAwait(false);
}
