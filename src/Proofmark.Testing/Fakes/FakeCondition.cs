namespace Proofmark.Testing.Fakes;

/// <summary>
/// One exact <c>Given</c> condition a generated fake answers: the member it covers and the call as the scenario
/// wrote it, for messages.
/// </summary>
/// <remarks>
/// <code>
/// Given _inventory.Stock("tea") == 0   ──▶   new FakeCondition("Stock", "Stock(\"tea\")")
/// </code>
/// </remarks>
/// <param name="member">The interface member the condition covers, such as <c>Stock</c>.</param>
/// <param name="text">The call as written, such as <c>Stock("tea")</c>.</param>
public sealed class FakeCondition(string member, string text)
{
    /// <summary>The interface member the condition covers: <c>Stock</c>.</summary>
    public string Member { get; } = member;

    /// <summary>The call as the scenario wrote it: <c>Stock("tea")</c>.</summary>
    public string Text { get; } = text;
}
