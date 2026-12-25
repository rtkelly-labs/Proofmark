# Proofmark for JavaScript

Runs [Proofmark](../../README.md) claims against JavaScript code. It needs Node.js 22.18 or later, and the `proofmark` command line.

```bash
proofmark run shop.claims -- node node_modules/proofmark/main.mjs shop.mjs
```

`claims(test, ["shop.claims"], ["shop.mjs"])` makes a test of each claim under node:test.

`example/` is a whole one, and `check.txt` holds the commands that check this backend. How members are found, how values cross
and what differs from C# are in [docs/18-backends.md](../../docs/18-backends.md).
