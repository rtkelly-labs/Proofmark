# Questions for Ryan before slice 1

Each question comes with a recommendation. Reply with a number and an answer.

## 1. Resultful parity means a rewrite, not "accept every line"

Resultful's 1169 claim lines are written in a grammar that is already a small C#-flavoured language. Accepting it
as it stands is exactly how Proofmark would end up as a language of its own, and part of it clashes with CEL:
`Fail ["sold out"]` (241 lines) is valid CEL that means *index `Fail` by `"sold out"`*.

**Recommendation:** parity means every line holds after a mechanical rewrite, which a C# script in Resultful
performs when Resultful switches. The line count stays the same. Every shape in the corpus gets a verdict:

| Resultful today | Lines | Verdict | Proofmark |
|---|---|---|---|
| `Ok 1`, `Fail "x"`, `Some x`, `None`, `T0 x`, nested `Some (Some x)` | most | plugin tags | unchanged |
| `Fail ["sold out"]` | 241 | rewritten (clashes with CEL) | `Fail(["sold out"])` |
| `[5, 2, 3]`, `[Ok 1, Fail e1]` | 158 | core | unchanged |
| `(Ok 1, Ok 2) ── Plus(merge)` tuple spread | 114 | claim inputs, not a tuple | `Ok 1, Ok 2 ── Plus(merge)` |
| `seed 10, [5, 2, 3]` | 114 | claim named slot | `seed: 10, [5, 2, 3]` |
| `task of 5` | ~13 | plugin tag | `Task 5` |
| `a`, `b`, `e1` symbols | ~53 | stand-ins, declared like `f` | unchanged |
| `f`, `g`, `log`, `merge`, `decline`, parameter names | — | stand-ins | unchanged |
| `(cap at 9 = …)` | 9 | rewritten: names are identifiers | `(capAt9 = …)` |
| `async (a, b) => a + b` | 263 | rewritten: the delegate decides | `(a, b) => a + b` |
| `code => code.Length` | 8 | rewritten: CEL function | `code => size(code)` |
| `Fail e1.Plus(e2)`, `Ok 1.Plus(2)` | 34 | core: a CEL receiver call | unchanged |
| `new Money(5)`, `new None()`, `Unit.Value` | ~35 | plugin functions and tags | `Money(5)`, `None`, `Unit` |
| `(TCast)"x"`, `null!` | ~9 | rewritten | `TCast "x"` (a plugin tag), `null` |
| `Map(3)`, `MapAsync(task of 3)` (a value where a function could go) | few | Reflective overload binding | `Map(3)`, `MapAsync(Task 3)` |
| `params` arguments, `Fail("a", "b")` | few | Reflective binding | unchanged |
| `throws X`, `throws f(…)`, `f(…) runs`, `await f(…)` | 96 | claim outcome forms | unchanged |
| `(x not called)` | 333 | checked note | unchanged |
| `(log(1) runs)` and other notes that look checked | ~14 | rewritten | moved to the outcome, or reworded as prose |
| other free-text notes | ~200 | prose | unchanged |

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

- durations: `ms`, `s`, `m`, `h`. These are CEL `duration()` units; CEL has no `d`, so Proofmark has none.
- percentages: `pct`, for Diffra's `delta above 5pct`.
- sizes: `B`, `KB`, `MB`, `GB` only if Diffra confirms it needs them. Otherwise they are dropped, which also drops
  `bytesize()`. If they are kept, say whether a KB is 1,024 bytes or 1,000.

No unit may be `u`, `U`, `e` or `E`, because `2u` and `1e3` are already CEL literals.

## 6. Limits for untrusted input (Closed)

**Recommendation:** these defaults, which the host can lower but not raise past a hard ceiling:

- nesting depth: 32;
- expression length: 4,096 characters;
- cost: 10,000;
- regex pattern length: 256.

## 7. Where the parity check runs

The 1169 lines exist only on Resultful's unmerged PR #107, which is open at `6d71010`. They also depend on `Money`
and `TestError`, which are test-project types. Resultful `0.2.0-beta08` on NuGet doesn't carry those lines, and
may not carry the API they document.

**Recommendation:** a pinned snapshot. A C# script in `scripts/` takes Resultful at a named commit and writes the
rewritten claim lines, with their doc IDs, into `tests/Proofmark.Parity.Tests/`. That project builds against
Resultful as a package once the documented API ships; until then it builds against a pinned source build.
`Money` and `TestError` are ported as fixtures.

The snapshot belongs to Proofmark. Resultful's own copy and emulator stay untouched until Resultful switches.

**Question:** should parity wait for PR #107 to merge, or pin the PR commit now?

## 8. Conformance source

The conformance tests moved from cel-spec to `cel-expr/cel-conformance` on 2026-12-01.

**Recommendation:** vendor the in-subset `.textproto` files at `52622f3`, with the Apache-2.0 notice. The tests
read them with a small hand-written text-format reader inside the test project, so no protobuf dependency is
added.

## 9. Diffra's phrases stay in Diffra

Diffra's phrases, such as `above 0` and `delta above 5pct`, are English-like. Parsing them in Proofmark would add
a second grammar.

**Recommendation:** Diffra turns each phrase into a Proofmark expression in its own repo, and Proofmark supplies:

- the Closed host functions;
- diagnostics mapped to a source location.

Slice 6 then needs a short note from Diffra listing its phrases and functions.
