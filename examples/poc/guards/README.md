# Ardalis.GuardClauses — guard clauses and exception contracts

[The example library](Library/InputGuards.cs) calls [Ardalis.GuardClauses 5.0.0](https://www.nuget.org/packages/Ardalis.GuardClauses/5.0.0). Its eight examples live in XML remarks beside the methods. Only the test project references Proofmark.

A successful guard returns its input. Rejected inputs must raise the documented exception. The examples do not assert on localized messages.

## Run the example

From the Proofmark root with the .NET 11 SDK and .NET 10 runtime, build the local package once. Use a fresh package cache for this example if you have already installed another 0.0.0-dev build.

```sh
dotnet tool restore
dotnet paket restore
dotnet run eng/build.cs -- --target=Pack
feed="$PWD/artifacts/Proofmark.Testing"
cd examples/poc/guards
export NUGET_PACKAGES="$(mktemp -d)"
dotnet restore Tests --source "$feed" --source https://api.nuget.org/v3/index.json
dotnet run --project Tests --no-restore -- --output Detailed
```

Expect eight passing tests. Change the first expected value in the library and run the last command again. The corresponding example should fail with PM0501. Restore the value and rerun. Inspect `Library/bin/Debug/net10.0/InputGuards.xml` to see what a consumer receives.
