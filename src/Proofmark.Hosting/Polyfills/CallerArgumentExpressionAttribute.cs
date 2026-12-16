#if NETSTANDARD2_0
namespace System.Runtime.CompilerServices;

/// <summary>Lets netstandard2.0 code capture an argument's expression, as the net targets can.</summary>
/// <param name="parameterName">The parameter whose expression is captured.</param>
[AttributeUsage(AttributeTargets.Parameter)]
internal sealed class CallerArgumentExpressionAttribute(string parameterName) : Attribute
{
    /// <summary>The parameter whose expression is captured.</summary>
    public string ParameterName { get; } = parameterName;
}
#endif
