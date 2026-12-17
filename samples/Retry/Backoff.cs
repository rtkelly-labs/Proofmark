namespace Retry;

/// <summary>Retrying an operation that can fail, with an exponential backoff between attempts.</summary>
public static class Backoff
{
    /// <summary>How long to wait before attempt <paramref name="attempt"/> + 1, in milliseconds: doubling from 100, capped at 5000.</summary>
    /// <code>
    /// 1 -- DelayMs() --> 100
    /// 2 -- DelayMs() --> 200
    /// 3 -- DelayMs() --> 400
    /// 7 -- DelayMs() --> 5000    capped
    /// 0 -- DelayMs() --> throws ArgumentOutOfRangeException
    /// </code>
    public static int DelayMs(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attempt);
        return attempt > 6 ? 5000 : Math.Min(5000, 100 << (attempt - 1));
    }

    /// <summary>
    /// Tries up to <paramref name="attempts"/> times, waiting <see cref="DelayMs"/> between tries; gives the attempt that
    /// succeeded, or 0 when every one failed.
    /// </summary>
    /// <code>
    /// 3 -- Run(n => true, wait) --> 1    (wait not called)
    /// 3 -- Run(n => n == 2, wait) --> 2
    /// 3 -- Run(n => n == 2, wait) --> wait(100) runs
    /// 3 -- Run(n => false, wait) --> 0
    /// 3 -- Run(n => false, wait) --> wait(200) runs    the last wait doubles
    /// 1 -- Run(n => false, wait) --> 0    (wait not called)
    /// 0 -- Run(n => true, wait) --> throws ArgumentOutOfRangeException
    /// </code>
    public static int Run(int attempts, Func<int, bool> attempt, Action<int> wait)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attempts);
        for (var n = 1; n <= attempts; n++)
        {
            if (attempt(n))
            {
                return n;
            }

            if (n < attempts)
            {
                wait(DelayMs(n));
            }
        }

        return 0;
    }

    /// <summary><see cref="Run"/>, for an asynchronous operation and wait: the claim awaits it for you.</summary>
    /// <code>
    /// 3 -- RunAsync(n => n == 3, sleep) --> 3
    /// 3 -- RunAsync(n => n == 3, sleep) --> sleep(200) runs
    /// 2 -- RunAsync(n => true, sleep) --> 1    (sleep not called)
    /// </code>
    public static async Task<int> RunAsync(int attempts, Func<int, Task<bool>> attempt, Func<int, Task> sleep)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attempts);
        for (var n = 1; n <= attempts; n++)
        {
            if (await attempt(n).ConfigureAwait(false))
            {
                return n;
            }

            if (n < attempts)
            {
                await sleep(DelayMs(n)).ConfigureAwait(false);
            }
        }

        return 0;
    }
}
