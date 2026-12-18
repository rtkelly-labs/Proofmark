#if NETSTANDARD2_0
using System.Diagnostics.CodeAnalysis;

namespace System.Runtime.CompilerServices;

/// <summary>Lets netstandard2.0 code capture an argument's expression, as the net targets can.</summary>
/// <param name="parameterName">The parameter whose expression is captured.</param>
// The compiler reads this attribute; nothing constructs it at run time, so its constructor never runs.
[ExcludeFromCodeCoverage]
[AttributeUsage(AttributeTargets.Parameter)]
internal sealed class CallerArgumentExpressionAttribute(string parameterName) : Attribute
{
    /// <summary>The parameter whose expression is captured.</summary>
    public string ParameterName { get; } = parameterName;
}
#endif
