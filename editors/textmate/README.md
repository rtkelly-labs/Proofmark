# Proofmark TextMate grammars

TextMate grammars for Proofmark's claim syntax (`claims.tmLanguage.json`) and English Gherkin with embedded claim steps (`gherkin-proofmark.tmLanguage.json`), derived directly from the lexers in `src/Proofmark.Cel`, `src/Proofmark.Scenarios`, and `src/Proofmark.Generator`.

## Grammars

| File | `scopeName` | File types |
|---|---|---|
| `claims.tmLanguage.json` | `source.claims` | `.claims` |
| `gherkin-proofmark.tmLanguage.json` | `source.gherkin.proofmark` | `.feature` |

`gherkin-proofmark.tmLanguage.json` embeds `source.claims` inside step text (`Given`/`When`/`Then`/`And`/`But`/`*`) and table cells, matching `<placeholder>` outline tokens first.

## `source.claims` token classes

Derived from `src/Proofmark.Cel/Expressions/Lexer.cs`, `Parser.cs`, `src/Proofmark.Scenarios/ClaimArrows.cs`, `ClaimLineReader.cs`, and `src/Proofmark.Generator/DocClaims/ClaimsFile.cs`.

| Token class | Source rule | TextMate scope |
|---|---|---|
| Harness marks `# PMxxxx`, `# gives` | Doc verification harness | `comment.line.number-sign.mark.claims`, `constant.numeric.code.claims`, `keyword.other.mark.claims` |
| File comments `# ...` | `ClaimsFile.Read` | `comment.line.number-sign.claims` |
| Expression comments `// ...` | `Lexer.SkipTrivia` | `comment.line.double-slash.claims` |
| File import `using Ns.Sub` | `ClaimsFile.Read` | `keyword.control.import.claims`, `entity.name.namespace.claims` |
| Doc-ID header `M:...`, `P:...` | `ClaimsFile.Read` | `keyword.other.docid.claims`, `entity.name.function.header.claims` |
| Member header `Type.Member` | Unindented dotted name | `entity.name.function.header.claims` |
| Outcome arrow `-->` (edge-bounded), `──▶` | `ClaimArrows`, `ClaimLineReader` | `keyword.operator.arrow.outcome.claims` |
| Call arrow `--` (edge-bounded), `──` | `ClaimArrows`, `ClaimLineReader` | `keyword.operator.arrow.call.claims` |
| Outcome / tail keywords `throws`, `runs`, `given` | `ClaimLineReader` | `keyword.control.throws.claims`, `keyword.control.runs.claims`, `keyword.control.given.claims` |
| Checked note `(x not called)` | `ClaimLineReader` | `meta.note.not-called.claims`, `keyword.control.not-called.claims` |
| Block / named-given definition `(name = ...)` | `ClaimLineReader` | `variable.other.definition.claims`, `keyword.operator.assignment.claims` |
| Strings & bytes (`'`, `"`, `'''`, `"""`; `r`/`b`/`rb`/`br`) | `Lexer.Quoted` | `string.quoted.*.claims`, `storage.type.string.claims`, `constant.character.escape.claims` |
| Backtick field name `` `a-b` `` | `Lexer.QuotedName` | `variable.other.property.quoted.claims` |
| Numbers (hex/dec int & `u`/`U` uint, double with optional exponent; no `m` suffix) | `Lexer.Number`, `Lexer.Whole` | `constant.numeric.hex[.uint].claims`, `constant.numeric.float.claims`, `constant.numeric.integer[.uint].claims` |
| Boolean & null literals `true`, `false`, `null` | `Lexer.Word` | `constant.language.boolean.claims`, `constant.language.null.claims` |
| Membership operator `in` | `Lexer.Word` | `keyword.operator.word.in.claims` |
| Reserved words (`as`, `if`, `for`, `var`, ...) | `Parser` reserved list | `invalid.illegal.reserved.claims` (except after `.` or before `:`) |
| Macros (`has`, `all`, `exists`, `exists_one`, `existsOne`, `map`, `filter`, `transformList`, `transformMap`, `optMap`, `optFlatMap`) | `Parser` macro expansion | `support.function.macro.claims` |
| Named argument / labelled input `name:` | `Parser`, `ClaimLineReader` | `variable.parameter.named.claims`, `punctuation.separator.colon.claims` |
| Lambda `x =>` / `=>` | `Lexer.Operator`, `Parser` | `variable.parameter.lambda.claims`, `storage.type.function.arrow.claims` |
| Optional operators `.?`, `[?` | `Parser` optionals | `keyword.operator.optional.claims` |
| Comparison, logical, arithmetic, ternary operators | `Lexer.Operator` | `keyword.operator.{comparison,logical,arithmetic,ternary}.claims` |
| Outcome / lambda wildcard `_` | `ClaimBinder` holes | `variable.language.wildcard.claims` |
| Wired service name `_orders`, `_payments` | `ClaimWiring.IsScenarioName` | `variable.other.service.claims` |
| Function / tag / constructor calls `Name(` | `Parser` | `entity.name.function.claims` |
| Bare PascalCase tags & types (`None`, `Ok`, `LocalDate`) | `ClaimScope` | `entity.name.type.claims` |
| Selected fields `.field` & variables | `Parser` | `variable.other.property.claims`, `variable.other.claims` |
| Punctuation `.` `,` `(` `)` `[` `]` `{` `}` | `Lexer.Operator` | `punctuation.*.claims` |

## `source.gherkin.proofmark` token classes

Derived from `src/Proofmark.Scenarios/Gherkin/GherkinParser.cs` and `GherkinLine.cs`.

| Token class | Source rule | TextMate scope |
|---|---|---|
| Language directive `# language: en` | `GherkinLine.Language` | `keyword.other.language.gherkin`, `constant.language.gherkin` |
| Comments `# ...` | `GherkinReader` | `comment.line.number-sign.gherkin` |
| Tags `@tag` (and trailing `# comment`) | `GherkinLine.Tags` | `entity.name.tag.gherkin`, `comment.line.number-sign.gherkin` |
| Feature (`Feature`, `Business Need`, `Ability`) | `FeatureKeywords` | `keyword.control.feature.gherkin`, `entity.name.section.feature.gherkin` |
| Rule (`Rule`) | `RuleKeywords` | `keyword.control.rule.gherkin`, `entity.name.section.rule.gherkin` |
| Background (`Background`) | `BackgroundKeywords` | `keyword.control.background.gherkin`, `entity.name.section.background.gherkin` |
| Scenario (`Scenario`, `Example`, `Scenario Outline`, `Scenario Template`) | `ScenarioKeywords` | `keyword.control.scenario.gherkin`, `entity.name.section.scenario.gherkin` |
| Examples (`Examples`, `Scenarios`) | `ExamplesKeywords` | `keyword.control.examples.gherkin`, `entity.name.section.examples.gherkin` |
| Doc strings (`"""`, ```` ``` ```` + optional media type) | `GherkinReader` | `string.quoted.triple.docstring.gherkin`, `entity.name.type.mediatype.gherkin` |
| Table rows `\| cell \|` & escapes `\|`, `\n`, `\\` | `GherkinLine.Cells` | `punctuation.separator.table.gherkin`, `constant.character.escape.gherkin`, embedded `source.claims` |
| Steps (`Given`, `When`, `Then`, `And`, `But`, `*`) | `StepKeywords` | `keyword.control.step.gherkin`, embedded `source.claims` |
| Outline placeholders `<name>` | `ScenarioParser` | `variable.parameter.placeholder.gherkin` |
