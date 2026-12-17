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

## Trust tiers

- **Build (your own code).** Defended:
  - claim text reaches the generated C# only as an escaped string literal, a name checked as a C# identifier, or code
    lowered from the parsed tree, so a test calls only what its claim's text names;
  - reading and lowering a claim costs time linear in its text, so no claim can stall the build or the IDE.

  **Not defended: a claim is code.** It may call any .NET member of a value it names, reflection included:
  `"ab".GetType().Assembly…` binds (`HostileClaims.A_claim_is_code…`). Forwarding a library's doc comments with
  `<ProofmarkDocProject>` runs that library's claims in your CI, with your tokens, as running its tests would. Forward
  only libraries whose code you would run.
- **Runtime evaluator.** One evaluator serves both the Data and Closed tiers.
  - **Host access:** it can't reach files, the network, processes, the environment, reflection, the wall clock or
    randomness. `src/Proofmark.Cel/BannedSymbols.txt` makes each one a build error (RS0030) in Proofmark.Cel,
    Proofmark.Scenarios and Proofmark.Hosting. `HostCapabilities` pins the two host touches it does make, each to one
    file: the time-zone database, read in `Values/Time.cs` for named zones such as `getHours('Australia/Sydney')`, and a
    stopwatch in `Evaluation/Evaluator.cs`, which meters patterns and never reaches a value.
  - **Steps:** a run stops past its step limit (PM0318). Every function pays a step for each item and character it is
    given. The exceptions read a fixed part: an index pays for its key; `size` of a list or map, `dyn`, `type` and the
    optionals pay nothing more. `+` pays for what it builds, and `==` for the smaller side.
  - **Size:** a value the run builds may hold no more than the step limit. Shared items count each time they appear.
  - **Depth:** expressions and values both stop at 250 levels (PM0317), so nothing that walks a value can overflow the
    stack.
  - **Patterns:** all of a run's patterns share one second (PM0311). On .NET 7 and later they use the non-backtracking
    engine, which takes linear time and, like RE2, refuses backreferences and lookarounds.

  Not yet: the Closed tier as a separate mode with its own limits (Pipeline, "Evaluate").
- **Hosts.** A source map carries a host document's path as text and opens nothing; `HostCapabilities` and the shared
  banned list hold that. The only YAML host is the test host under `tests/`, so no YAML parser ships.
- **Consumer build.** The `Proofmark.Testing` package's MSBuild files declare items, and call only the consumer's own
  `<ProofmarkDocProject>` projects. They run no command, download nothing and write no file (`ConsumerBuildGate`).
  `<ProofmarkClaimSeverity>warning</ProofmarkClaimSeverity>` adds the package's own globalconfig, which only sets the
  claim codes' severity to warning; CS8785 stays an error.
- **CI and supply chain.** Every action is pinned by commit SHA. Checkouts don't persist credentials, and permissions
  start at `{}` with each job granted the least it needs. No workflow runs on `pull_request_target` or `workflow_run`.
  `security.yml` runs these checks on pull requests, on main and weekly:
  - CodeQL, over C# and the workflows;
  - zizmor, with its online audits;
  - known-vulnerable packages: `dotnet list package --vulnerable`, which reads Paket's restore output, unlike GitHub's
    dependency graph;
  - gitleaks, over the whole history.

## Findings

Severity is rated by the boundary crossed, not by the bug alone. "Verified by" names the test that failed before the
fix and passes after it, or the command that shows an open finding. The `generator` fuzz target (`tests/Proofmark.Fuzz`)
checks the generator's promises on random claim blocks.

| Id | Surface | Severity | Finding | Verified by | Status |
|---|---|---|---|---|---|
| EV-1 | evaluator | high | `[[0]].map(a, [a, a])…` doubled a value in a few steps; comparing two of them took 2.7 s at 24 levels (735 characters, 1,000-step limit), doubling with every level. | `BoundedEvaluation.A_value_that_shares_its_items_may_hold_no_more_than_the_step_limit` | fixed |
| EV-2 | evaluator | medium | Most functions cost one step whatever they read: `==`, `in`, `contains`, `size(s)`, conversions, map lookups and `timestamp(s)`. A loop over a 400,000-character bound string took 0.3–2.6 s within a few thousand steps. | `…Every_function_pays_for_each_character_and_item_it_is_given`, `…Comparing_or_searching…` | fixed |
| EV-3 | evaluator | high | Each `matches` had its own second on a backtracking engine, so five slow patterns took 5 s within 1,000 steps. | `…All_of_a_runs_patterns_share_one_time_limit…`, `ValueOperations.Patterns_run_in_linear_time…` | fixed |
| EV-4 | evaluator | low | A quoted error value is cut to 60 characters after it is written out whole: `{}[s]` in a loop wrote all of `s` every turn. Charging the lookup for its key bounds this work by the steps. | `…Every_function_pays…` (`{}[s] == 1`) | fixed |
| EV-5 | evaluator | info | Named time zones read the host's database, so a rule's answer can differ between hosts. | `HostCapabilities` | explicit; injection is a decision |
| EV-6 | evaluator | medium | A bound value 100,000 levels deep made `==` overflow the stack, which ends the process. | `…A_value_nested_deeper_than_an_expression_may_nest_is_PM0317` | fixed |
| GEN-1 | generator | low | A quoted field was written as member access: ``x.`Length - 1` `` became `x.Length - 1`. A claim can call members anyway, so the harm is a claim that reads as a map key but runs as arithmetic. | `HostileClaims.A_quoted_field_is_PM0522_never_member_access` | fixed |
| GEN-2 | generator | low | The text after `throws` went into `typeof(…)` as written, comments and all. No compiling escape was found: anything that isn't a type fails as PM0524. | `HostileClaims.A_throws_claim_…` | fixed |
| GEN-3 | generator | low | `#line` takes its file name without escapes. Backslashes were doubled, so no Windows path mapped back, and a quote in a path broke the file (CS1025). | `HostileClaims.A_line_directive_maps_back…` | fixed |
| GEN-4 | generator | medium | Definitions that each use the previous one twice doubled the C# at each line: 30 lines ran 86 s in the compiler and then threw, and a generator throw drops every test with only warning CS8785. | `Lowering.Definitions_that_each_use_the_last_twice…`; `ConsumerBuildGate` and the walking skeleton make CS8785 an error | fixed |
| GEN-5 | claim reader | low | A line of n inputs took n² time: 200,000 inputs took 37 s. | `HostileLines.A_line_of_many_inputs_is_read_once` | fixed |
| GEN-6 | generator | low | String literals passed U+2028, U+2029, bidi and zero-width characters through raw. A line separator ended the literal, and the others can make generated code read differently from what it does. | `HostileClaims.A_literal_escapes_exactly…`, `…Any_text_is_one_string_literal…` (CsCheck) | fixed |
| HOST-1 | hosts | info | Source maps and host documents open no file; the YAML host is test-only. | `HostCapabilities`, `BannedSymbols.txt` | holds |
| PKG-1 | package | info | The packed `.targets` run no command, download or write. | `ConsumerBuildGate` | holds |
| CI-1 | release | medium | The `release` environment has no protection rules or branch policy, and the main-only check lives in the YAML a branch could edit. Staged packages still need nuget.org 2FA to go public. | `gh api repos/rtkelly-labs/Proofmark/environments/release` | open (settings) |
| CI-2 | release | low | The `release-verify` environment the workflow names doesn't exist, so its approval isn't enforced. | `gh api repos/rtkelly-labs/Proofmark/environments --jq '.environments[].name'` | open (settings) |
| CI-3 | repo | medium | Secret scanning, push protection, Dependabot security updates and required SHA pinning are off. | `gh api repos/rtkelly-labs/Proofmark --jq .security_and_analysis` | open (settings) |
| CI-4 | repo | low | The ruleset requires a `build` check that no job reports, and it allows merge and rebase as well as squash. | `gh api repos/rtkelly-labs/Proofmark/rulesets/29636582` | open (settings) |
| CI-5, CI-6 | workflows | low | A mislabelled pin comment; `pr-title.yml` had no permission comments, concurrency or timeout. | zizmor (auditor) | fixed |
| CI-9 | workflows | low | The read-only `PAKET_GITHUB_TOKEN` is visible to third-party actions in the same job. | review | accepted |
| CI-10 | workflows | low | `setup-uv` floated to the latest uv; it is now pinned. The dotnet tools are pinned by version but not by hash. | review | uv fixed; tool hashes open |
| CI-7, CI-8, CI-11 to CI-14 | supply chain | none | No template injection, `pull_request_target`, artifact or cache poisoning path, known-vulnerable package (OSV, 88 locked packages) or secret in the history (gitleaks, 781 commits). | zizmor, OSV, gitleaks | none found |

Tools: zizmor 1.33.1, gitleaks 8.30.1, osv-scanner 2.7.1 with the OSV batch API, and actionlint 1.7.12. Semgrep's
C# rules were not run. The weekly `security.yml` schedule has not run yet; its jobs passed on a pull request.
