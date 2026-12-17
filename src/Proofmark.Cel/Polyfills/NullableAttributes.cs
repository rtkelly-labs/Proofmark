#if NETSTANDARD2_0
namespace System.Diagnostics.CodeAnalysis;

/// <summary>netstandard2.0 lacks this attribute; the compiler only needs its name.</summary>
// The compiler reads this attribute; nothing constructs it at run time, so its constructor never runs.
[ExcludeFromCodeCoverage]
[AttributeUsage(AttributeTargets.Parameter)]
internal sealed class NotNullWhenAttribute(bool returnValue) : Attribute
{
    /// <summary>The return value for which the argument is not null.</summary>
    public bool ReturnValue { get; } = returnValue;
}
#endif
