// The vocabulary MoreLINQ's claims use from outside a claim's own member: the comparers, the key-value pairs the
// outcomes build and the sort direction (StringComparer.OrdinalIgnoreCase, KeyValuePair.Create, OrderByDirection.Descending).
using Proofmark.Testing;

[assembly: ProofmarkFunctions(typeof(StringComparer), typeof(KeyValuePair), typeof(MoreLinq.OrderByDirection))]
