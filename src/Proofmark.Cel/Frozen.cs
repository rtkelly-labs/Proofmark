using System.Collections.ObjectModel;

namespace Proofmark.Expressions;

internal static class Frozen
{
    public static IReadOnlyList<T> Copy<T>(IReadOnlyList<T> items) => new ReadOnlyCollection<T>([.. items]);
}
