# Real packages

Real libraries' claims, run by the packed `Proofmark.Testing` exactly as a user runs theirs, each against a pinned
scoreboard. This is a regression suite beside the samples: the samples show what Proofmark does, and these show what it
does to code nobody wrote for it.

```bash
dotnet run eng/build.cs -- --target=RealPackages [--member=Resultful]
PROOFMARK_UPDATE_PARITY=1 dotnet run eng/build.cs -- --target=RealPackages   # re-pin every scoreboard
```

A member is one of two kinds:

- **Doc claims in the library's own source.** The library is fetched at a pinned commit into
  `artifacts/realpackages/<member>/` (nothing is vendored), and its docs can be rewritten by a scripted step.
- **Claims in `.claims` files, about a published package we don't own** ([docs/04-claims-files.md](../docs/04-claims-files.md)).
  The claims live in the member's folder, and its consumer references the package at an exact version.

The target packs `Proofmark.Testing` and copies this folder out of the repository. For each member it then:

1. fetches the library, if the member has one;
2. builds the consumer project;
3. runs its tests;
4. compares the result with `scoreboard.txt`.

CI (`.github/workflows/real-packages.yml`) runs it weekly, on dispatch, and on a pull request that is labelled
`real-packages` or changes `realpackages/` or the parity `.claims` files the Resultful rewrite reads. It fetches
external code, so it does not run on every pull request.

## Members

| Member | Pinned | Claim lines | Refused | Run | Passing | PM0501 |
|---|---|---|---|---|---|---|
| [Resultful](Resultful/) | `Resultful/Resultful` at `6d71010` (draft PR #107; `main` has no claims yet) | 1,169 | 774 | 395 | 389 | 6 |
| [NodaTime](NodaTime/README.md) | the `NodaTime` and `NodaTime.Testing` 3.3.7 packages (TZDB 2026f); claims from NodaTime.Test at `a0daa7b` | 2,749 | 0 | 2,749 | 2,747 | 2 |
| [MoreLINQ](MoreLINQ/README.md) | the `morelinq` 4.4.0 package; claims from MoreLinq.Test at `v4.4.0` (`6d97c3b`) | 192 | 33 | 159 | 159 | 0 |

## The scoreboard

`<member>/scoreboard.txt` is in ParityLadder's format. It holds:

- **The rung counts:**
  - claim lines: doc or `.claims` lines holding the outcome arrow
  - refused
  - parsed
  - bound
  - compiled
  - ran
  - passing
  - failing with PM0501
  - failing otherwise
  - neither refused nor run: a claim the build skips without a code; since every skipped claim says why (PM0533 for one
    that uses a refused definition), this stays at 0
  - other lines refused: definitions and headers
- **The claim lines refused by each code.**
- **For a `.claims` member, a count table per file:** one file per type or text pattern for NodaTime, one per operator for MoreLINQ.
- **Every claim that ran,** keyed by its member's doc ID and line; a `.claims` claim's key names its file too
  (`doc ID@File:line`), since one member can be claimed in more than one file.

A packed build does not report the parsed, bound and compiled rungs. So each refused claim line counts against the
earliest rung its codes belong to:

| Rung | Codes |
|---|---|
| binding | PM0520–PM0523, PM0525, PM0526, PM0529, PM0532, PM0533 |
| compiling | PM0524, PM0527, PM0528, PM0531 |
| parsing | every other code |

For Resultful this reproduces the in-process corpus exactly: 1,103 parsed, 838 bound, 395 compiled and 389 passing
(`tests/Proofmark.Generator.Tests/Parity/resultful.corpus.txt`).

These things fail the run:

- the claim lines found differ from the pin, which means the claims, the source or the rewrite changed;
- parsed, bound, compiled, ran or passing falls;
- more claim lines are neither refused nor run;
- a claim that passed no longer passes.

Claims are compared by doc ID and text, not by line. A line inserted above a claim therefore moves no claim, though
the scoreboard still needs re-pinning for the new lines.

Anything else that moved is shown in the job summary. On a scheduled or dispatched run it is a warning and the run
passes. On a pull request (`--strict-pin=true`) it fails too, so the engine change that moved it re-pins with
`PROOFMARK_UPDATE_PARITY=1` in the same pull request.

## Severity

Real claims include some Proofmark can't run yet, and each of those is a build error by default. Each consumer sets
`<ProofmarkClaimSeverity>warning</ProofmarkClaimSeverity>`, as a user adopting gradually does, so those claims are
reported and counted while the rest still compile and run. CS8785, a generator that throws, stays an error.

## Adding a member

1. **Pin.** Make a folder `<Member>/` with a `member.json` of one of two kinds.

   For doc claims in a library's source, fetched at a commit:

   ```json
   {
     "repository": "https://github.com/<owner>/<repo>.git",
     "commit": "<the full 40-character SHA>",
     "project": "src/<Lib>/<Lib>.csproj",
     "rewrite": { "from": "<raw lines file>", "to": "<rewritten lines file>", "lines": 0 }
   }
   ```

   - The repository must be public: the fetch is anonymous, and no secret is used.
   - The commit must be a full SHA, so a moved branch or tag can't change what runs.

   For `.claims` files about published packages:

   ```json
   { "packages": { "<Package>": "<exact version>" }, "claims": "claims" }
   ```

   The consumer must reference each package at exactly that version, as `Version="[x.y.z]"`; the target checks it.
2. **Rewrite (optional, doc claims only).** The rewrite is a line map.
   - `from` and `to` are files in this repository whose four-space-indented lines pair one for one.
   - Each doc line (`/// ` then the line, XML-escaped) that reads as a `from` line becomes its `to` line.
   - `lines` pins how many doc lines change, so a rewrite that silently stops applying fails.
   - Resultful uses the parity suite's pair: `resultful.raw.claims` becomes `resultful.claims`. That is the agreed
     ASCII-arrow and call-syntax rewrite, so the two scoreboards agree.
   - Leave `rewrite` out when the docs are already in Proofmark's notation.
3. **Consumer and registration.** Copy a consumer project as `<Member>.Claims.csproj`. Both are net10.0 on xUnit v3 and
   MTP with `<ProofmarkClaimSeverity>warning</ProofmarkClaimSeverity>`.
   - `Resultful/Resultful.Claims.csproj` takes the library as both `ProjectReference` and `<ProofmarkDocProject>`,
     through `$(RealPackageProject)`.
   - `NodaTime/NodaTime.Claims.csproj` takes `PackageReference`s and `<ProofmarkClaimsFile Include="claims/*.claims" />`.

   Then write the vocabulary its claims use in a `Registration.cs`, as a user would:
   - `[assembly: ProofmarkNamespace("...")]` for each library namespace whose types the claims name bare;
   - `[assembly: ProofmarkFunctions(typeof(...))]` for other classes whose static members the claims call;
   - a static class for any tag the library has no member for (Resultful's `None` and `Unit`);
   - a `[ProofmarkProjection]` for any type without value equality (Resultful's `VoidResult`).
4. **Claims from someone else's tests.** Keep each test's name as a `# test` line above its claims. List the tests
   that are not claims, with reasons, as NodaTime's `untranslated.txt` does. Include the source's license if you
   quote it.
5. **Scoreboard.** Run the target with `--member=<Member>` and `PROOFMARK_UPDATE_PARITY=1`, read the
   `scoreboard.txt` it writes, then add a row to the table above. A large PM0520 count usually means the registration
   is missing.
