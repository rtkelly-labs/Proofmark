# Proofmark for Java

Runs [Proofmark](../../README.md) claims against Java code. It needs Java 17 or later, with the code under test compiled with `-parameters`, and the `proofmark` command line.

```bash
proofmark run shop.claims -- java -cp target/classes proofmark.Backend
```

`Claims.run("shop.claims")` gives each claim's name and check, for a JUnit `@TestFactory`.

The shop in `src/test/java` is a whole one, and `check.txt` holds the commands that check this backend. How members are found, how values cross
and what differs from C# are in [docs/18-backends.md](../../docs/18-backends.md).
