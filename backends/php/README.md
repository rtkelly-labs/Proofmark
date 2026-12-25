# Proofmark for PHP

Runs [Proofmark](../../README.md) claims against PHP code. It needs PHP 8.2 or later, and the `proofmark` command line.

```bash
proofmark run shop.claims -- php vendor/bin/proofmark-php vendor/autoload.php
```

`Claims::run` is a PHPUnit data provider.

`example/` is a whole one, and `check.txt` holds the commands that check this backend. How members are found, how values cross
and what differs from C# are in [docs/18-backends.md](../../docs/18-backends.md).
