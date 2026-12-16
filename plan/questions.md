# Questions for Ryan before slice 1

Each question comes with a recommendation. Reply with a number and an answer.

## 1. Resultful parity means a rewrite, not "accept every line"

Resultful's 1169 claim lines use a grammar that is already a small C#-flavoured language. Accepting it as-is is
exactly how Proofmark would end up as a language of its own. Some of it also clashes with CEL:
`Fail ["sold out"]` (241 lines) is valid CEL that means *index `Fail` by "sold out"*.

**Recommendation:** parity means that every line holds after a mechanical rewrite done by a C# script in
Resultful when it switches, with the line count unchanged. The rewrite:

| Resultful today | Lines | Proofmark |
|---|---|---|
| `Fail ["sold out"]`, `Ok -1` | ~241 | `Fail(["sold out"])`, `Ok(-1)` (CEL clash) |
| `task of 5` | ~13 | `Task 5` (a plugin tag) |
| `seed 10, [5, 2, 3]` | 114 | `seed: 10, [5, 2, 3]` (a named slot in the claim record, not an expression) |
| `(Ok 1, Ok 2) ── Plus(merge)` | 114 | `Ok 1, Ok 2 ── Plus(merge)` (input slots, no tuple syntax) |
| `new Money(5)`, `Unit.Value`, `new None()` | ~35 | `Money(5)`, `Unit`, `None` (plugin functions and tags) |
| `(TCast)"x"`, `null!` | ~9 | `TCast "x"` (a tag), `null` |
| `cap at 9` | 9 | `capAt9` |
| `async (a, b) => a + b` | 263 | `(a, b) => a + b`; the delegate type decides whether it returns a task |
| `code => code.Length` | 8 | `code => size(code)` |
| `Ok (1, 2, 3)` tuple results | few | `Ok [1, 2, 3]`, or a `Tuple(...)` plugin function |

Free-text notes stay free text. Lines that look checked, such as `(log(1) runs)`, become real checks or plain
prose.

## 2. Where the Reflective boundary lives

**Recommendation:** a second package, `Proofmark.Reflective`, in this repo. The core `Proofmark` package then has
no reflection to reach, which is the strongest form of "Closed cannot reach reflection". This means:

- a second PublicAPI pair;
- adding `[Proofmark.Reflective]*` to the coverage filter;
- an entry in `release-packages.json`.

The alternative is one package with an analyzer test on namespaces.

## 3. Numbers in the Data evaluator

CEL keeps int, uint and double apart; JSON doesn't.

**Recommendation:** the host declares types, which Matchmark has from OpenAPI (`integer` maps to int, `number` to
double). Undeclared JSON numbers follow CEL's JSON mapping and become double. Heterogeneous equality keeps
`self.count == 1` true either way.

## 4. Transition spelling

`pending ──▶ paid` collides with a claim's `input ──▶ expected`.

**Recommendation:** transitions are spelled `->` in expressions, which CEL rejects and YAML can carry. Claims own
`──` and `──▶`, so there is one spelling each and no ambiguity.

## 5. Quantity units

**Recommendation:** units are a fixed list, not something plugins extend:

- durations: `ms`, `s`, `m`, `h`, `d`;
- sizes: `B`, `KB`, `MB`, `GB` (in 1,024s, or 1,000s; say which);
- percentages: `pct`.

These are the units Diffra needs. Anything else waits for a consumer.

## 6. Limits for untrusted input (Closed)

**Recommendation:** these defaults, which the host can lower but not raise past a hard ceiling:

- nesting depth: 32;
- expression length: 4,096 characters;
- cost: 10,000;
- regex pattern length: 256.

## 7. Where the parity check runs

**Recommendation:** in Proofmark's tests, against a pinned Resultful package version and its `Resultful.xml`.
Resultful itself is not touched until it switches. If Resultful isn't on a feed yet, the alternative is a pinned
snapshot of its doc XML plus a built reference.

## 8. Conformance source

The conformance tests moved from cel-spec to `cel-expr/cel-conformance` on 2026-12-01.

**Recommendation:** vendor the in-subset `.textproto` files at `52622f3`, with the Apache-2.0 notice. The tests
read them with a small hand-written text-format reader inside the test project, so no protobuf dependency is
added.
