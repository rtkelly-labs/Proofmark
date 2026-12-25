# Proofmark for C

Runs [Proofmark](../../README.md) claims against C code. It needs a C11 compiler and POSIX; it does not build on Windows, and the `proofmark` command line.

```bash
proofmark run shop.claims -- ./shop
```

The program registers each member under its signature, and `pm_claims` makes it its own test.

`example/` is a whole one, and `check.txt` holds the commands that check this backend. How members are found, how values cross
and what differs from C# are in [docs/18-backends.md](../../docs/18-backends.md).
