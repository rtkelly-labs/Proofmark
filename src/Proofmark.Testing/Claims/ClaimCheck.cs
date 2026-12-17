using System.Diagnostics;

namespace Proofmark.Testing;

/// <summary>
/// What a test generated from a claim line runs: the call, then a verdict. The call is a delegate, so a task it returns
/// is awaited for the claim (claims never say <c>await</c>), and an exception it throws becomes the verdict
/// <c>PM0501 … it threw …</c>, never an unexplained test failure. Values compare with <see cref="ClaimEquality"/>.
/// <see cref="Gives{T}(string, Func{T}, Func{T})"/> gives the claim's value the call's type, so a value C# converts
/// implicitly (<c>None</c> to <c>Option&lt;int&gt;</c>) is compared as the call's type; <c>GivesEqual</c> compares values
/// of any two types, for a claim whose value C# can't give the call's type.
/// <code>
/// await ClaimCheck.Gives("Some(2) ── Map(x => x + 1) ──▶ Some(3)", () => Some(2).Map(x => x + 1), () => Some(3))
/// await ClaimCheck.Throws("[] ── Reduce(f) ──▶ throws ArgumentException", typeof(ArgumentException), () => …)
/// </code>
/// Every method is hidden from the stack trace, so a failure's top frame is the generated line, which <c>#line</c>
/// maps to the claim's own doc line.
/// </summary>
public static class ClaimCheck
{
    /// <summary>Checks that <paramref name="actual"/> gives what <paramref name="expected"/> gives, as the call's type.</summary>
    /// <typeparam name="T">What the call returns, which the claim's value converts to.</typeparam>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="actual">The call under test.</param>
    /// <param name="expected">The claim's value.</param>
    /// <returns>A task that fails with PM0501 when the claim does not hold.</returns>
    [StackTraceHidden]
    public static Task Gives<T>(string claim, Func<T> actual, Func<T> expected) => GivesEqual(claim, actual, expected);

    /// <summary>Checks that the task <paramref name="actual"/> returns gives what <paramref name="expected"/> gives, as the call's type.</summary>
    /// <typeparam name="T">What the task gives, which the claim's value converts to.</typeparam>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="actual">The call under test.</param>
    /// <param name="expected">The claim's value.</param>
    /// <returns>A task that fails with PM0501 when the claim does not hold.</returns>
    [StackTraceHidden]
    public static Task Gives<T>(string claim, Func<Task<T>> actual, Func<T> expected) => GivesEqual(claim, actual, expected);

    /// <summary>Checks that the value task <paramref name="actual"/> returns gives what <paramref name="expected"/> gives, as the call's type.</summary>
    /// <typeparam name="T">What the value task gives, which the claim's value converts to.</typeparam>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="actual">The call under test.</param>
    /// <param name="expected">The claim's value.</param>
    /// <returns>A task that fails with PM0501 when the claim does not hold.</returns>
    [StackTraceHidden]
    public static Task Gives<T>(string claim, Func<ValueTask<T>> actual, Func<T> expected) => GivesEqual(claim, actual, expected);

    /// <summary>Checks that <paramref name="actual"/> gives what <paramref name="expected"/> gives.</summary>
    /// <typeparam name="T">What the call returns.</typeparam>
    /// <typeparam name="TExpected">The claim's value type.</typeparam>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="actual">The call under test.</param>
    /// <param name="expected">The claim's value.</param>
    /// <returns>A task that fails with PM0501 when the claim does not hold.</returns>
    [StackTraceHidden]
    public static Task GivesEqual<T, TExpected>(string claim, Func<T> actual, Func<TExpected> expected)
    {
        ArgumentNullException.ThrowIfNull(actual);
        return Judge(claim, Run(claim, actual), expected);
    }

    /// <summary>Checks that the task <paramref name="actual"/> returns gives what <paramref name="expected"/> gives.</summary>
    /// <typeparam name="T">What the task gives.</typeparam>
    /// <typeparam name="TExpected">The claim's value type.</typeparam>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="actual">The call under test.</param>
    /// <param name="expected">The claim's value.</param>
    /// <returns>A task that fails with PM0501 when the claim does not hold.</returns>
    [StackTraceHidden]
    public static async Task GivesEqual<T, TExpected>(string claim, Func<Task<T>> actual, Func<TExpected> expected)
    {
        ArgumentNullException.ThrowIfNull(actual);
        await Judge(claim, await RunAsync(claim, async () => await actual().ConfigureAwait(false)).ConfigureAwait(false), expected).ConfigureAwait(false);
    }

    /// <summary>Checks that the value task <paramref name="actual"/> returns gives what <paramref name="expected"/> gives.</summary>
    /// <typeparam name="T">What the task gives.</typeparam>
    /// <typeparam name="TExpected">The claim's value type.</typeparam>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="actual">The call under test.</param>
    /// <param name="expected">The claim's value.</param>
    /// <returns>A task that fails with PM0501 when the claim does not hold.</returns>
    [StackTraceHidden]
    public static async Task GivesEqual<T, TExpected>(string claim, Func<ValueTask<T>> actual, Func<TExpected> expected)
    {
        ArgumentNullException.ThrowIfNull(actual);
        await Judge(claim, await RunAsync(claim, async () => await actual().ConfigureAwait(false)).ConfigureAwait(false), expected).ConfigureAwait(false);
    }

    /// <summary>Checks that <paramref name="actual"/> throws <paramref name="exception"/> or a type derived from it.</summary>
    /// <typeparam name="T">What the call returns when it doesn't throw; a task is awaited.</typeparam>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="exception">The exception type the claim names.</param>
    /// <param name="actual">The call under test.</param>
    /// <returns>A task that fails with PM0501 when the call returns, or throws something else.</returns>
    [StackTraceHidden]
    public static async Task Throws<T>(string claim, Type exception, Func<T> actual)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(actual);
        try
        {
            switch (actual())
            {
                case Task task:
                    await task.ConfigureAwait(false);
                    break;
                case ValueTask task:
                    await task.ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception thrown)
        {
            if (exception.IsInstanceOfType(thrown))
            {
                return;
            }

            throw Verdict.ThrewFailure(claim, thrown);
        }

        Verdict.DidNotThrow(claim);
    }

    /// <summary>Checks that <paramref name="actual"/>, which returns nothing, throws <paramref name="exception"/>.</summary>
    /// <param name="claim">The claim line, as written.</param>
    /// <param name="exception">The exception type the claim names.</param>
    /// <param name="actual">The call under test.</param>
    /// <returns>A task that fails with PM0501 when the call returns, or throws something else.</returns>
    [StackTraceHidden]
    public static Task Throws(string claim, Type exception, Action actual)
    {
        ArgumentNullException.ThrowIfNull(actual);
        return Throws(claim, exception, () =>
        {
            actual();
            return 0;
        });
    }

    [StackTraceHidden]
    private static Task Judge<T, TExpected>(string claim, T actual, Func<TExpected> expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (!ClaimEquality.Equal(expected(), actual))
        {
            Verdict.Gave(claim, actual);
        }

        return Task.CompletedTask;
    }

    [StackTraceHidden]
    private static T Run<T>(string claim, Func<T> actual)
    {
        try
        {
            return actual();
        }
        catch (Exception thrown) when (thrown is not ClaimFailedException)
        {
            throw Verdict.ThrewFailure(claim, thrown);
        }
    }

    [StackTraceHidden]
    private static async Task<T> RunAsync<T>(string claim, Func<Task<T>> actual)
    {
        try
        {
            return await actual().ConfigureAwait(false);
        }
        catch (Exception thrown) when (thrown is not ClaimFailedException)
        {
            throw Verdict.ThrewFailure(claim, thrown);
        }
    }
}
