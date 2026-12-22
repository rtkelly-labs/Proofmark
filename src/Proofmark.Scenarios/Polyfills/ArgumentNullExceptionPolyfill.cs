#if NETSTANDARD2_0
using System.Runtime.CompilerServices;

namespace Proofmark.Scenarios;

/// <summary>Gives netstandard2.0 the <c>ArgumentNullException.ThrowIfNull</c> the net targets have.</summary>
internal static class ArgumentNullExceptionPolyfill
{
    extension(ArgumentNullException)
    {
        /// <summary>Throws when <paramref name="argument"/> is null.</summary>
        public static void ThrowIfNull(object? argument, [CallerArgumentExpression(nameof(argument))] string? paramName = null)
        {
            if (argument is null)
            {
                throw new ArgumentNullException(paramName);
            }
        }
    }
}
#endif
