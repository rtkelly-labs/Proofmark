# Getting started

Proofmark.Testing turns the claims in a library's doc comments into xUnit v3 tests, in a test project you add.

## A test project

`$(ProofmarkPackageVersion)` stands for the Proofmark.Testing version you install:

```xml from tests/Skeleton/Lib.Tests/Lib.Tests.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="xunit.v3.mtp-v2" Version="4.0.3" />
    <PackageReference Include="Proofmark.Testing" Version="$(ProofmarkPackageVersion)" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\Lib\Lib.csproj" />
    <ProofmarkDocProject Include="..\Lib\Lib.csproj" />
  </ItemGroup>
</Project>
```

`<ProofmarkDocProject>` forwards the library's sources to the generator, so every diagnostic and failure points at
the library's own doc line; nothing is added to the library. A multi-targeted library is read once.

## A first claim

A claim in a member's `<code>` block is a test:

```csharp
namespace Lib;

public static class Calc
{
    /// <summary>The sum of two numbers.</summary>
    /// <code>
    /// 2, 3 -- Add() --> 5
    /// </code>
    public static int Add(int a, int b) => a + b;
}
```

## Running the tests

The tests run on Microsoft.Testing.Platform (MTP). With this in the repository's `global.json`, `dotnet test --project
Lib.Tests` runs them:

```json from tests/Skeleton/global.json
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

A repository still on VSTest (no `test` block) runs them another way, on the .NET 10 SDK and later:

| Command | Result |
|---|---|
| `dotnet run --project Lib.Tests/Lib.Tests.csproj` | runs the tests: `succeeded: 1` |
| `Lib.Tests/bin/Debug/net10.0/Lib.Tests` | runs the tests |
| `dotnet test --project Lib.Tests/Lib.Tests.csproj` | `MSBUILD : error MSB1001: Unknown switch.` |
| `dotnet test Lib.Tests/Lib.Tests.csproj` | `error : Testing with VSTest target is no longer supported by Microsoft.Testing.Platform on .NET 10 SDK and later.` |

The `global.json` switch is repository-wide: once it names MTP, `dotnet test` refuses every project still on VSTest,
so each NUnit or MSTest project moves to its framework's MTP runner first.

## A claim that does not hold

It fails its test with PM0501, at its doc line:

```csharp fails
public static class Calc
{
    /// <code>2, 3 -- Add() --> 6</code>
    public static int Add(int a, int b) => a + b;
}
```

```text
PM0501 2, 3 -- Add() --> 6 does not hold: it gave 5
```

## A claim that can't become a test

It is a build error at its doc line:

```csharp refuses PM0520
public static class Calc
{
    /// <code>Ten, 5 -- Add() --> 15</code>
    public static int Add(int a, int b) => a + b;
}
```

```text
PM0520 'Ten' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]
```

## Registering names

A claim names its lambda parameters, its block's definitions, the documented member, and the public static members of
the classes the test project registers. Registering a class gives claims `Ten`:

```csharp
[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tests.Numbers))]

namespace Lib.Tests;

public static class Numbers
{
    public static int Ten => 10;
}
```

```csharp
public static class Totals
{
    /// <code>Ten, 5 -- Sum() --> 15</code>
    public static int Sum(int a, int b) => a + b;
}
```

A `[ProofmarkProjection]` method says how claims compare a type whose own `Equals` doesn't compare by value. Resultful's
registration has both tags and projections:

```csharp from tests/Proofmark.Generator.Tests/Parity/ResultfulWorkload.cs
[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Resultful.Option), typeof(Resultful.Result), typeof(Corpus.ResultfulTags))]

namespace Corpus
{
    /// <summary>The tags Resultful's claims use that Resultful has no static member for.</summary>
    public static class ResultfulTags
    {
        public static OneOf.Types.None None => default;

        public static Resultful.Unit Unit => Resultful.Unit.Value;

        /// <summary>A Result compares as ("Ok", its value) or ("Fail", its errors): its own Equals compares the errors by reference.</summary>
        [Proofmark.Testing.ProofmarkProjection]
        public static object CompareAs<T>(Resultful.Result<T> result) => result.Match<object>(value => ("Ok", value), errors => ("Fail", System.Linq.Enumerable.ToList(errors)));
    }
}
```

## Central package management

The versions move to `Directory.Packages.props`:

```xml from tests/SkeletonCpm/Directory.Packages.props
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="xunit.v3.mtp-v2" Version="4.0.3" />
    <PackageVersion Include="Proofmark.Testing" Version="$(ProofmarkPackageVersion)" />
  </ItemGroup>
</Project>
```

and the test project's references lose theirs:

```xml from tests/SkeletonCpm/Lib.Tests/Lib.Tests.csproj
<PackageReference Include="xunit.v3.mtp-v2" />
<PackageReference Include="Proofmark.Testing" />
```

## Adopting gradually

While a library works through its first diagnostics, `<ProofmarkClaimSeverity>warning</ProofmarkClaimSeverity>` in the
test project makes the claims that bind build and run and the rest warnings, even under `TreatWarningsAsErrors`.

A projection's shape (PM0526), PM07xx–PM09xx and CS8785 stay errors, and when no claim binds the run fails with exit
code 8, `Zero tests ran`. Every code is in [12-errors.md](./12-errors.md).
