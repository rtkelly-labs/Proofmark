using System.Collections.ObjectModel;

namespace Proofmark.Expressions;

/// <summary>Copies a caller's collection into a read-only snapshot, so a value never shares a mutable list or array.</summary>
internal static class Immutable
{
    /// <summary>A read-only copy of <paramref name="items"/>.</summary>
    public static IReadOnlyList<T> Copy<T>(IEnumerable<T> items) => new ReadOnlyCollection<T>([.. items]);
}
