using System.Collections.ObjectModel;

namespace Proofmark;

internal static class Frozen
{
    public static IReadOnlyList<T> Copy<T>(IReadOnlyList<T> items) => new ReadOnlyCollection<T>([.. items]);
}
