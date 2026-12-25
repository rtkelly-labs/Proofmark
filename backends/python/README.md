# Proofmark for Python

Runs [Proofmark](../../README.md) claims against Python code. It needs Python 3.10 or later, and the `proofmark` command line.

```bash
proofmark run shop.claims -- python -m proofmark shop
```

A pytest plugin comes with it: set `proofmark_modules = shop`, and each claim of a collected `.claims` file is a test.

`example/` is a whole one, and `check.txt` holds the commands that check this backend. How members are found, how values cross
and what differs from C# are in [docs/18-backends.md](../../docs/18-backends.md).
