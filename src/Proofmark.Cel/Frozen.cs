using System.Collections.ObjectModel;

namespace Proofmark.Expressions;

/// <summary>Copies caller collections into read-only snapshots so a public value never shares mutable state.</summary>
internal static class Frozen
{
    public static IReadOnlyList<T> Copy<T>(IReadOnlyList<T> items) => new ReadOnlyCollection<T>([.. items]);
}
