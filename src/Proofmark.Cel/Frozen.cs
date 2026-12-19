using System.Collections.ObjectModel;

namespace Proofmark;

/// <summary>Copies caller collections into read-only snapshots so a public value never shares mutable state.</summary>
internal static class Frozen
{
    public static IReadOnlyList<T> Copy<T>(IEnumerable<T>? items)
    {
        if (items is null or IReadOnlyCollection<T> { Count: 0 })
        {
            return [];
        }

        var array = items.ToArray();
        return array.Length == 0 ? [] : new ReadOnlyCollection<T>(array);
    }
}
