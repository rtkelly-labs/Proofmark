// The vocabulary Resultful's claims use, registered by the consumer as a user would: the same registration as
// Proofmark's parity harness (tests/Proofmark.Generator.Tests/Parity/ResultfulWorkload.cs), so the two scoreboards agree.
// Option and Result hold the tags written as calls (Some(1), Ok(1), Fail(["sold out"])).
[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Resultful.Option), typeof(Resultful.Result), typeof(Resultful.Claims.ResultfulTags))]

namespace Resultful.Claims;

/// <summary>The tags Resultful's claims use that Resultful has no static member for.</summary>
public static class ResultfulTags
{
    /// <summary>The bare <c>None</c> tag: OneOf's <c>None</c>, which Option converts from.</summary>
    public static OneOf.Types.None None => default;

    /// <summary>The bare <c>Unit</c> tag.</summary>
    public static Resultful.Unit Unit => Resultful.Unit.Value;

    /// <summary>A VoidResult compares as ("Ok", Unit) or ("Fail", its errors): its own Equals compares the errors by reference.</summary>
    [Proofmark.Testing.ProofmarkProjection]
    public static object CompareAs(Resultful.VoidResult result) => result.Match<object>(unit => ("Ok", unit), errors => ("Fail", System.Linq.Enumerable.ToList(errors)));

    /// <summary>A Result compares as ("Ok", its value) or ("Fail", its errors): its own Equals compares the errors by reference.</summary>
    [Proofmark.Testing.ProofmarkProjection]
    public static object CompareAs<T>(Resultful.Result<T> result) => result.Match<object>(value => ("Ok", value), errors => ("Fail", System.Linq.Enumerable.ToList(errors)));

    /// <summary>An Option compares as ("Some", its value) or ("None"): its own Equals compares a sequence by reference.</summary>
    [Proofmark.Testing.ProofmarkProjection]
    public static object CompareAs<T>(Resultful.Option<T> option) => option.Match<object>(value => ("Some", value), none => "None");

    /// <summary>A Result with its own error type compares as ("Ok", its value) or ("Fail", its error).</summary>
    [Proofmark.Testing.ProofmarkProjection]
    public static object CompareAs<T, TError>(Resultful.Result<T, TError> result) => result.Match<object>(value => ("Ok", value), error => ("Fail", error));

    /// <summary>A VoidResult with its own error type compares as ("Ok", Unit) or ("Fail", its error).</summary>
    [Proofmark.Testing.ProofmarkProjection]
    public static object CompareAs<TError>(Resultful.VoidResult<TError> result) => result.Match<object>(unit => ("Ok", unit), error => ("Fail", error));
}
