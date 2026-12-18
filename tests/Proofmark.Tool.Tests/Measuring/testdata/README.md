# measure's test data

- `MoreLINQ/claims`, `NodaTime/claims`: copies of `realpackages/` at af6536b. They are every MoreLINQ file, and the five
  NodaTime files that had not changed since the complexity report (research/complexity, 2026-12-18). Each folder's stub
  project and `Registration.cs` give it the package's `ProofmarkNamespace` imports.
- `report-*.tsv`: the report's own rows (`claims_metrics.tsv`, `headers.tsv`, `files.tsv`) for those files and for
  `tests/Proofmark.Generator.Tests/Parity/resultful.claims`, which is frozen. Scoreboard columns (status, codes, test)
  are left out.
- `docs/*.xml`: the packages' documentation IDs (NodaTime and NodaTime.Testing 3.3.7, MoreLinq 4.4.0, Resultful at
  6d71010). Each keeps every type, and the methods and properties of the members the headers name: what measure reads.
- `synthetic/`: a made-up package for the edge cases. `expected-*.tsv` is what the report's `metrics.py` gives for it.
