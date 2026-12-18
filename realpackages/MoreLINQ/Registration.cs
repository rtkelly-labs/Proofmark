// The vocabulary MoreLINQ's claims use from outside a claim's own member: the comparers, the key-value pairs the
// outcomes build and MoreLinq's own types such as the sort direction (StringComparer.OrdinalIgnoreCase, KeyValuePair.Create,
// OrderByDirection.Descending), and the shared array pools Batch's pooled overloads take, which are setup and so live here.
using System.Buffers;
using Proofmark.Testing;

[assembly: ProofmarkNamespace("MoreLinq")]
[assembly: ProofmarkFunctions(typeof(StringComparer), typeof(KeyValuePair), typeof(MoreLinq.Claims.Pools))]

namespace MoreLinq.Claims
{
    /// <summary>
    /// The shared array pools, as setup: claims have no type-argument syntax yet. When they do, a file-level definition
    /// (pool = ArrayPool[object].Shared) replaces these.
    /// </summary>
    public static class Pools
    {
        /// <summary><c>ArrayPool&lt;object&gt;.Shared</c>.</summary>
        public static ArrayPool<object> SharedPool() => ArrayPool<object>.Shared;

        /// <summary><c>ArrayPool&lt;int&gt;.Shared</c>.</summary>
        public static ArrayPool<int> SharedIntPool() => ArrayPool<int>.Shared;
    }
}
