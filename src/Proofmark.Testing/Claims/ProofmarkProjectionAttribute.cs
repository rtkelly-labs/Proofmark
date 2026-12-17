namespace Proofmark.Testing;

/// <summary>
/// Marks a static method of a class registered with <see cref="ProofmarkFunctionsAttribute"/> as how claims compare
/// and describe its parameter's type: a value of that type is compared, and written in a failure, as what the method
/// returns. For a value whose own <c>Equals</c> doesn't say what a claim means, such as one holding an array.
/// <code>
/// [ProofmarkProjection] public static object CompareAs(VoidResult result) =&gt; result.Match&lt;object&gt;(ok =&gt; ok, errors =&gt; errors.ToList());
///   ──▶ Fail(["sold out"]) equals a VoidResult holding a new ["sold out"], and a failure says it gave ["declined"]
/// </code>
/// A generic one takes a generic type over its own type parameters, <c>CompareAs&lt;T&gt;(Result&lt;T&gt; result)</c>, and
/// is registered for each closed type of it the claims compare; a closed one of the same type comes first.
/// The generator registers each one with <see cref="ClaimProjections"/> when the test assembly loads; no reflection.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ProofmarkProjectionAttribute : Attribute
{
}
