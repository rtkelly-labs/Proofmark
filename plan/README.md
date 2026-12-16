# Proofmark engine plan (review only, never merged)

From an empty library to a first usable engine, in six vertical slices. Each slice is one PR on the real previous
branch. This directory is the plan: comment on lines, not on the summary.

- [scope.md](scope.md): Proofmark as a verification DSL over CEL, and the rules that keep it from growing into a general language.
- [testing.md](testing.md): how every slice is proven: scenarios, exact error messages, laws.
- [slices.md](slices.md): the six slices, what each ships, what it refuses and how it is proven.
- [questions.md](questions.md): decisions for Ryan before slice 1 starts.

## Order

| # | Slice | Proven by |
|---|-------|-----------|
| 1 | Syntax tree, lexer and Pratt parser for the expression subset | parse scenarios, parse-error catalogue, print/parse law |
| 2 | Checker and Data evaluator over JSON | conformance subset, Matchmark's rules ported, AOT smoke |
| 3 | Closed evaluator: host functions only, cost limit | termination law, cost scenarios, AOT smoke |
| 4 | Extensions: lambdas, tags, transitions, quantities | desugaring scenarios, "extensions never change CEL meaning" law |
| 5 | Claims and the Reflective evaluator | Resultful parity over its 1169 claim lines |
| 6 | What Diffra needs: host functions, source-mapped diagnostics | source-mapping scenarios, untrusted-config suite |

Slices 1 to 3 are useful on their own: Matchmark could switch after slice 2.
