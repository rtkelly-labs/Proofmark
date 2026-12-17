# Security model

Proofmark turns text into executable behaviour, and it mostly runs in CI. This note says who can put text in front of
it, what that text could reach, what is defended (each defence with the test that proves it), and what is not.
To report a vulnerability, see [SECURITY.md](../SECURITY.md).

## Who can put text in front of Proofmark

| Attacker | Text they control | Where it is read |
|---|---|---|
| A contributor's pull request | doc comments, `.claims`, `.feature` and host files | the generator, in the CI build |
| A dependency's author | the doc comments of a library forwarded by `<ProofmarkDocProject>` | the generator, in the consumer's build |
| A rule author for a service | CEL rule text (Matchmark's OpenAPI rules, Diffra's YAML rules) | `Proofmark.Cel`'s evaluator, at run time |

Assets: the CI runner and its tokens, the build output and the packages it publishes, the developer's IDE (the
generator runs inside the compiler on each keystroke), and any service that evaluates rules it did not write.

```mermaid
flowchart LR
  PR["Pull request<br/>doc comments, .claims, .feature"] --> G
  Dep["Dependency<br/>&lt;ProofmarkDocProject&gt; sources"] --> G
  Rule["Untrusted rule text"] --> E
  subgraph Build["Build time: inside the compiler"]
    G["Generator<br/>parse, bind, lower, emit"] --> T["Generated xUnit tests<br/>compiled, then run in CI"]
  end
  subgraph Run["Run time: inside a service"]
    E["Evaluator<br/>Value | Error, bounded"]
  end
  T --> CI["CI runner, tokens, packages"]
```

A pull request can already change C#, so at build time the boundary that matters is between **what a claim says** and
**what its test runs**. A reviewer reads the claim, and a dependency's doc comments are rarely read at all. The test
must do only what the claim says.

## Trust tiers

- **Build (your own code).** Claims bind to real C# members and become generated tests. Defended: claim text reaches
  the generated C# only as an escaped string literal, a name checked as a C# identifier, or code lowered from the parsed
  tree. A generator fault must not slow a build without bound. Not defended: a claim calls the members it names, so
  a member with side effects runs when its test runs. That is the point of a test, and it is the library's code.
- **Runtime evaluator.** One evaluator serves both the Data and Closed tiers. It can't reach files, the network,
  processes, the environment, reflection, the wall clock or randomness: `src/Proofmark.Cel/BannedSymbols.txt` makes
  each one a build error (RS0030). The one host dependence is the time-zone database, read for named zones such as
  `getHours('Australia/Sydney')` in `Values/Time.cs` alone. A run is bounded:
  - **Steps:** a run stops past its step limit (PM0318). An operation that walks a value pays for each item and
    character it may visit.
  - **Size:** a value the run builds may hold no more than the step limit. Shared items count each time they appear.
  - **Depth:** nesting stops at 250 levels (PM0317).
  - **Patterns:** all of a run's patterns share one second (PM0311). Where the runtime has it (.NET 7 and later),
    patterns use .NET's non-backtracking engine, which takes linear time and, like RE2, refuses backreferences and
    lookarounds.

  Not yet: the Closed tier as a separate mode with its own limits (Pipeline, "Evaluate").
- **Consumer build.** The `Proofmark.Testing` package's MSBuild files declare items, and call only the consumer's own
  `<ProofmarkDocProject>` projects. They run no command, download nothing and write no file (`ConsumerBuildGate`).
- **CI and supply chain.** Every action is pinned by commit SHA. Checkouts don't persist credentials, and
  permissions start at `{}` with each job granted the least it needs. No workflow runs on `pull_request_target` or
  `workflow_run`. `security.yml` runs these checks on pull requests, on main and weekly:
  - CodeQL, over C# and the workflows;
  - zizmor, with its online audits;
  - known-vulnerable packages: `dotnet list package --vulnerable`, which reads Paket's restore output, unlike
    GitHub's dependency graph;
  - gitleaks, over the whole history.

## Findings

Severity is rated by the boundary crossed, not by the bug alone. "Verified by" names the test that failed before the
fix and passes after it; the `generator` fuzz target (`tests/Proofmark.Fuzz`) checks the same rules on random claims.

| Id | Surface | Severity | Finding | Verified by | Status |
|---|---|---|---|---|---|
| EV-1 | evaluator | high | `[[0]].map(a, [a, a])…` doubled a value in a few steps; comparing two of them took 2.7 s at 24 levels (735 characters, 1,000-step limit), doubling with every level. | `BoundedEvaluation.A_value_that_shares_its_items_may_hold_no_more_than_the_step_limit` | fixed |
| EV-2 | evaluator | medium | `==`, `!=`, `in`, `contains`, `startsWith` and `endsWith` cost one step whatever their size, so a loop over a large value ran quadratic. | `…Comparing_or_searching_a_value_costs_a_step_for_each_item_it_may_visit` | fixed |
| EV-3 | evaluator | high | Each `matches` had its own second on a backtracking engine, so five slow patterns took 5 s within 1,000 steps. | `…All_of_a_runs_patterns_share_one_time_limit…`, `ValueOperations.Patterns_run_in_linear_time…` | fixed |
| EV-4 | evaluator | low | A quoted value is cut to 60 characters, but only after the whole value is written out. The cost is linear in the bound input, never amplified, because built values are capped. | review | open |
| EV-5 | evaluator | info | Named time zones read the host's database, so a rule's answer can differ between hosts. | `BannedSymbols.txt` (only `Time.cs` may) | explicit; injection is a decision |
| GEN-1 | generator | medium | A quoted field was written as member access: ``x.`Length - 1` `` became `x.Length - 1`, arithmetic the claim never said, and it can read any static property. | `HostileClaims.A_quoted_field_is_PM0522_never_member_access` | fixed |
| GEN-2 | generator | low | The text after `throws` went into `typeof(…)` as written, comments and all. No compiling escape was found: anything that isn't a type fails as PM0524. | `HostileClaims.A_throws_claim_…` | fixed |
| GEN-3 | generator | low | `#line` takes its file name without escapes. Backslashes were doubled, so no Windows path mapped back, and a quote in a path broke the file (CS1025). | `HostileClaims.A_line_directive_maps_back…` | fixed |
| GEN-4 | generator | medium | Definitions that each use the previous one twice doubled the C# at each line: 30 lines ran 86 s in the compiler and then threw, and a generator throw drops every test with only warning CS8785. | `Lowering.Definitions_that_each_use_the_last_twice…` | fixed |
| GEN-5 | claim reader | low | A line of n inputs took n² time: 200,000 inputs took 37 s. | `HostileLines.A_line_of_many_inputs_is_read_once` | fixed |
| GEN-6 | generator | low | String literals passed U+2028, U+2029, bidi and zero-width characters through raw. A line separator ended the literal, and the others can make generated code read differently from what it does. | `HostileClaims.Any_text_is_one_string_literal…` (CsCheck) | fixed |
| PKG-1 | package | info | The packed `.targets` run no command, download or write. | `ConsumerBuildGate` | holds |
| CI-1 | release | medium | The `release` environment has no protection rules or branch policy, and the main-only check lives in the YAML a branch could edit. Staged packages still need nuget.org 2FA to go public. | `gh api …/environments` | open (settings) |
| CI-2 | release | low | The `release-verify` environment the workflow names doesn't exist, so its approval isn't enforced. | `gh api` | open (settings) |
| CI-3 | repo | medium | Secret scanning, push protection, Dependabot security updates and required SHA pinning are off. | `gh api` | open (settings) |
| CI-4 | repo | low | The ruleset requires a `build` check that no job reports, and it allows merge and rebase as well as squash. | `gh api` | open (settings) |
| CI-5, CI-6 | workflows | low | A mislabelled pin comment; `pr-title.yml` had no permission comments, concurrency or timeout. | zizmor (auditor) | fixed |
| CI-9 | workflows | low | The read-only `PAKET_GITHUB_TOKEN` is visible to third-party actions in the same job. | review | accepted |
| CI-10 | workflows | low | `setup-uv` floats to the latest uv, and the dotnet tools are pinned by version but not by hash. | review | open |
| CI-7, CI-8, CI-11 to CI-14 | supply chain | none | No template injection, `pull_request_target`, artifact or cache poisoning path, known-vulnerable package (OSV, 88 locked packages) or secret in the history (gitleaks, 781 commits). | zizmor, OSV, gitleaks | none found |

Tools: zizmor 1.33.1, gitleaks 8.30.1, osv-scanner 2.7.1 with the OSV batch API, and actionlint 1.7.12. Semgrep's
C# rules were not run.
