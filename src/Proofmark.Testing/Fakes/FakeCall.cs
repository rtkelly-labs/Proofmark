namespace Proofmark.Testing.Fakes;

/// <summary>One call a generated fake received: the member and the arguments it was given.</summary>
/// <remarks>
/// <code>
/// _inventory.Stock("mug")   ──▶   FakeCall { Member = "Stock", Arguments = ["mug"] }, shown as Stock("mug")
/// </code>
/// </remarks>
public sealed class FakeCall
{
    internal FakeCall(string member, IReadOnlyList<object?> arguments)
    {
        Member = member;
        Arguments = arguments;
    }

    /// <summary>The interface member that was called: <c>Stock</c>.</summary>
    public string Member { get; }

    /// <summary>The arguments, in order: <c>["mug"]</c>.</summary>
    public IReadOnlyList<object?> Arguments { get; }

    /// <summary>The call in house notation, at most 60 characters.</summary>
    /// <returns><c>Stock("mug")</c></returns>
    public override string ToString() => FakeText.Bounded(Member + FakeText.Arguments(Arguments));
}
