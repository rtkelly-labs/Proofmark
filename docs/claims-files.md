# Claims files

Doc claims live in the doc comments of the code they describe. A test project can also hold claims about a library it
references but does not own (a NuGet package, the BCL, a vendor's assembly) in standalone `.claims` files. They are
bound, lowered and run exactly as doc claims are; only where the claims come from differs.

## Opting in

Install `Proofmark.Testing` in an xUnit v3 test project, reference the library, and list the files:

```xml
<ItemGroup>
  <PackageReference Include="Lib" Version="1.2.0" />
  <ProofmarkClaimsFile Include="claims/**/*.claims" />
</ItemGroup>
```

Each file reaches the generator as an AdditionalFile marked `ProofmarkClaimsFile`. Register the helpers a claim calls
with `[assembly: ProofmarkFunctions(typeof(...))]`, as for doc claims:

```csharp
[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tests.Boxes))]

namespace Lib.Tests;

public static class Boxes
{
    public static Lib.Box B(int value) => new(value);
}
```

A claim names the documented member's own type bare (`Box(1)`, `Box.Empty`) and a registered class's types. Any other
public type is written fully qualified, `NodaTime.LocalDate(2010, 6, 19)` or `NodaTime.Duration.Zero`, and needs no
registration: the longest leading part that names a type is the type, the rest its members. `Add(a, b)`,
`LocalDate.Add(a, b)` and `NodaTime.LocalDate.Add(a, b)` are the same documented call; a qualified call of another member
is PM0531. `throws NodaTime.Text.InvalidPatternException` names its exception the same way.

Import a namespace to name its types bare: `[assembly: ProofmarkNamespace("NodaTime")]` for every claim of the project,
or a `using NodaTime.Text` line above a file's first member for that file alone. An import is C#'s `using`, not CEL's
container: it holds that namespace's types only, never its parents' or children's, and the documented member's own
namespace is never imported, though its declaring type is named bare. A name two imports hold is PM0521, which names each
qualified form; an import that names no namespace is PM0520, and a `using` line below a member is PM0529.

## Format

```text
# Lib's arithmetic, claimed from outside.
M:Lib.Calc.Add(System.Int32,System.Int32)
    2, 3 -- Add() --> 5
    1, two -- Add() --> 3    (two = 2)

M:Lib.Box.#ctor(System.Int32)
    Box(3) -- ToString() --> "Box { Value = 3 }"

P:Lib.Box.Value
    B(3) -- Value --> 3
```

- A line at the margin is a member's **documentation ID**, as the compiler writes it in a doc XML file: `M:` for a
  method, constructor (`M:Lib.Box.#ctor(System.Int32)`) or operator, `P:` for a property. It is resolved against
  every assembly the project references.
- The **indented lines** under it (spaces or a tab) are that member's claims: one block, so a definition such as
  `(two = 2)` is in scope for the block's claims. The notation is the doc claims' own.
- A **blank line**, or a `#` comment line, is skipped.
- A property claim needs a typed receiver, as a doc claim does: a literal is no `Box`, so `B(3)` gives one.
- A claims file has **no prose**: an indented line that is neither a claim nor a definition (a mistyped arrow such as
  `->`, a note) is PM0530, so no claim silently checks nothing. Put notes in `#` comments.

Every position is the file's own: a test's `#line`, a failure's stack trace (`lib.claims:line 3`) and a build
diagnostic (`claims/lib.claims(3,23): error PM0520`) point at the `.claims` line.

## Codes

| Code | When | Message |
|---|---|---|
| PM0523 | a header no referenced assembly has: `M:Lib.Calc.Ad(System.Int32,System.Int32)` | `M:Lib.Calc.Ad(System.Int32,System.Int32) is not in the assemblies this project references; check the package reference and the documentation ID` |
| PM0529 | a type, field or event header (`T:Lib.Calc`), a margin line that is no documentation ID, or a claim under no header | `'T:Lib.Calc' names a type; a claims file names a method (M:) or a property (P:), such as M:Lib.Calc.Add(System.Int32,System.Int32)` |
| PM0530 | an indented line under a header that is neither a claim nor a definition: `adds two numbers` | `'adds two numbers' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment` |

Every other code (PM0501, PM052x, PM053x, a claim's parse and type codes) is the doc claims' own; see
[errors.md](errors.md). Claims under a header that names no member are not read.

## Caching

Each `.claims` file is its own pipeline input: an edit to one file reads that file again and no other, an edit to the
test project's code reads none, and an edit that leaves a file's members equal (trailing spaces, a blank line after
the last claim) adds no test again. Binding itself runs once per compilation over every member, as for doc claims.
