# Getting started: a library's doc claims as tests

Proofmark.Testing turns the claims in a library's doc comments into xUnit v3 tests, in a test project you add. This
page is everything a library needs, in the order you meet it. The walking skeleton (`tests/Skeleton`, and
`tests/SkeletonCpm` under central package management) is this page as a project; CI builds and runs it against the
freshly packed package.

## 1. A test project

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="xunit.v3.mtp-v2" Version="4.0.3" />
    <PackageReference Include="Proofmark.Testing" Version="0.1.0" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\Lib\Lib.csproj" />
    <ProofmarkDocProject Include="..\Lib\Lib.csproj" />
  </ItemGroup>
</Project>
```

`<ProofmarkDocProject>` forwards the library's sources to the generator, so every diagnostic and failure points at
the library's own doc line; nothing is added to the library. A multi-targeted library is read once.

### Central package management

With a `Directory.Packages.props`, the versions move there and the references lose theirs:

```xml
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="xunit.v3.mtp-v2" Version="4.0.3" />
    <PackageVersion Include="Proofmark.Testing" Version="0.1.0" />
  </ItemGroup>
</Project>
```

```xml
<PackageReference Include="xunit.v3.mtp-v2" />
<PackageReference Include="Proofmark.Testing" />
```

To try a package from a local folder, map each source in `nuget.config`, so NuGet knows which source a package comes
from (central package management warns, NU1507, when there are several sources and no mapping):

```xml
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="path/to/feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="Proofmark.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
```

## 2. Running the tests

Proofmark generates xUnit v3 tests, run by Microsoft.Testing.Platform (MTP). The supported setup is the one above
plus this in the repository's `global.json`, after which `dotnet test --project Lib.Tests` runs them:

```json
{ "test": { "runner": "Microsoft.Testing.Platform" } }
```

A repository whose `dotnet test` still uses VSTest (no `test` block, as NUnit and MSTest repositories on VSTest have)
can't run the test project with `dotnet test`, on the .NET 10 SDK and later:

| Command | Result |
|---|---|
| `dotnet test --project Lib.Tests/Lib.Tests.csproj` | `MSBUILD : error MSB1001: Unknown switch.` (`--project` is the MTP form) |
| `dotnet test Lib.Tests/Lib.Tests.csproj` | `error : Testing with VSTest target is no longer supported by Microsoft.Testing.Platform on .NET 10 SDK and later.` |
| `dotnet run --project Lib.Tests/Lib.Tests.csproj` | runs the tests: `succeeded: 1` |
| `Lib.Tests/bin/Debug/net10.0/Lib.Tests` (the built executable) | runs the tests |

So in a VSTest repository, run the claims with `dotnet run --project`, or move the repository to MTP. The
`global.json` switch is repository-wide: once it names MTP, `dotnet test` refuses every project still on VSTest
(`global.json defines test runner to be Microsoft.Testing.Platform. All projects must use that test runner.`), so
each NUnit or MSTest project must move to its framework's MTP runner first. NUnit's is `EnableNUnitRunner`; setting
it with `OutputType=Exe` on a bare NUnit 4 project under that `global.json` ran no tests (`error: 2`, `total: 0`)
when we tried, so plan that move as its own piece of work. Proofmark doesn't generate NUnit or MSTest tests, and its test project is xUnit v3 even in a
repository whose own tests use another framework.

## 3. Your library's vocabulary

A claim's names resolve only to lambda parameters, the block's definitions, the member it documents, and the public
static members of the types the test project registers. A library's own static classes (`Option.Some`,
`Result.Fail`) and enums are the first to register; a PM0520 names the type to register when the library has one that
defines the name. Two things a library rarely has as static members need a class in the test project:

- **Tags**: values a claim writes by name that no class of the library defines, such as `None` or `Unit`.
- **Projections**: a `[ProofmarkProjection]` method says how claims compare a type whose own `Equals` doesn't
  compare by value (a result holding a list of errors). It is a public static method of one parameter, or a generic
  method over one generic type, such as `CompareAs<T>(Result<T> result)`, which is registered for each closed type the
  claims compare.

Resultful's registration (the one Proofmark's parity suite runs its doc claims with) shows both:

<!-- The block below is tests/Proofmark.Generator.Tests/Parity/ResultfulWorkload.cs's Registration; GettingStarted.cs checks it. -->
```csharp
[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Resultful.Option), typeof(Resultful.Result), typeof(Corpus.ResultfulTags))]

namespace Corpus
{
    /// <summary>The tags Resultful's claims use that Resultful has no static member for.</summary>
    public static class ResultfulTags
    {
        public static OneOf.Types.None None => default;

        public static Resultful.Unit Unit => Resultful.Unit.Value;

        /// <summary>A VoidResult compares as ("Ok", Unit) or ("Fail", its errors): its own Equals compares the errors by reference.</summary>
        [Proofmark.Testing.ProofmarkProjection]
        public static object CompareAs(Resultful.VoidResult result) => result.Match<object>(unit => ("Ok", unit), errors => ("Fail", System.Linq.Enumerable.ToList(errors)));

        /// <summary>A Result compares as ("Ok", its value) or ("Fail", its errors): its own Equals compares the errors by reference.</summary>
        [Proofmark.Testing.ProofmarkProjection]
        public static object CompareAs<T>(Resultful.Result<T> result) => result.Match<object>(value => ("Ok", value), errors => ("Fail", System.Linq.Enumerable.ToList(errors)));

        /// <summary>An Option compares as ("Some", its value) or ("None"): its own Equals compares a sequence by reference.</summary>
        [Proofmark.Testing.ProofmarkProjection]
        public static object CompareAs<T>(Resultful.Option<T> option) => option.Match<object>(value => ("Some", value), none => "None");

        /// <summary>A Result with its own error type compares as ("Ok", its value) or ("Fail", its error).</summary>
        [Proofmark.Testing.ProofmarkProjection]
        public static object CompareAs<T, TError>(Resultful.Result<T, TError> result) => result.Match<object>(value => ("Ok", value), error => ("Fail", error));

        /// <summary>A VoidResult with its own error type compares as ("Ok", Unit) or ("Fail", its error).</summary>
        [Proofmark.Testing.ProofmarkProjection]
        public static object CompareAs<TError>(Resultful.VoidResult<TError> result) => result.Match<object>(unit => ("Ok", unit), error => ("Fail", error));
    }
}
```

Without it, `None`, `Unit` and the comparisons of Resultful's claims are PM0520s and PM0501s.

A generic projection takes a generic type over its own type parameters (`CompareAs<T>(Result<T> result)`, each without
constraints, one for each generic type; any other shape is PM0526) and is registered for each closed type of it the
bound claims compare: the documented member's result and the outcome as the claim's typing closes them, or as C# binds
the claim where the typing can't. A closed projection of the same type is the one used.

## 4. Adopting gradually

A claim that does not become a test is a build error at its doc line, which is what CI should run. While a library
works through its first diagnostics, set this in the test project, and the claims that bind build and run while the
rest are warnings, even under `TreatWarningsAsErrors`:

```xml
<ProofmarkClaimSeverity>warning</ProofmarkClaimSeverity>
```

It covers the codes a claim's own text can cause; a projection's shape (PM0526), Gherkin scenarios run as tests
(PM07xx), wiring (PM08xx), hosts (PM09xx) and a generator that throws (CS8785) stay errors. When no claim binds,
the run still fails: Microsoft.Testing.Platform exits with code 8, `Zero tests ran`. Every code, with an example and its whole message, is in
[errors.md](errors.md).
