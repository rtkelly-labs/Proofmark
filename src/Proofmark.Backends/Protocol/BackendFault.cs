namespace Proofmark.Backends.Protocol;

/// <summary>A claim that can't be run as written, or a backend that can't run it: a code and why.</summary>
internal sealed class ClaimRefusedException(string code, string message) : Exception(message)
{
    /// <summary>The <c>PMxxxx</c> code.</summary>
    public string Code { get; } = code;
}

/// <summary>What the member under test threw, in its own language's terms.</summary>
/// <param name="types">The names of what it threw, its own type first, then each it derives from or wraps.</param>
/// <param name="message">Its message.</param>
internal sealed class MemberThrewException(IReadOnlyList<string> types, string message) : Exception(message)
{
    /// <summary>The names <c>throws</c> may use, the thrown type's own first.</summary>
    public IReadOnlyList<string> Types { get; } = types;

    /// <summary>Whether <c>throws <paramref name="name"/></c> names it: a type's whole name, or its last parts.</summary>
    public bool Is(string name) =>
        Types.Any(type => type == name || type.EndsWith("." + name, StringComparison.Ordinal));

    /// <summary>What a message says was thrown: <c>ValueError: no digits</c>.</summary>
    public string Show() => Message.Length == 0 ? Types[0] : $"{Types[0]}: {Excerpt.Of(Message)}";
}
