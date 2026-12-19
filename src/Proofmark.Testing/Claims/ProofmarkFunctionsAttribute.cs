namespace Proofmark.Testing;

/// <summary>
/// Registers classes whose public static members a claim may name: <c>Some(3)</c>, <c>None</c>, <c>Ok(1)</c>. Nothing
/// else is in scope, so a claim never binds to a member by accident; a name two registered classes both define is a
/// build error, never a silent pick.
/// <code>
/// [assembly: ProofmarkFunctions(typeof(ResultTags))]    ──▶ Some(3) binds to ResultTags.Some(3)
/// </code>
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ProofmarkFunctionsAttribute : Attribute
{
    /// <summary>Registers <paramref name="types"/>.</summary>
    /// <param name="types">The classes whose public static methods, properties and fields claims may name.</param>
    public ProofmarkFunctionsAttribute(params Type[] types) => Types = Snapshot.Of(types);

    /// <summary>The registered classes.</summary>
    public IReadOnlyList<Type> Types { get; }
}
