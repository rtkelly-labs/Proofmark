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

The member's name at the margin, its type then the member, and its claims indented under it; a `using` line imports
the type's namespace:

```claims
using Lib

Calc.Add
    2, 3 -- Add() --> 5
    -1, 1 -- Add() --> 0
```

## Constructors, properties and conversions

A constructor is its type with parentheses, a property its name, and an operator or conversion as C# declares it:

```claims
using Lib

Box(_)
    Box(3) -- ToString() --> "Box { Value = 3 }"

Box.Value
    Box(3) -- Value --> 3

Box.implicit operator Box
    3 --> Box(3)
```

## Overloads and holes

Each claim calls the overload its arguments fit. When more than one fits, holes narrow the header: `Batch(_, _)`
takes the two-parameter overloads, `Batch(_, int, _)` fixes a parameter's type, `Batch[_, _](_, _)` the type
parameters, and `IPattern[_].Parse` a generic type. A qualified name, `Lib.Calc.Add`, picks between namespaces;
`Instant.IComparable.CompareTo` names an explicit implementation. A documentation ID, `M:Lib.Calc.Add(System.Int32,System.Int32)`,
still names its one member, as tooling writes it.

## Definitions and comments

A definition on its own line is in scope for the block's claims; a blank line or a `#` line is skipped:

```claims
# Lib's arithmetic, claimed from outside.
Lib.Calc.Add
    (two = 2)

    # a note
    1, two -- Add() --> 3
```

## No prose

An indented line that is neither a claim nor a definition is PM0530, so no claim silently checks nothing:

```claims refuses PM0530
Lib.Calc.Add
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
PM0529 '2, 3 -- Add() --> 5' is under no member; put the member's name above it at the margin, such as Calc.Add
PM0529 'T:Lib.Calc' names a type; a claims file names a member, the type then its name, such as Calc.Add
PM0529 'F:Lib.Calc.Zero' names a field or an event, which a claim can't call; name a method or a property, such as Calc.Add
```

Every other code is the doc claims' own; see [12-errors.md](./12-errors.md).

## Names

A claim's names, and a file's `using` lines, are in [05-names.md](./05-names.md).

## Caching

Each `.claims` file is its own pipeline input: an edit to one file reads that file again and no other, an edit to the
test project's code reads none, and an edit that leaves a file's members equal (trailing spaces, a blank line after
the last claim) adds no test again. Binding itself runs once per compilation over every member, as for doc claims.
