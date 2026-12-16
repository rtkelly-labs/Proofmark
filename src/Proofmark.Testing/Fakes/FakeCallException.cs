namespace Proofmark.Testing.Fakes;

/// <summary>
/// A generated fake's verdict failed: a call no <c>Given</c> covers (<c>PM0801</c>), or a call the scenario says
/// never happens (<c>PM0804</c>). The message is the whole verdict.
/// </summary>
public sealed class FakeCallException : Exception
{
    /// <summary>A fake call failed, with no message.</summary>
    public FakeCallException()
    {
    }

    /// <summary>A fake call failed with this verdict.</summary>
    /// <param name="message">The verdict, starting with its code.</param>
    public FakeCallException(string message)
        : base(message)
    {
    }

    /// <summary>A fake call failed with this verdict, caused by another failure.</summary>
    /// <param name="message">The verdict, starting with its code.</param>
    /// <param name="innerException">The failure that caused it.</param>
    public FakeCallException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
