# Claims files

A test project holds claims about a library it references but does not own (a NuGet package, the BCL, a vendor's
assembly) in `.claims` files. They are bound and run exactly as doc claims are, and every diagnostic, `#line` and
failure points at its `.claims` line.

## Opting in

List the files in the test project; `$(LibPackageVersion)` stands for the library version you install:

```xml from tests/Skeleton/Lib.Claims.Tests/Lib.Claims.Tests.csproj
<ItemGroup>
  <PackageReference Include="Lib" Version="$(LibPackageVersion)" />
  <ProofmarkClaimsFile Include="claims/**/*.claims" />
</ItemGroup>
```

This page's claims are about this library:

```csharp
namespace Lib;

public static class Calc
{
    public static int Add(int a, int b) => a + b;
}

public readonly record struct Box(int Value)
{
    public static implicit operator Box(int value) => new(value);
}
```

## A member's claims

A member's documentation ID at the margin, as the compiler writes it in a doc XML file; its claims indented under it:

```claims
M:Lib.Calc.Add(System.Int32,System.Int32)
    2, 3 -- Add() --> 5
    -1, 1 -- Add() --> 0
```

## Constructors, properties and conversions

`#ctor` names a constructor, `P:` a property, and `op_Implicit` a conversion, with `~` and its result type:

```claims
M:Lib.Box.#ctor(System.Int32)
    Box(3) -- ToString() --> "Box { Value = 3 }"

P:Lib.Box.Value
    Box(3) -- Value --> 3

M:Lib.Box.op_Implicit(System.Int32)~Lib.Box
    3 --> Box(3)
```

## Definitions and comments

A definition on its own line is in scope for the block's claims; a blank line or a `#` line is skipped:

```claims
# Lib's arithmetic, claimed from outside.
M:Lib.Calc.Add(System.Int32,System.Int32)
    (two = 2)

    # a note
    1, two -- Add() --> 3
```

## No prose

An indented line that is neither a claim nor a definition is PM0530, so no claim silently checks nothing:

```claims refuses PM0530
M:Lib.Calc.Add(System.Int32,System.Int32)
    # PM0530
    adds two numbers
    # PM0530
    2, 3 -> Add() -> 5
```

```text
PM0530 'adds two numbers' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment
PM0530 '2, 3 -> Add() -> 5' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment
```

## Headers that name no member

A header no referenced assembly has is PM0523:

```claims refuses PM0523
# PM0523
M:Lib.Calc.Ad(System.Int32,System.Int32)
```

```text
PM0523 M:Lib.Calc.Ad(System.Int32,System.Int32) is not in the assemblies this project references; check the package reference and the documentation ID
```

A claim under no header, and a type or field header, are PM0529:

```claims refuses PM0529
# PM0529
    2, 3 -- Add() --> 5
# PM0529
T:Lib.Calc
# PM0529
F:Lib.Calc.Zero
```

```text
PM0529 '2, 3 -- Add() --> 5' is under no member; put the member's documentation ID above it at the margin, such as M:Lib.Calc.Add(System.Int32,System.Int32)
PM0529 'T:Lib.Calc' names a type; a claims file names a method (M:) or a property (P:), such as M:Lib.Calc.Add(System.Int32,System.Int32)
PM0529 'F:Lib.Calc.Zero' names a field or an event, which a claim can't call; name a method (M:) or a property (P:), such as M:Lib.Calc.Add(System.Int32,System.Int32)
```

Every other code is the doc claims' own; see [errors.md](./errors.md).

## Names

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

## Caching

Each `.claims` file is its own pipeline input: an edit to one file reads that file again and no other, an edit to the
test project's code reads none, and an edit that leaves a file's members equal (trailing spaces, a blank line after
the last claim) adds no test again. Binding itself runs once per compilation over every member, as for doc claims.
