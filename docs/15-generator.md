# Generator

When the test project builds, the generator turns each claim into an xUnit v3 test.

## A claim's test

This library:

```csharp from tests/Proofmark.Generator.Tests/Docs/examples/generator/Calc.cs.txt
namespace Lib;

public static class Calc
{
    /// <code>
    /// 2, 3 -- Add() --> 5
    /// -1, 1 -- Add() --> 0
    /// </code>
    public static int Add(int a, int b) => a + b;
}
```

gets one class per member and one test per claim:

```csharp from tests/Proofmark.Generator.Tests/Docs/examples/generator/Calc_Add_Claims.g.cs.txt
namespace Proofmark.Claims
{
    public sealed class Calc_Add_Claims
    {
        [global::Xunit.Fact(DisplayName = "2, 3 -- Add() --> 5")]
        public async global::System.Threading.Tasks.Task Line_6()
        {
#line 6 "/lib/Lib.cs"
            checked
#line 6 "/lib/Lib.cs"
            {
#line 6 "/lib/Lib.cs"
                await global::Proofmark.Testing.ClaimCheck.Of(() => global::Lib.Calc.Add(2, 3)).Gives("2, 3 -- Add() --> 5", () => 5);
#line 6 "/lib/Lib.cs"
            }
#line default
        }

        [global::Xunit.Fact(DisplayName = "-1, 1 -- Add() --> 0")]
        public async global::System.Threading.Tasks.Task Line_7()
```

| Part | Comes from |
|---|---|
| `Calc_Add_Claims` | the member's type and name |
| `Line_6` | the claim's line |
| `DisplayName` | the claim as written |
| `#line 6 "/lib/Lib.cs"` | the claim's place, so a failure, a warning and a breakpoint land on the doc comment |
| `checked` | C#'s overflow check, so arithmetic that overflows throws |

Each test also carries a key for its claim, the member and the claim's place in its doc comment. With the environment
variable `PROOFMARK_TIMINGS` naming a file, each test appends one tab-separated line to it: the key, the call's
microseconds, the check's, and the claim's line.

Building with `-p:ProofmarkTimings=true` reports how long each claim took to bind, as PM0539 at its line
([Errors](./12-errors.md#bind-timings-pm0539)).

A claim's C# warning is PM0528 at its line ([Binding](./07-binding.md)), and a claim that doesn't hold is PM0501
([Outcomes](./06-outcomes.md)).

## Caching

An edit reads again only what it touched:

| Edit | Read again |
|---|---|
| one member's doc comment | that member |
| a file with no claims added | nothing |
| a member's return type | nothing |
| a line added above a member | that member, as its place moved |
| one `.claims` file | that file |
