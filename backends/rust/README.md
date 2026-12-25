# Proofmark for Rust

Runs [Proofmark](../../README.md) claims against Rust code. It needs Rust 1.75 or later; the crate has no dependencies, and the `proofmark` command line.

```bash
proofmark run shop.claims -- target/debug/shop-backend
```

A test target with `harness = false` registers the members and calls `proofmark::claims`.

`example/` is a whole one, and `check.txt` holds the commands that check this backend. How members are found, how values cross
and what differs from C# are in [docs/18-backends.md](../../docs/18-backends.md).
