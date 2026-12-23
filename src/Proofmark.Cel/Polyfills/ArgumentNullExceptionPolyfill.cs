#if NETSTANDARD2_0
namespace Proofmark.Expressions;

/// <summary>Gives netstandard2.0 the <c>ArgumentNullException.ThrowIfNull</c> the net targets have.</summary>
internal static class ArgumentNullExceptionPolyfill
{
    extension(ArgumentNullException)
    {
        /// <summary>Throws when <paramref name="argument"/> is null.</summary>
        public static void ThrowIfNull(object? argument, string? paramName = null)
        {
            if (argument is null)
            {
                throw new ArgumentNullException(paramName);
            }
        }
    }
}
#endif
