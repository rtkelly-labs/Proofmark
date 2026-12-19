using System.Collections.ObjectModel;

namespace Proofmark.Hosting;

/// <summary>Copies a caller's collection into a read-only snapshot, so a value never shares a mutable list or array.</summary>
internal static class Snapshot
{
    /// <summary>A read-only copy of <paramref name="items"/>.</summary>
    public static IReadOnlyList<T> Of<T>(IEnumerable<T> items) => new ReadOnlyCollection<T>([.. items]);
}
