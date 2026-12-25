# Proofmark for TypeScript

Runs [Proofmark](../../README.md) claims against TypeScript code. It needs Node.js 22.18 or later, which runs TypeScript as it is, and the `typescript` package, and the `proofmark` command line.

```bash
proofmark run shop.claims -- node node_modules/proofmark-typescript/main.mjs shop.ts
```

The declared types, overloads included, are read, so an argument of the wrong type is refused before the call.

`example/` is a whole one, and `check.txt` holds the commands that check this backend. How members are found, how values cross
and what differs from C# are in [docs/18-backends.md](../../docs/18-backends.md).
