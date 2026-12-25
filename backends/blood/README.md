# Proofmark for Blood

Runs [Proofmark](../../README.md) claims against [Blood](https://github.com/anomalyco/blood) code. It is experimental: it
needs Blood 0.0.23 exactly, Clang 16 or later to build with, and the `proofmark` command line.

```bash
blood run generate.main -- shop
blood build claims.main -o shop-backend
proofmark run shop.claims -- ./shop-backend
```

The first command writes the backend, `claims/main.blood`, from the signatures in the namespace `shop`; delete the old one
first if a change to `shop` stops the workspace loading. `generate.main` is a line of your own, as in `generate/`, and it
and the backend depend on the package in `proofmark/`. Add that to `deps` at a commit of this repository, and run
`blood pkg lock`:

```text
Dep {
    name: "proofmark"
    source: .Git { url: "https://github.com/rtkelly-labs/proofmark", rev: "<commit>", path: "backends/blood/proofmark" }
    caps: [.Process, .Fs, .Env, .Stdio]
}
```

`example/` is a whole one, `lab/` has the harder cases, and `check.txt` holds the commands that check this backend. How
members are found, how values cross and what differs from C# are in [docs/18-backends.md](../../docs/18-backends.md).
