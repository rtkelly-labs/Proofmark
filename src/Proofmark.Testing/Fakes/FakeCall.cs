using System.Collections.ObjectModel;

namespace Proofmark.Testing.Fakes;

/// <summary>
/// One call a generated fake received: the member and the arguments it was given. A property reads as the claim
/// author writes it: a getter as its name, a setter as an assignment.
/// </summary>
/// <remarks>
/// <code>
/// _inventory.Stock("mug")   ──▶   FakeCall { Member = "Stock", Arguments = ["mug"] }, shown as Stock("mug")
/// _clock.Now                ──▶   FakeCall { Member = "Now", Arguments = [] }, shown as Now
/// _clock.Zone = "UTC"       ──▶   FakeCall { Member = "Zone", Arguments = ["UTC"] }, shown as Zone = "UTC"
/// </code>
/// </remarks>
public sealed class FakeCall
{
    internal FakeCall(string member, IReadOnlyList<object?> arguments, CallKind kind = CallKind.Method)
    {
        Member = member;
        Arguments = new ReadOnlyCollection<object?>([.. arguments]);
        Kind = kind;
    }

    /// <summary>A method call, or a property's read or assignment.</summary>
    internal enum CallKind
    {
        Method,
        Get,
        Set,
    }

    /// <summary>Whether this was a method call, a property read or a property assignment.</summary>
    internal CallKind Kind { get; }

    /// <summary>The interface member that was called: <c>Stock</c>.</summary>
    public string Member { get; }

    /// <summary>The arguments, in order: <c>["mug"]</c>.</summary>
    public IReadOnlyList<object?> Arguments { get; }

    /// <summary>The call in house notation, at most 60 characters.</summary>
    /// <returns><c>Stock("mug")</c>, <c>Now</c> or <c>Zone = "UTC"</c></returns>
    public override string ToString() => FakeText.Bounded(Kind switch
    {
        CallKind.Get => Member,
        CallKind.Set => Member + " = " + Notation.Describe(Arguments[0]),
        _ => Member + FakeText.Arguments(Arguments),
    });
}
