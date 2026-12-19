# Grammar cross-checks

Run the three test projects in dependency order, one at a time. Each project runs its own checks through xUnit. The generator suite also runs the five checks in `Verification.claims` through the real generator, compiler and test runtime.

| Suite | What it checks |
| --- | --- |
| Proofmark.Cel.Tests | Builds SLR(1) tables for strict CEL, spec expressions and definition values. Walks strict transitions and prints and reparses accepted witnesses. |
| Proofmark.Claims.Tests | Checks the Gherkin line machine, claim boundaries, headers and type names. Passes each expression to both syntax parsers at its host position. |
| Proofmark.Generator.Tests | Adds the production file reader, loads the examples, compiles miniature libraries and runs the emitted tests. |

`Options.json` maps each example to one expression mode or host. Spans are half-open UTF-16 offsets. Both comparison orders must produce the expected outcome. The parsers share the production lexer, so the comparison tests parsing after tokenization. CEL conformance and the Cucumber fixtures remain independent checks.

The expression comparison includes tree structure, node and operator spans, literal kinds, floating-point bits and ordered diagnostic codes and locations. The framing comparison includes each slice's role, text and position. Negative controls deliberately move a slice, omit an operator span or alter a diagnostic.

The deterministic sweep edits one token at a time, generates token and character sequences and builds typed expressions from a fixed sequence of seeds. An expression can be well typed and still return an evaluation error, for example on division by zero. The compiler matrix checks expected generator and runtime failures separately. A generator exception or C# compilation error always fails the case.

When changing a grammar rule, inspect the failing input and both outcomes before changing the grammar or an inventory count. Test assembly aliases keep the linked xUnit ordering helper local to each suite. All oracle code and visibility grants stay in the test projects.
