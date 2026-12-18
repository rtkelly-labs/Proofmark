# The proofmark command line

`proofmark` checks, lays out, measures and shortens a project's claims from the terminal or CI: a NativeAOT executable in `src/Proofmark.Tool`.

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
