using Proofmark.Expressions;
using Proofmark.Testing;
using Proofmark.Values;

[assembly: ProofmarkFunctions(typeof(Value), typeof(Proofmark.DocTests.Terms))]

namespace Proofmark.DocTests;

/// <summary>
/// The words Proofmark.Cel's own doc claims use: <see cref="Value"/>'s factories (<c>Of</c>, <c>List</c>, <c>Error</c>),
/// registered above, and the projection here. A claim on Proofmark.Cel is run by the packed Proofmark.Testing as any user's claim is.
/// </summary>
public static class Terms
{
    /// <summary>A parse result compares, and is written, as its tree printed or its first diagnostic.</summary>
    /// <param name="result">The parse result.</param>
    /// <returns>The text it is compared as.</returns>
    [ProofmarkProjection]
    public static object AsText(ParseResult result) => result.Succeeded ? result.Expression!.ToString() : result.Diagnostics[0].ToString();
}
