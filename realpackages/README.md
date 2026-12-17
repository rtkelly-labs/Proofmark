# Real packages

Real libraries' claims, run by the packed `Proofmark.Testing` exactly as a user runs theirs, each against a pinned
scoreboard. This is a regression suite beside the samples: the samples show what Proofmark does, and these show what it
does to code nobody wrote for it.

```bash
dotnet run eng/build.cs -- --target=RealPackages [--member=Resultful]
PROOFMARK_UPDATE_PARITY=1 dotnet run eng/build.cs -- --target=RealPackages   # re-pin every scoreboard
```

The target packs `Proofmark.Testing`, copies this folder out of the repository, and does the following for each member:

1. Fetches the library at its pinned commit into `artifacts/realpackages/<member>/`. Nothing is vendored.
2. Applies the member's rewrite.
3. Builds the consumer project.
4. Runs its tests and compares the result with `scoreboard.txt`.

CI (`.github/workflows/real-packages.yml`) runs it weekly, on dispatch, and on a pull request that is labelled
`real-packages` or changes `realpackages/` or the parity `.claims` files the Resultful rewrite reads. It fetches
external code, so it does not run on every pull request.

## Members

| Member | Pinned | Claim lines | Refused | Run | Passing | PM0501 |
|---|---|---|---|---|---|---|
| [Resultful](Resultful/) | `Resultful/Resultful` at `6d71010` (draft PR #107; `main` has no claims yet) | 1,169 | 657 | 512 | 433 | 79 |

## The scoreboard

`<member>/scoreboard.txt` is in ParityLadder's format. It holds:

- **The rung counts:**
  - claim lines: doc lines holding the outcome arrow
  - refused
  - parsed
  - bound
  - compiled
  - ran
  - passing
  - failing with PM0501
  - failing otherwise
- **The lines refused by each code.**
- **Every claim that ran,** keyed by its member's doc ID and doc line.

A packed build does not report the parsed, bound and compiled rungs. So each refused line counts against the earliest
rung its codes belong to:

| Rung | Codes |
|---|---|
| binding | PM0520–PM0523, PM0525, PM0526 |
| compiling | PM0524, PM0527, PM0528 |
| parsing | every other code |

For Resultful this reproduces the in-process corpus exactly: 1,103 parsed, 800 bound and 512 compiled
(`tests/Proofmark.Generator.Tests/Parity/resultful.corpus.txt`).

These things fail the run:

- the claim lines found differ from the pin, which means the source or the rewrite changed;
- parsed, bound, compiled, ran or passing falls;
- a claim that passed no longer passes.

Anything else that moved is shown in the job summary. On a scheduled or dispatched run it is a warning and the run
passes. On a pull request (`--strict-pin=true`) it fails too, so the engine change that moved it re-pins with
`PROOFMARK_UPDATE_PARITY=1` in the same pull request.

## Severity

Real docs hold claims Proofmark can't read yet, and each of those is a build error by default. The target writes
`claims.globalconfig`, which sets every code in `docs/errors.md` to warning, so the claims that do convert still
compile and run. A user adopting Proofmark on such docs today writes the same lines:
`is_global = true`, then `dotnet_diagnostic.PM0520.severity = warning` and so on. CS8785, a generator that throws,
stays an error.

## Adding a member

1. **Pin.** Make a folder `<Member>/` with a `member.json`:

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
2. **Rewrite (optional).** The rewrite is a line map.
   - `from` and `to` are files in this repository whose four-space-indented lines pair one for one.
   - Each doc line (`/// ` then the line, XML-escaped) that reads as a `from` line becomes its `to` line.
   - `lines` pins how many doc lines change, so a rewrite that silently stops applying fails.
   - Resultful uses the parity suite's pair: `resultful.raw.claims` becomes `resultful.claims`. That is the agreed
     ASCII-arrow and call-syntax rewrite, so the two scoreboards agree.
   - Leave `rewrite` out when the docs are already in Proofmark's notation.
3. **Registration.** Copy `Resultful/Resultful.Claims.csproj` as `<Member>.Claims.csproj`. It is net10.0 on xUnit v3
   and MTP, with the library as both `ProjectReference` and `<ProofmarkDocProject>` through `$(RealPackageProject)`.
   Then write the vocabulary its claims use in a `Registration.cs`, as a user would:
   - `[assembly: ProofmarkFunctions(typeof(...))]` for the static classes that define its tags and functions;
   - a static class for any tag the library has no member for (Resultful's `None` and `Unit`);
   - a `[ProofmarkProjection]` for any type without value equality (Resultful's `VoidResult`).
4. **Scoreboard.** Run the target with `--member=<Member>` and `PROOFMARK_UPDATE_PARITY=1`, read the
   `scoreboard.txt` it writes, then add a row to the table above. A large PM0520 count usually means the registration
   is missing.

### A member from a NuGet package, with claims in `.claims` files (next)

NodaTime and then MoreLINQ come next. Their claims are about a library we don't own, so they don't live in its docs.
They live in `.claims` files in the member's folder, against the published package (pm-31 adds `.claims` input). Such
a member would:

- pin a package version instead of a commit;
- reference the package from its consumer project instead of a fetched project;
- count claim lines in its `.claims` files.

The scoreboard and the gate stay the same. `member.json` and the target gain that kind when the first such member
lands.
