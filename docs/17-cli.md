# The proofmark command line

`proofmark` checks and lays out a project's claims from the terminal or CI: a NativeAOT executable in `src/Proofmark.Tool`.

## check

Each project is built, and every PMxxxx its claims get prints as the IDE shows it:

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
claims/calc.claims:8:1: error PM0529: 'T:Lib.Calc' names a type; a claims file names a method (M:) or a property (P:), such as M:Lib.Calc.Add(System.Int32,System.Int32) (parsed, not bound)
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

`format` lays out `.claims` files canonically and changes no claim. It needs no build. This file:

```claims from tests/Proofmark.Tool.Tests/Docs/examples/layout/messy.claims
using Lib.Text
using Lib
M:Lib.Calc.Add(System.Int32,System.Int32)
  1,2 -- Add() --> 3
   two, 2 ── Add() ──▶ 4      given two == 2
  (two=2)
# with a zero
  0 , 0 --  Add()  --> 0
P:Lib.Calc.Zero


    Zero --> 0
```

becomes this:

```claims from tests/Proofmark.Tool.Tests/Docs/examples/layout/tidy.claims
using Lib
using Lib.Text

M:Lib.Calc.Add(System.Int32,System.Int32)
    (two = 2)
    1, 2 -- Add() --> 3
    two, 2 -- Add() --> 4    given two == 2
# with a zero
    0, 0 -- Add() --> 0

P:Lib.Calc.Zero
    Zero --> 0
```

The using lines are sorted. Each claim gets one space around its arrows, four spaces before each note, and the ASCII
arrows. A definition reads `(name = value)` and moves above the claims of its section; a comment at the margin starts a
new section, so it stays where it is. Bodies are indented four spaces, and one blank line separates blocks. A line that
doesn't parse keeps its text.

`--check` changes nothing. It names each file that isn't laid out canonically, for CI:

```bash from tests/Proofmark.Tool.Tests/Docs/format.transcript
$ proofmark format layout --check
layout/messy.claims
1 of 2 files not laid out canonically
# exit 1
```
