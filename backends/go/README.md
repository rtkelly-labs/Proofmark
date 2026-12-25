# Proofmark for Go

Runs [Proofmark](../../README.md) claims against Go code. It needs Go 1.23 or later, and the `proofmark` command line.

```bash
proofmark run shop.claims -- ./shop-backend
```

Go lists no functions at run time, so a test registers them: `proofmark.Test(t, proofmark.New().Func("Shop.price", shop.Price), "shop.claims")`.

`example/` is a whole one, and `check.txt` holds the commands that check this backend. How members are found, how values cross
and what differs from C# are in [docs/18-backends.md](../../docs/18-backends.md).
