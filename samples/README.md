# Samples

Small libraries whose doc comments carry Proofmark claims. Each claim in a `<code>` block is a test: `Samples.Tests`
installs the packed `Proofmark.Testing` and opts each library in with `<ProofmarkDocProject>`, and `Tags.cs`
registers the names the claims use (`Pending`, `Gbp(1, 50)`, `Seconds(90)`). Nothing else is written by hand.

| Sample | What it shows |
|---|---|
| [Orders](Orders/README.md) | a lifecycle (pending → paid → shipped), refusals with `throws`, a stand-in told the new status |
| [Money](Money/README.md) | a value type: factories, an implicit conversion, `+` through a total, splitting without losing a penny |
| [Slugs](Slugs/README.md) | strings: accents, punctuation, culture-proof casing, a pattern check, truncation |
| [Retry](Retry/README.md) | backoff, and stand-ins that prove when the wait runs (`wait(100) runs`, `(wait not called)`), async included |
| [Durations](Durations/README.md) | a parser returning a result: the value, or the column and a message that says how to fix it |
| [Linq](Linq/README.md) | System.Linq's own behaviour, checked against CEL's `map`, `filter`, `exists`, `all` and `size` |

A claim the engine can't run yet stays in the doc, in a `<code lang="pending">` block, which the generator doesn't
read. The scoreboard, [samples.ladder.txt](../tests/Proofmark.Generator.Tests/Samples/samples.ladder.txt), counts
every claim per sample (claims, passing, refused by code), opens each pending block to record the code it gets, and
alters every passing claim's outcome to prove it then fails with PM0501 (`SampleLadder`). CI's `samples` job runs
the claims against the packed package and holds the run to the scoreboard's passing count:

```bash
dotnet run eng/build.cs -- --target=Samples
PROOFMARK_UPDATE_SAMPLES=1 dotnet test --project tests/Proofmark.Generator.Tests -- --filter-class "*SampleLadder"
```

Resultful, typed: Resultful's 246 claim lines that never say a type (PM0527) are rewritten with typed inputs and
tags in Proofmark's own copy and run again (`ParityTyped`; the result per line is
[resultful.typed.txt](../tests/Proofmark.Generator.Tests/Parity/resultful.typed.txt)). Resultful is unchanged.
Typed tags such as `NoneInt` and `FailInt([..])` stand in for claim typing hints (`None as Option<int>`,
`Map<_, _, string>`; Decision Log, 2026-12-17) until those land. The 11 lines under "name a type argument" there
(`Cast()`, `CastError()`, `BindValue`, `MapAsync`, `ToOption`, `UnwrapAsync`) wait for method hints.
