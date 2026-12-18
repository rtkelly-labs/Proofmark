# MoreLINQ: select, filter, find, as claims

This member is part of Proofmark's regression suite and serves as a showcase. Its claims are about
[MoreLINQ](https://morelinq.github.io), which Proofmark neither owns nor changes. They live in `.claims` files, one per
operator, and run against the published `morelinq` 4.4.0 package.

Nothing here is proposed to the MoreLINQ project.

## Where the claims come from

The claims are a line-for-line translation of MoreLINQ's own NUnit suite, `MoreLinq.Test` at `v4.4.0` (`6d97c3b`), the
tag the package was built from. 26 operators' test files were chosen for what a reader reaches for: batching and
windows (Batch, Window, Pairwise, Lag, Lead), filtering and finding (DistinctBy, ExceptBy, TakeUntil, SkipUntil,
IndexBy, Maxima, Minima, Partition), shaping (Scan, Index, CountBy, GroupAdjacent, RunLengthEncode, Flatten, Interleave,
ZipLongest, FullJoin, LeftJoin) and ordering (OrderBy, PartialSort, Rank). Whole files were taken and every test was
attempted.

- **123 of 249 tests became claims:** 192 claim lines. Each `# test` line names the NUnit test the claims under it
  come from.
- **A sequence result is unrolled** and compared item by item with the list outcome, nested ones too:
  `[1, 2, 3] -- Batch(2) --> [[1, 2], [3]]`. A test that wraps its input in MoreLINQ's `TestingSequence` only to feed
  the operator is translated with a plain list; the single-enumeration check it also makes is dropped (PARTIAL).
- **126 tests have no claim and 73 only some of their asserts.** They are listed in [untranslated.txt](untranslated.txt)
  with the reason for each:
  - LAZY (45): the test's point is laziness (`BreakingSequence`, "is lazy"), which claims can't say yet;
  - SYNTAX (50): anonymous types, tuples, char literals and casts the notation has no form for;
  - SETUP (34): comparers and classes defined in the test project;
  - SIDE (19): disposal and side-effect counters.

The translated NUnit tests are MoreLINQ's, under the Apache License 2.0: see [LICENSE.txt](LICENSE.txt).

## How they run

`MoreLINQ.Claims.csproj` installs the packed `Proofmark.Testing` and references `morelinq` at exactly 4.4.0. It lists
`claims/*.claims` as `<ProofmarkClaimsFile>` items and sets `<ProofmarkClaimSeverity>warning</ProofmarkClaimSeverity>`,
so a claim the engine can't run yet is reported with its code and counted, and the rest still run.
`Registration.cs` imports the `MoreLinq` namespace for `OrderByDirection` and registers `StringComparer`, `KeyValuePair`
and the pool helpers.

[scoreboard.txt](scoreboard.txt) counts every claim line, with a table per operator: 159 pass and none fail. Batch's pooled
overloads take the shared array pool through `SharedPool()` and `SharedIntPool()` in `Registration.cs`, as setup, until
claims can name `ArrayPool[object].Shared` themselves. The rest wait on engine work:

- an empty input with nothing else to type it, such as `[] -- Window(5) --> []` (PM0527);
- lists that mix types, such as Flatten's `[1, [2, "foo"], true]` (PM0524).

## Side by side

### Batch

```csharp
[Test]
public void BatchUnevenlyDivisibleSequence()
{
    var result = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }.Batch(4);

    using var reader = result.Read();
    reader.Read().AssertSequenceEqual(1, 2, 3, 4);
    reader.Read().AssertSequenceEqual(5, 6, 7, 8);
    reader.Read().AssertSequenceEqual(9);
    reader.ReadEnd();
}
```

```text
M:MoreLinq.MoreEnumerable.Batch``1(System.Collections.Generic.IEnumerable{``0},System.Int32)
    [1, 2, 3, 4, 5, 6, 7, 8, 9] -- Batch(4) --> [[1, 2, 3, 4], [5, 6, 7, 8], [9]]
```

| Claim | From |
|---|---|
| `[1, 2, 3, 4, 5, 6, 7, 8, 9] -- Batch(4, batch => batch.Sum()) --> [10, 26, 9]` | `BatchTest.cs:59` |
| `[1, 2, 3, 4, 5] -- Window(2) --> [[1, 2], [2, 3], [3, 4], [4, 5]]` | `WindowTest.cs:161` |
| `["a", "b", "c", "d"] -- Pairwise((x, y) => x + y) --> ["ab", "bc", "cd"]` | `PairwiseTest.cs:42` |
| `[1, 2, 3, 4, 5, 6, 7, 8, 9, 10] -- Scan(0, (a, b) => a + b) --> [0, 1, 3, 6, 10, 15, 21, 28, 36, 45, 55]` | `ScanTest.cs:61` |

### SkipUntil

```csharp
[Test]
public void SkipUntilPredicateBecomesTrueHalfWay()
{
    var sequence = Enumerable.Range(0, 5).SkipUntil(x => x == 2);
    sequence.AssertSequenceEqual(3, 4);
}
```

```text
M:MoreLinq.MoreEnumerable.SkipUntil``1(System.Collections.Generic.IEnumerable{``0},System.Func{``0,System.Boolean})
    [0, 1, 2, 3, 4] -- SkipUntil(x => x == 2) --> [3, 4]
```

| Claim | From |
|---|---|
| `[-2, -1, 0, 1, 2] -- SkipUntil(x => 1 / x == -1) --> [0, 1, 2]` | `SkipUntilTest.cs:54` |
| `[1, 2, 3] -- SkipUntil(v => v >= 2) --> [3]` | `SkipUntilTest.cs:77` |
| `[0, 1, 2, 3, 4] -- TakeUntil(x => x == 2) --> [0, 1, 2]` | `TakeUntilTest.cs:40` |

### Maxima

```csharp
[Test]
public void MaximaReturnsMaxima()
{
    Assert.That(SampleData.Strings.Maxima(x => x.Length),
                Is.EqualTo(new[] { "hello", "world" }));
}
```

```text
M:MoreLinq.MoreEnumerable.Maxima``2(System.Collections.Generic.IEnumerable{``0},System.Func{``0,``1})
    ["ax", "hello", "world", "aa", "ab", "ay", "az"] -- Maxima(x => x.Length) --> ["hello", "world"]
```

| Claim | From |
|---|---|
| `["ax", "hello", "world", "aa", "ab", "ay", "az"] -- Maxima(x => x[1]) --> ["az"]` | `MaximaTest.cs:52` |
| `strings.Minima(s => s.Length) -- TakeLast(2) --> ["ay", "az"]` | `MinimaTest.cs:240` |
| `strings.Maxima(s => s.Length) -- Last() --> "world"` | `MaximaTest.cs:138` |

### Rank

```csharp
[Test]
public void TestRankByKeySelector()
{
    var sequence = new[]
                       {
                           new { Name = "Bob", Age = 24, ExpectedRank = 5 },
                           new { Name = "Sam", Age = 51, ExpectedRank = 2 },
                           // … six more people
                       };
    using var ts = sequence.AsTestingSequence();
    var result = ts.RankBy(x => x.Age).ToArray();

    Assert.That(result.Length, Is.EqualTo(sequence.Length));
    Assert.That(result, Is.EqualTo(sequence.Select(x => x.ExpectedRank)));
}
```

```text
M:MoreLinq.MoreEnumerable.RankBy``2(System.Collections.Generic.IEnumerable{``0},System.Func{``0,``1})
    [24, 51, 18, 23, 31, 28, 74, 11] -- RankBy(x => x) --> [5, 2, 7, 6, 3, 4, 1, 8]
```

The anonymous people are reduced to their ages, the key the test ranks by.

| Claim | From |
|---|---|
| `[10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0] -- PartialSort(5) --> [0, 1, 2, 3, 4]` | `PartialSortTest.cs:28` |
| `[1, 1, 1, 1, 1, 1, 1, 1, 1, 1] -- Rank(null) --> [1, 1, 1, 1, 1, 1, 1, 1, 1, 1]` | `RankTest.cs:52` |
