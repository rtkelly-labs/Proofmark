# Proofmark.Cel Design

`Proofmark.Cel` implements strict CEL for .NET (`netstandard2.0;net10.0;net11.0`, NativeAOT- and trim-safe) over one
immutable expression tree. All error codes are catalogued in [docs/errors.md](../errors.md).

## Lexing

`Lexer` splits source text into CEL tokens: signed ints (`42`, `0x2A`), unsigned ints (`42u`), doubles, strings
(quoted, raw and triple-quoted), bytes, booleans, `null`, operators and `//` line comments. Characters that start no
token emit `TokenKind.Unknown` and lexing continues so hosts can scan documents that are only partly expressions.

## Parsing

`Parser` is a hand-written precedence-climbing parser implementing CEL's grammar from lowest to highest precedence:
`?:`, `||`, `&&`, relations (`==`, `!=`, `<`, `<=`, `>`, `>=`, `in`), `+ -`, `* / %`, unary `! -`, then member access,
indexing and calls.

- **Macro expansion:** `has`, `all`, `exists`, `exists_one`, `map` and `filter` expand directly into `ComprehensionExpr`
  or `SelectExpr` nodes during parsing.
- **Strict CEL surface:** `Parser.Parse` never throws and refuses non-CEL spec forms (named arguments `PM0409`, lambdas
  `PM0410`). Higher layers read those forms over the same `Expr` tree through an internal entry point.

## Checking and Rules

Type checking separates pure rule tables from symbol resolution:

- `TypeRules`, `OperatorRules` and `MacroRules` encode CEL typing over `ExprType` alone (no `IShape`, tree or
  diagnostics). Returning `null` signals a type mismatch so the caller chooses the diagnostic. `dyn` matches any type,
  and `ExprType.Error` propagates without cascading secondary errors.
- `Checker` composes those rules with an `IShape` to resolve names and report `PM02xx` diagnostics before evaluation.
  Numeric literals of different kinds never mix statically (`1 + 1.0`, `1 == 1.0`), even though runtime equality
  compares numeric values heterogeneously.
- Speculative lambda overload trials share one checker-wide work limit of 100,000 lambda-body checks; passing it
  reports `PM0215` rather than spending unbounded work on nested overloads.

## Evaluation and Bounds

`Evaluator` runs a strict CEL tree over `ValueOperations` with no side effects and no exceptions: faults (such as
division by zero `PM0302` or overflow `PM0301`) return an `ErrorValue`.

Every evaluation is bounded:

- **Nesting depth (`PM0317`):** Trees constructed in code deeper than the parser's 250-level limit fail before recursing.
- **Step budget (`PM0318`):** Defaults to `1_000_000` steps. Each evaluated node and loop turn costs one step; `+` on
  lists, strings and bytes adds one step per element copied so repeated concatenation cannot amplify memory unboundedly.
- **Regular expressions (`PM0310`, `PM0311`):** `matches()` translates RE2 ASCII shorthand classes (`\d`, `\D`, `\w`,
  `\W`, `\s`, `\S`, both standalone and inside `[...]`) to ASCII ranges and enforces a 1-second timeout.

## Values and Equality

`Value` is a closed hierarchy (`ValueKind`: `Null`, `Bool`, `Int`, `Uint`, `Double`, `String`, `Bytes`, `List`, `Map`,
`Error`).

- `object.Equals` checks structural identity of kind and content (`1` and `1.0` differ; `NaN` equals `NaN`).
- Language `==` is `ValueOperations.Equal`, which applies CEL's numeric cross-type equality and IEEE-754 `NaN` rules.

## Diagnostics

`Diagnostic` values carry a stable `PMxxxx` code, one-sentence message (plus optional hint after `;`), `Span`, UTF-16
host `Position` and optional `Related` position (e.g. where an unclosed `(` opened). Hosts remap both `Position` and
`Related` through `MessageWith` so errors point into the original document.
