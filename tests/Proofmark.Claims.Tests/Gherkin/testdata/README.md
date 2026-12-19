# Gherkin conformance data

Vendored from [cucumber/gherkin](https://github.com/cucumber/gherkin) at
`b823497d78f503bdb3c8ac2bf2c81608c43ab311`, under the MIT licence in [LICENSE](LICENSE).

- `good/`: every `*.feature` with its expected `*.feature.ast.ndjson` and `*.feature.pickles.ndjson` (what Cucumber
  runs: Backgrounds, tags and Examples values compiled into each scenario; `GherkinPickles` compares them). The
  Markdown (`.feature.md`) files are not vendored: Proofmark reads plain Gherkin only.
- `bad/`: every `*.feature` with its expected `*.feature.errors.ndjson`.

The files are byte-exact copies (CRLF line ends, tabs and trailing spaces included); `.gitattributes` keeps git from
normalising them. `GherkinGood` lists the files Proofmark leaves out, with a reason each.
