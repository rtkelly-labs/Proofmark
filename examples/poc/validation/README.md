# FluentValidation — inclusive age limits and display name rules

[The example library](Library/Eligibility.cs) calls [FluentValidation 12.2.0](https://www.nuget.org/packages/FluentValidation/12.2.0). Its eight examples live in XML remarks beside the methods. Only the test project references Proofmark.

The example defines its own enrolment rules using FluentValidation. Adjacent inputs on each side of the inclusive bounds expose off-by-one mistakes.

## Run the example

From the Proofmark root with the .NET 11 SDK and .NET 10 runtime, build the local package once. Use a fresh package cache for this example if you have already installed another 0.0.0-dev build.

```sh
dotnet tool restore
dotnet paket restore
dotnet run eng/build.cs -- --target=Pack
feed="$PWD/artifacts/Proofmark.Testing"
cd examples/poc/validation
export NUGET_PACKAGES="$(mktemp -d)"
dotnet restore Tests --source "$feed" --source https://api.nuget.org/v3/index.json
dotnet run --project Tests --no-restore -- --output Detailed
```

Expect eight passing tests. Change the first expected value in the library and run the last command again. The corresponding example should fail with PM0501. Restore the value and rerun. Inspect `Library/bin/Debug/net10.0/Eligibility.xml` to see what a consumer receives.
