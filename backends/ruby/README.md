# Proofmark for Ruby

Runs [Proofmark](../../README.md) claims against Ruby code. It needs Ruby 3.2 or later, and the `proofmark` command line.

```bash
proofmark run shop.claims -- ruby exe/proofmark-ruby shop.rb
```

`Proofmark.tests(self, ["shop.claims"], ["shop.rb"])` makes a Minitest test of each claim.

`example/` is a whole one, and `check.txt` holds the commands that check this backend. How members are found, how values cross
and what differs from C# are in [docs/18-backends.md](../../docs/18-backends.md).
