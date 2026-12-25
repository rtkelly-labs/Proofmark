# The proofmark command line

`proofmark` checks, lays out, measures, shortens, explains and profiles a project's claims from the terminal or CI: a NativeAOT
executable in `src/Proofmark.Tool`. It also runs claims against code in [other languages](./18-backends.md).

## check

Each project is built, and every [PMxxxx](./12-errors.md) its claims get prints as the IDE shows it:

```bash from tests/Proofmark.Tool.Tests/Docs/check.transcript
$ proofmark check Lib.Tests/Lib.Tests.csproj
Lib.Tests/claims/calc.claims:4:23: warning PM0520: 'Twice' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]
Lib/Calc.cs:8:27: warning PM0520: 'Sum' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]
0 errors, 2 warnings; 1 project built, 0 files parsed, not bound
# exit 0
```

A `.claims` or `.cs` file is checked through the project that builds it, and prints only its own diagnostics:

```bash from tests/Proofmark.Tool.Tests/Docs/check.transcript
$ proofmark check Lib.Tests/claims/calc.claims
Lib.Tests/claims/calc.claims:4:23: warning PM0520: 'Twice' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]
0 errors, 1 warning; 1 project built, 0 files parsed, not bound
# exit 0
```

`--no-build` parses each line without binding it, and says so:

```bash from tests/Proofmark.Tool.Tests/Docs/check.transcript
$ proofmark check claims/calc.claims --no-build
claims/calc.claims:5:6: error PM0628: 'two' is already defined at 4:6; give each definition its own name (parsed, not bound)
claims/calc.claims:7:5: error PM0530: '2 plus 3 is 5' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment (parsed, not bound)
claims/calc.claims:8:17: error PM0620: a claim has one call under test, but this one has 2 '--'; chain the calls in one operation, or move setup into a given (parsed, not bound)
3 errors, 0 warnings; 0 projects built, 1 file parsed, not bound
# exit 1
```

A Markdown page's `claims` fences are parsed, never bound, and `--format json` gives the same diagnostics as data:

```bash from tests/Proofmark.Tool.Tests/Docs/check.transcript
$ proofmark check docs/guide.md --format json
{
  "diagnostics": [
    {
      "file": "docs/guide.md",
      "line": 10,
      "column": 5,
      "severity": "error",
      "code": "PM0530",
      "message": "'2, 3 -- Add( --> 5' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment",
      "bound": false
    }
  ],
  "errors": 1,
  "warnings": 0,
  "built": [],
  "parsed": [
    "docs/guide.md"
  ]
}
# exit 1
```

Its options:

```bash from src/Proofmark.Tool/Commands/CheckCommand.cs
Options:
  --no-build                 Parse only: no build, so every result is "parsed, not bound".
  --format text|json         Output format (default text).
  -c, --configuration <c>    The build configuration.
  -f, --framework <tfm>      Build one target framework.
  -p:Name=Value              An MSBuild property for the build, such as -p:ProofmarkPackageVersion=1.2.3.

Exit code: 0 when no diagnostic is an error, 1 when one is, 2 for a usage error.
```

## format

`format` lays out `.claims` files canonically, without a build, and changes no claim:

```claims from tests/Proofmark.Tool.Tests/Docs/examples/layout/messy.claims
using Lib.Text
using Lib
Lib.Calc.Add
  1,2 -- Add() --> 3
   two, 2 ── Add() ──▶ 4      given two == 2
  (two=2)
# with a zero
  0 , 0 --  Add()  --> 0
Lib.Calc.Zero


    Zero --> 0
```

becomes this, each claim's arrows spaced and each definition above its section's claims; a line that doesn't parse would keep its text:

```claims from tests/Proofmark.Tool.Tests/Docs/examples/layout/tidy.claims
using Lib
using Lib.Text

Lib.Calc.Add
    (two = 2)
    1, 2 -- Add() --> 3
    two, 2 -- Add() --> 4    given two == 2
# with a zero
    0, 0 -- Add() --> 0

Lib.Calc.Zero
    Zero --> 0
```

`--check` changes nothing and names each file that isn't laid out canonically, for CI:

```bash from tests/Proofmark.Tool.Tests/Docs/format.transcript
$ proofmark format layout --check
layout/messy.claims
1 of 2 files not laid out canonically
# exit 1
```

## measure

`measure` scores each claim line and file for how much a reader must hold, without a build. Noise counts the types a
claim writes that the binder could find alone:

```bash from tests/Proofmark.Tool.Tests/Docs/measure.transcript
$ proofmark measure layout/tidy.claims
file                claims  tokens  mean score  line noise  header noise  noise/claim
layout/tidy.claims       4      30         1.2           0             0         0.00
1 file, 4 claims, line noise 0, header noise 0 (no --docs: no overloads or package types known)
# exit 0
```

`--lines` gives a row per claim line. A line's score adds these terms:

```csharp from src/Proofmark.Tool/Measuring/Measures.cs
(tokens.Count / 10.0)
+ (2 * Math.Max(depth - 2, 0))
+ (3 * lambdas)
+ (3 * Math.Max(lambdaDepth - 1, 0))
+ typeMentions
+ (2 * definitionsUsed)
+ (4 * free.Count)
+ (2 * Math.Log2(Math.Max(sameCount, 1)))
+ (2 * typeParameters)
+ (2 * openLiterals)
+ (3 * lineNoise);
```

`--docs <file.xml>` reads a package's XML documentation for its type names and overloads; without it, a run says so.
`--import` adds a namespace the claims import, and `--format json` gives every measure as data.

## optimise

`optimise` drops what a claim need not write:

| Rule | Drops | Before | After |
|---|---|---|---|
| R1 | a namespace the claims import | `throws Lib.Text.BadInput` | `throws BadInput` |
| R2 | the type before the header's member | `Calc.Parse("1")` | `Parse("1")` |
| R3 | the header's types its claims don't need | `Lib.Calc.Parse(string)` | `Lib.Calc.Parse` |

```claims from tests/Proofmark.Tool.Tests/Docs/examples/Lib.Tests/claims/parse.claims
using Lib.Text

Lib.Calc.Parse(string)
    Calc.Parse("1") --> 1
    Calc.Parse("x") --> throws Lib.Text.BadInput
```

A rewrite is kept only if its claims bind the same members, and nothing is written until `--write`:

```bash from tests/Proofmark.Tool.Tests/Docs/optimise.transcript
$ proofmark optimise Lib.Tests/claims/parse.claims
Lib.Tests/claims/parse.claims:3: R3 writes 'Lib.Calc.Parse' for 'Lib.Calc.Parse(string)'
Lib.Tests/claims/parse.claims:4: R2 drops 'Calc.'
Lib.Tests/claims/parse.claims:5: R2 drops 'Calc.', R1 drops 'Lib.Text.'
3 lines bind the same when rewritten (--write applies them); 0 not rewritten
# exit 0
```

Without a build, each rewrite is listed unproven:

```bash from tests/Proofmark.Tool.Tests/Docs/optimise.transcript
$ proofmark optimise Lib.Tests/claims/parse.claims --no-build
Lib.Tests/claims/parse.claims:4: R2 drops 'Calc.': not proven (--no-build)
Lib.Tests/claims/parse.claims:5: R2 drops 'Calc.', R1 drops 'Lib.Text.': not proven (--no-build)
0 lines bind the same when rewritten; 2 not rewritten
# exit 0
```

Its options:

```bash from src/Proofmark.Tool/Commands/OptimiseCommand.cs
Options:
  --write                    Rewrite the files with the rewrites that bind the same.
  --no-build                 List the rewrites unproven: no build, so no --write.
  --docs <file.xml>          A package's XML documentation (repeatable), as for measure.
  --import <namespace>       A namespace the claims import (repeatable), as for measure.
  -c, --configuration <c>    The build configuration.
  -f, --framework <tfm>      Build one target framework (default: the project's first).
  -p:Name=Value              An MSBuild property for the build.

Exit code: 0, 1 when a project does not build, 2 for a usage error.
```

## explain

`explain` gives a code's entry in the [error catalogue](./12-errors.md): its section, each example with its message, and
the pages that explain it:

```bash from tests/Proofmark.Tool.Tests/Docs/explain.transcript
$ proofmark explain PM0529
PM0529: Claims bound to their members (PM0520–PM0534)
  Build errors at a claim's line (Proofmark.Testing); a refused claim is left out of the tests, so no CSxxxx reaches the user. Examples document static int Add(int a, int b) in Calc.
  example    a .claims file header T:Lib.Calc
  message    'T:Lib.Calc' names a type; a claims file names a member, the type then its name, such as Calc.Add
  see        Claims files (docs/04-claims-files.md), Names (docs/05-names.md), Outcomes (docs/06-outcomes.md), Binding (docs/07-binding.md)
# exit 0
```

Given `file:line`, it says what a line of a `.claims` file is. For a claim it names the parts, the header's documented
overloads (with `--docs`) and every PMxxxx at the line. It also shows what the claim's compiled test calls: the header's
member, the type arguments C# inferred for it, and every other member and type the test names. `--no-build` parses the
line only:

```bash from tests/Proofmark.Tool.Tests/Docs/explain.transcript
$ proofmark explain Lib.Tests/claims/first.claims:3
Lib.Tests/claims/first.claims:3: a claim on Lib.Seq.First
  inputs     [1, 2]
  call       First()
  outcome    1
  binds      Lib.Seq::First`1(System.Collections.Generic.IEnumerable`1<!!0>):!!0<System.Int32>
  inferred   !!0 = System.Int32
  also       System.Int32
# exit 0
```

`!!0` is the method's first type parameter, as IL names it.

## run and conform

`run` runs claims against code in another language. The command after `--` starts that language's
[backend](./18-backends.md), which finds and calls the members the claims name:

```bash from backends/python/transcript/run.transcript
$ proofmark run ../example/shop.claims -- python3 -m proofmark example/shop.py
8 claims in 1 file: 8 passed, 0 failed, 0 refused
# exit 0
```

A source file or a page is run for the claims in its comments or fences, as
[Claims in comments and pages](./18-backends.md#claims-in-comments-and-pages) says.

Each claim that does not pass is an error at its line, failed when it ran and refused when it can't run as written:

```bash from backends/python/transcript/run.transcript
$ proofmark run transcript/broken.claims -- python3 -m proofmark example/shop.py
transcript/broken.claims:3:5: error PM0501: "tea" -- price() --> 300 does not hold: it gave 250
transcript/broken.claims:4:5: error PM1005: (3) does not fit Shop.price(name: string) -> int: 'name' is string, not 3
transcript/broken.claims:5:5: error PM1004: the Python backend has no member 'cost'; a claim here runs Shop.price
3 claims in 1 file: 0 passed, 1 failed, 2 refused
# exit 1
```

Its options:

```bash from src/Proofmark.Tool/Commands/RunCommand.cs
Options:
  --timeout <seconds>    The most time one call may take (default 10); a call past it fails its claim.
  --minimum <count>      The fewest claims that must run (default 1), so a block no longer read as one is noticed.
  --format text|json     Output format (default text): json gives every claim's result, for a test runner.

Exit code: 0 when every claim holds, 1 when one doesn't or too few ran, 2 for a usage error.
```

What the code under test prints goes to standard error, so the output is only the results.

`conform` checks a backend itself, against the kit in `backends/conformance`: 77 claims that must hold, and 28 that must
not, each with the code it is refused or fails with. A backend that passes everything does not conform.

```bash from src/Proofmark.Tool/Commands/ConformCommand.cs
Options:
  --timeout <seconds>    The most time one call may take (default 2); the kit has a call that never returns.

Exit code: 0 when the backend conforms, 1 when it doesn't, 2 for a usage error.
```

## profile and flamegraph

`profile` runs each project's tests with Proofmark.Testing's claim timings on and lists the slowest claims. Each column
is the mean of `--runs` runs, in microseconds. Parse is the tool's own parse of the line, call is the member's call
with its inputs, and check is the outcome's comparison and verdict:

```bash from tests/Proofmark.Tool.Tests/Docs/profile.transcript
$ proofmark profile Lib.Tests --top 3
claim                            runs  parse µs  call µs  check µs  total µs
Lib.Tests/claims/parse.claims:5     1       2.0    950.0      40.0     992.0
Lib.Tests/claims/parse.claims:4     1       2.0    230.0      18.0     250.0
Lib.Tests/claims/calc.claims:3      1       2.0     41.0      12.0      55.0
the 3 slowest of 4 claims; in all, call 1.3 ms, check 0.1 ms per run
Lib.Tests/Lib.Tests.csproj: 4 claims timed over 1 run on net11.0
# exit 0
```

The tests run with `dotnet test --project` on one framework, the project's first unless `-f` names one. They build
the project where it is, as `dotnet test` does. Each run is a fresh test process, so a claim's first call includes
the JIT's work. Binding times will come from the generator.

`flamegraph` draws the same times:

```bash from src/Proofmark.Tool/Commands/FlamegraphCommand.cs
proofmark flamegraph <paths> -o <out.svg|out.json> [options]

Paths: as for profile. Needs a build: the tests run as profile runs them.
Each claim is a stack, its project, its source (a .claims file or a documentation ID), its header and its line,
over its parse, call and check, each the mean of the runs in microseconds; a frame's width is the time under it.
A .svg file opens in a browser, each frame's title its time and share; a .json file is a speedscope profile
(open it at https://www.speedscope.app).
```
