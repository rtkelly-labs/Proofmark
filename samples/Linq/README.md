# Linq: System.Linq, checked against CEL

`Seq` forwards each method to `Enumerable`, so every claim is a claim about LINQ. Where CEL has the same idea, the
outcome is written in CEL too, and the two must agree:

```text
[1, 2, 3] -- Select(x => x * 2) --> [1, 2, 3].map(x, x * 2)
[1, 2, 3, 4] -- Where(x => x % 2 == 0) --> [1, 2, 3, 4].filter(x, x % 2 == 0)
[1, 2, 3] -- Any(x => x > 2) --> [1, 2, 3].exists(x, x > 2)
Empty -- All(x => x > 0) --> true          both say an empty list passes
[4, 5, 6] -- Count() --> size([4, 5, 6])
Empty -- First() --> throws InvalidOperationException
["bb", "a", "cc", "d"] -- OrderBy(s => size(s)) --> ["a", "d", "bb", "cc"]    stable
[1, 2, 3], 0 -- Take(twice) --> []    (twice not called)
```

They agree on every case here: map, filter, exists, all and size, empty lists included.

- `Empty` is a registered `int[]`: a bare `[]` never says what its items are, so `[] -- First()` is PM0527 (pending).
- A claim calls the member it documents, so it must say every type parameter: `[3, 1, 2] -- OrderBy(x => x)` never
  says `TKey`, and `[1, 2, 3], 2 -- Take(twice)` never says `TOut`, so the three are PM0527 (pending), as is
  `Lazily`'s pending `runs` claim.
- Deferred execution shows through: `Take` maps only the items it takes. `Lazily` returns an unenumerated `Select`,
  so its pending claim `[1, 2, 3] -- Lazily(twice) --> twice(3) runs`, once it binds, fails with "twice was not
  called": a `runs` outcome doesn't enumerate the result, so nothing was mapped. That is by design (ruled 2026-12-17):
  a `runs` outcome checks what the call itself did, so a lazy result's mapping is claimed through its value or a `Take`.
- `s => s.substring(0, 1)` is PM0524 (pending): cel-go's strings extension isn't lowered to C#.
