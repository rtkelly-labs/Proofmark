# Proofmark for C++

Runs [Proofmark](../../README.md) claims against C++ code. It needs a C++17 compiler and POSIX; it does not build on Windows, and the `proofmark` command line.

```bash
proofmark run shop.claims -- ./shop
```

The header reads each member's types from the function itself, and `registry.claims` makes the program its own test.

`example/` is a whole one, and `check.txt` holds the commands that check this backend. How members are found, how values cross
and what differs from C# are in [docs/18-backends.md](../../docs/18-backends.md).
