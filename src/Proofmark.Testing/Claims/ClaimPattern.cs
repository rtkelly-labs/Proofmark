using System.Runtime.CompilerServices;

namespace Proofmark.Testing;

/// <summary>
/// An outcome with holes, which <see cref="ClaimEquality"/> matches against what a call gave, projected, instead of
/// comparing it as a value. A claim writes a hole as <c>_</c>, where it means any value:
/// <code>
/// _                 any value, as a list element, a map value or a call's argument
/// [_, 2, _]         a three-item sequence whose second item is 2
/// {"a": _}          a map with exactly the key "a"
/// Fail(_)           a value projected as a tagged tuple ("Fail", x), or else one of Fail's result type
/// Ok(Some(_))       ("Ok", ("Some", x)): a hole may sit inside a call, nested as deep as the claim writes it
/// </code>
/// </summary>
public abstract class ClaimPattern
{
    private protected ClaimPattern()
    {
    }

    /// <summary>The hole, <c>_</c>: matches any value, null included.</summary>
    public static ClaimPattern Any { get; } = new Hole();

    /// <summary>
    /// A call written with holes, <c>Fail(_)</c>: it matches a value projected as the tagged tuple
    /// <c>(name, a1, …, an)</c> whose items match <paramref name="arguments"/> in order, each compared by
    /// <see cref="ClaimEquality"/>. Any other value matches when every argument is a hole and
    /// <paramref name="isResult"/>, a type test against the call's result type, holds for it.
    /// </summary>
    /// <param name="name">The function's name, which a projected tagged tuple's first item must be.</param>
    /// <param name="isResult">Whether a value is of the call's result type (<c>a =&gt; a is ParseFailure</c>); null when unknown.</param>
    /// <param name="arguments">The call's arguments: holes, patterns or values.</param>
    /// <returns>The pattern.</returns>
    public static ClaimPattern Tag(string name, Func<object?, bool>? isResult, params object?[] arguments)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(arguments);
        return new Call(name, isResult, arguments);
    }

    /// <summary>Whether <paramref name="actual"/>, already projected, matches.</summary>
    internal abstract bool Matches(object? actual);

    private sealed class Hole : ClaimPattern
    {
        internal override bool Matches(object? actual) => true;
    }

    private sealed class Call(string name, Func<object?, bool>? isResult, object?[] arguments) : ClaimPattern
    {
        internal override bool Matches(object? actual) =>
            actual is ITuple tuple && tuple.Length == arguments.Length + 1 && tuple[0] is string tag
                ? string.Equals(tag, name, StringComparison.Ordinal) && arguments.Select((argument, index) => ClaimEquality.Equal(argument, tuple[index + 1])).All(same => same)
                : isResult is not null && arguments.All(argument => argument is Hole) && isResult(actual);
    }
}
