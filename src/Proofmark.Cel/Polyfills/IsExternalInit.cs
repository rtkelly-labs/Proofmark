#if NETSTANDARD2_0
namespace System.Runtime.CompilerServices;

/// <summary>Lets <c>init</c> accessors and records compile for netstandard2.0, which lacks this type.</summary>
internal static class IsExternalInit;
#endif
