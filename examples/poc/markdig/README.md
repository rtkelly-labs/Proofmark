# Markdig — Markdown rendering and HTML escaping

[The example library](Library/MarkdownRenderer.cs) calls [Markdig 1.6.0](https://www.nuget.org/packages/Markdig/1.6.0). Its eight examples live in XML remarks beside the methods. Only the test project references Proofmark.

Inspect the emitted XML alongside the source. XML escaping and HTML encoding are separate operations, and the final newline is part of the result. These inputs are trusted. This renderer does no sanitization.

## Run the example

From the Proofmark root with the .NET 11 SDK and .NET 10 runtime, build the local package once. Use a fresh package cache for this example if you have already installed another 0.0.0-dev build.

```sh
dotnet tool restore
dotnet paket restore
dotnet run eng/build.cs -- --target=Pack
feed="$PWD/artifacts/Proofmark.Testing"
cd examples/poc/markdig
export NUGET_PACKAGES="$(mktemp -d)"
dotnet restore Tests --source "$feed" --source https://api.nuget.org/v3/index.json
dotnet run --project Tests --no-restore -- --output Detailed
```

Expect eight passing tests. Change the first expected value in the library and run the last command again. The corresponding example should fail with PM0501. Restore the value and rerun. Inspect `Library/bin/Debug/net10.0/MarkdownRenderer.xml` to see what a consumer receives.
