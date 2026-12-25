# Proofmark error catalogue

Every diagnostic and runtime error has a stable code, listed here once. Messages are one sentence in Proofmark's words,
then a hint after a semicolon when the fix is known; a rendered diagnostic adds the position, the source line (at
most 60 characters of it) and a caret. A message that names another position (PM0102, PM0104, PM0105 for a
missing `:`, PM0611 and PM0628) carries it as `Diagnostic.Related`, so a host maps it into its document as it maps the caret.

| Range | Area | Page |
|---|---|---|
| PM01xx–PM04xx | CEL syntax, types, runtime, macros, named arguments and lambdas | [Strict CEL](./10-cel.md) |
| PM0501–PM0502 | a claim that does not hold | [Outcomes](./06-outcomes.md) |
| PM0510–PM0511 | claim text | |
| PM0520–PM0534 | a claim bound to its member | [Claims files](./04-claims-files.md), [Names](./05-names.md), [Outcomes](./06-outcomes.md), [Binding](./07-binding.md) |
| PM06xx–PM07xx | claim lines, blocks and Gherkin | |
| PM08xx | wiring and fakes | [Wiring](./08-wiring.md) |
| PM09xx | hosts | [Hosts](./13-hosts.md) |
| PM10xx | claims on other languages | [Backends](./18-backends.md) |

A doc claim that does not become a test is a build error at its line. While a library adopts Proofmark,
`<ProofmarkClaimSeverity>warning</ProofmarkClaimSeverity>` makes the codes a claim's own text can cause (PM01xx, PM02xx,
PM04xx, PM0510–PM0534 but PM0526, and PM06xx) warnings; [Getting started](./02-getting-started.md) says what stays an error.

## Syntax (PM01xx)

| Code | Example | Message |
|---|---|---|
| PM0101 | `a & b` | `'&' isn't an operator; did you mean '&&'?` |
| PM0102 | `'tea` | `the string starting at 1:1 is never closed; expected '` |
| PM0103 | `1 +` | `expected a value after '+', but the expression ended` |
| PM0104 | `(1 + 2` | `'(' at 1:1 is never closed; expected ')'` |
| PM0105 | `a b` | `expected the end of the expression, but found 'b'` |
| PM0106 | `9223372036854775808` | `9223372036854775808 is out of the int range; the largest int is 9223372036854775807` |
| PM0107 | `'\q'` | `'\q' isn't an escape; write \\ for a backslash` |
| PM0108 | `if` | `'if' is reserved and can't be a name; for a choice write c ? a : b` |
| PM0109 | 251 nested `(` | `the expression nests more than 250 levels deep` |
| PM0110 | `a = 1` | `Proofmark has no assignment; did you mean '=='?` |
| PM0111 | `for x in xs` | `'for' is reserved: Proofmark has no loops; use all(), exists(), map() or filter()` |
| PM0112 | `a.true` | `expected a field name after '.', but found 'true'` |
| PM0113 | `Msg{a: 1}` | `Proofmark has no message construction; write a map, as in {"name": value}` |
| PM0114 | `. + 1` | `expected a name after a leading '.', as in .a, but found '+'` |
| PM0115 | `1e999` | `1e999 is out of the double range` |
| PM0116 | `a.?b()` | `'.?b' selects an optional field and can't be called; call it as .b(), or call a function of the optional, as in .?b.orValue(x)` |

## Types (PM02xx)

| Code | Example | Message |
|---|---|---|
| PM0201 | `x` | `'x' isn't declared; nothing is declared here` |
| PM0202 | `'a' + 1` | `'+' can't add a string and an int; convert one with string() or int()` |
| PM0203 | `foo(1)` | `there is no function 'foo'` |
| PM0204 | `size(1)` | `size() can't take an int; it takes a string, bytes, a list or a map` |
| PM0205 | `1 && true` | `the left side of '&&' must be a bool, but it is an int` |
| PM0206 | `(1).a` | `'.a' needs a map, but got an int` |
| PM0207 | `[1]['a']` | `a list index must be an int, but it is a string` |
| PM0208 | `1 == 1.0` | `'==' compares an int with a double; write 1.0 == 1.0, or convert with double()` |
| PM0209 | `1 == 'a'` | `'==' compares an int with a string, which are never equal` |
| PM0210 | `true ? 1 : 'a'` | `the branches of '?' give an int and a string; make them the same type` |
| PM0211 | `{1.5: 1}` | `a map key must be an int, uint, bool or string, but this one is a double` |
| PM0212 | `1.all(x, x)` | `all() ranges over a list or a map, but got an int` |
| PM0213 | `[1].all(x, x)` | `all() needs a bool condition, but it is an int` |
| PM0214 | `-'a'` | `'-' can't negate a string` |
| PM0215 | `f(x => f(x => false))` with recursive overloads | `checking took more than 100000 steps; it does too much work to finish` |
| PM0216 | `[?1]` | `'?' marks an optional element, so it needs an optional, but this one is an int; drop the '?', or write optional.of(x)` |
| PM0217 | `[1].optMap(x, x)` | `optMap() works on an optional, but got a list of ints` |
| PM0218 | `optional.of(1).optFlatMap(x, x)` | `optFlatMap() needs a transform that gives an optional, but it gives an int; use optMap() for a plain value` |

## Runtime (PM03xx)

Runtime errors are values, never exceptions. `Evaluator.Evaluate` defaults to a million steps; see
[Security model](./16-security.md) for how steps, collection operations, joins and patterns are bounded.

| Code | Example | Message |
|---|---|---|
| PM0301 | `9223372036854775807 + 1` | `9223372036854775807 + 1 is out of the int range` |
| PM0302 | `1 / 0` | `1 / 0 divides by zero` |
| PM0303 | `{}.a` | `the map has no key "a"` |
| PM0304 | `[1][5]` | `index 5 is out of range for a list of 1 item` |
| PM0305 | `1 + 'a'` unchecked | `'+' can't add an int and a string; convert one with int() or string()` |
| PM0306 | `int(1e99)` | `int(1e+99) is out of the int range` |
| PM0307 | `int('x')` | `int("x") can't be read as an int` |
| PM0308 | `{'a': 1, 'a': 2}` | `the map repeats the key "a"` |
| PM0309 | `{1.5: 1}` unchecked | `a double can't be a map key; keys are ints, uints, bools or strings` |
| PM0310 | `'a'.matches('(')` | `matches() can't use "(": it isn't a valid regular expression` |
| PM0311 | patterns that take more than a second in all, in one evaluation | `matches() gave up on "…": it took longer than a second` |
| PM0312 | `x` unbound | `'x' has no value` |
| PM0313 | `foo(1)` unchecked | `there is no function 'foo'` |
| PM0314 | `string(b'\xff')` | `string() needs bytes that are valid UTF-8` |
| PM0315 | `[1][0.5]` unchecked | `a list index must be a whole number, but it was 0.5` |
| PM0316 | `(1).a` unchecked | `'.a' needs a map, but got an int` |
| PM0317 | a tree built in code 251 levels deep | `the expression nests more than 250 levels deep` |
| PM0318 | `xs.all(x, xs.all(y, true))` over 1,001 items | `the evaluation took more than 1000000 steps; it does too much work to finish` |
| PM0319 | `optional.none().value()` | `optional.none() has no value; test it with hasValue(), or give a default with orValue()` |

## Macros, named arguments and lambdas (PM04xx)

Named arguments and lambdas belong to the spec surface (claims and Gherkin steps, read by `Proofmark.Claims`).
Strict CEL (`Proofmark.Cel`'s `Parser`) refuses each of them, wherever it stands, with PM0409 or PM0410.

| Code | Example | Message |
|---|---|---|
| PM0401 | `xs.all(x)` | `all() takes a variable name and a condition, as in xs.all(x, x > 0), or two names and a condition, as in m.all(k, v, v > 0)` |
| PM0402 | `has(a)` | `has() takes a field selection, as in has(order.discount)` |
| PM0403 | `f(a: 1, 2)` | `a positional argument can't follow the named argument 'a'; name it too, or move it before 'a'` |
| PM0404 | `f(a: 1, a: 2)` | `the call names the argument 'a' twice; pass each argument once` |
| PM0407 | `x => x` | `a lambda can only be an argument to a call or the value of a definition` |
| PM0408 | `f((a, a) => a)` | `the lambda names 'a' twice; give each parameter its own name` |
| PM0409 | `f(a: 1)` in strict CEL | `named arguments aren't CEL; pass 'a' by position` |
| PM0410 | `f(() => 1)` in strict CEL | `lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)` |
| PM0411 | `m.all(k, k, true)` | `all() names 'k' twice; give each variable its own name` |

## Claims run as tests (PM0501–PM0502)

The verdicts a generated test reports when its claim does not hold (Proofmark.Testing).

| Code | Example | Message |
|---|---|---|
| PM0501 | `Some(2) -- Map(x => x + 1) --> Some(4)` gives `Some(3)` | `Some(2) -- Map(x => x + 1) --> Some(4) does not hold: it gave Some(3)` |
| PM0502 | `(f not called)`, but `f(1)` ran | `f was called once, with (1); the claim says it was not called` |

## Claim text (PM0510–PM0511)

One-line claim syntax (`Proofmark.Claims`). Examples are one-line claims.

| Code | Example | Message |
|---|---|---|
| PM0510 | `f() --> None    (log(1) runs)` | `notes are prose or (x not called); move 'log(1) runs' to the outcome` |
| PM0511 | `await f(1) --> 1` | `Proofmark has no async: tasks are awaited for you; write f(1)` |

## Claims bound to their members (PM0520–PM0534)

Build errors at a claim's line (`Proofmark.Testing`); a refused claim is left out of the tests, so no `CSxxxx` reaches
the user. Examples document `static int Add(int a, int b)` in `Calc`.

| Code | Example | Message |
|---|---|---|
| PM0520 | `2, 3 -- Add() --> Sum(5)`, nothing defines `Sum` | `'Sum' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]` |
| PM0521 | `Some(1)`, registered by `Tags` and `Others` | `'Some' is registered by Tags and Others; write Lib.Tags.Some or Lib.Others.Some, or register only one of them` |
| PM0522 | `2, 3 -- Add() --> 5    given f() == 1` | `'given f() == 1' sets up a stand-in or a fake, which is not run as a test yet` |
| PM0523 | the test project doesn't reference the library | `Lib.Calc.Add(int,int) is not in the assemblies this project references; reference the project it is documented in` |
| PM0524 | `2, "three" -- Add() --> 5` | `'2, "three" -- Add() --> 5' does not compile against Calc.Add(int, int): Argument 2: cannot convert from 'string' to 'int'` |
| PM0525 | `Some(5) -- Map(f) --> Some(f(5))` | `'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)` |
| PM0526 | `[ProofmarkProjection] static object CompareAs<T>(T value)` in a registered class | `Tags.CompareAs can't be a projection: a generic projection takes a generic type over its own type parameters, each without constraints, such as CompareAs<T>(Result<T> result)` |
| PM0527 | `[] -- Any() --> false`, documenting `static bool Any<T>(IEnumerable<T> items)` | `'[] -- Any() --> false' never says what T is, nor does [], so Sums.Any<T>(IEnumerable<T>) has nothing to take it from; give an input, a lambda's result or the outcome a value of that type` |
| PM0528 | `2, 3 -- Add() --> 5`, `Add` marked `[Obsolete("use Sum")]` (a warning) | `'2, 3 -- Add() --> 5' compiles with C#'s warning CS0618: 'Calc.Add(int, int)' is obsolete: 'use Sum'` |
| PM0529 | a `.claims` file header `T:Lib.Calc` | `'T:Lib.Calc' names a type; a claims file names a member, the type then its name, such as Calc.Add` |
| PM0530 | a `.claims` file line `adds two numbers` under a header | `'adds two numbers' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment` |
| PM0531 | `Count("a", "b") --> 2`, documenting `Count<TError>(params TError[])` beside `Count<T>(params string[])` | `'Count("a", "b") --> 2' calls Errors.Count<T>(params string[]), not Errors.Count<TError>(params TError[]): C# picks that overload for these arguments whatever types the call writes; give arguments only Errors.Count<TError>(params TError[]) takes` |
| PM0532 | claims on `public long this[int i]` | `'this[]' is an indexer, and a claim documents a method, constructor, operator or property, so its claims are not run; move them to one` |
| PM0533 | `Twice(a) --> 4` under `(a = Nope + 1)` | `'Twice(a) --> 4' uses a, whose definition at line 7 is refused, so the claim is not run; fix the definition` |
| PM0534 | a `<code>` block with claims and no `</code>` | `this <code> block has claims but never closes, so they are not run; end it with </code>` |

Each code's rule, with a verified example and its fix, is on the page that owns it: names (PM0520, PM0521, PM0529's
`using`) in [Names](./05-names.md); outcomes, holes and projections (PM0501, PM0502, PM0522, PM0526) in
[Outcomes](./06-outcomes.md); which member runs (PM0524, PM0525, PM0527, PM0528, PM0531–PM0533) in
[Binding](./07-binding.md); a `.claims` file's headers (PM0523, PM0529, PM0530) in [Claims files](./04-claims-files.md). A claim's pure CEL is typed with the Checker's rules: one CEL refuses keeps the
Checker's PM02xx (`1, 2 -- Add() --> 1 + 1.5` is PM0202), and the rest runs as CEL does, ints 64-bit and checked.
`==` on a documented `operator ==` is C#'s, and a type's block is a legend, not run.

## Bind timings (PM0539)

Info, never an error, and only when the build asks for it with `-p:ProofmarkTimings=true`: each claim reports how long
it took to bind, at its line, and each member how long its claims took, at the member. A build whose inputs did not
change reports the times its binding last measured.

| Code | Example | Message |
|---|---|---|
| PM0539 | `1, 2 -- Add() --> 3`, built with `-p:ProofmarkTimings=true` | `bound in 812 µs (measured when last bound)` |

## Claims (PM06xx)

PM060x are scenario shapes, PM061x Gherkin syntax, PM062x claim lines and PM063x outlines. In the examples, `⏎`
starts a new line.

| Code | Example | Message |
|---|---|---|
| PM0601 | `When f()⏎When g()` | `a scenario has one call under test; move setup calls into Given` |
| PM0602 | `Given the card is declined` | `'the card is declined' is not an expression; Proofmark steps are expressions, e.g. _payments.Charge(card, amount) == Err(Declined)` |
| PM0603 | `When Answer(<step>)` with columns `answer`, `result` | `'<step>' has no Examples column; the columns are: answer, result` |
| PM0604 | a scenario with `Given a() == 1` only | `the scenario has no When; a scenario has one call under test, e.g. When cart, card -- _orders.Place(cart, card)` |
| PM0605 | a scenario with `When f()` only | `the scenario has no Then; say what the call gives, e.g. Then Ok(1)` |
| PM0606 | `When f()⏎Given a() == 1` | `a Given can't come after the When; a scenario reads Given, When, Then` |
| PM0607 | `And a() == 1` as the first step | `'And' continues the step before it, but there is none; start with Given, When or Then` |
| PM0608 | `When f()` in a Background | `a Background holds Given steps only; move 'When f()' into a scenario` |
| PM0609 | a step with a data table | `a step's data table or doc string means nothing to Proofmark; put the value in the step, or use Examples` |
| PM0610 | `not gherkin` | `'not gherkin' can't come here; expected the end of the text, a '# language:' line, tags, 'Feature:', a comment or a blank line` |
| PM0611 | a doc string never closed | `the doc string opened at 4:7 is never closed; close it with """ on its own line` |
| PM0612 | `\| a \|⏎\| b \| c \|` | `this row has 2 cells, but the table's first row has 1 cell; every row needs the same number of cells` |
| PM0613 | `@a b` | `'@a b' is not a tag: a tag can't contain whitespace` |
| PM0614 | `# language: fr` | `'fr' is not a supported language; Proofmark reads English Gherkin only` |
| PM0620 | `a -- f(a) -- g() --> 1` | `a claim has one call under test, but this one has 2 '--'; chain the calls in one operation, or move setup into a given` |
| PM0621 | `a -- --> 1` | `the claim has no operation; write inputs -- operation --> expected` |
| PM0622 | `f() -->` | `the claim has nothing after '-->'; write the expected outcome` |
| PM0623 | `f() --> 1    given` | `'given' needs a condition, e.g. given _payments.Charge(card, amount) == Err(Declined)` |
| PM0624 | `a, , b -- f() --> 1` | `an input is missing before this comma; write inputs as a, b -- operation` |
| PM0625 | `f() --> 1    given g() -->` | `a prior call needs a call and its outcome, e.g. given createPet(pet) --> Created` |
| PM0626 | `When f() --> 1` | `a When has no outcome; move '-->' and what follows into a Then step` |
| PM0627 | `Then` with nothing after it | `the step is empty; write an expression after 'Then'` |
| PM0628 | `(d = f() == 1)⏎(d = f() == 2)` in one block | `'d' is already defined at 1:2; give each definition its own name` |
| PM0630 | an Examples column `the result` | `'the result' is not a name; an Examples column is a name, e.g. answer` |
| PM0631 | `When f(<a>, a)` with a column `a` | `'a' names an Examples column; write <a> for the column, or rename the column` |

## Gherkin scenarios as tests (PM07xx)

| Code | Example | Message |
|---|---|---|
| PM0701 | `Given createPet(NewPet("Rex")) --> Created` gives `Conflict` | `setup failed: Given createPet(NewPet("Rex")) --> Created gave Conflict` |
| PM0702 | `Then response.total > 0` with total -5 | `Then response.total > 0 does not hold: total is -5` |
| PM0703 | Examples cell `Err(Declned)` | `Examples row 2, 'answer': Err(Declned) is not a value of IPayments.Charge's result; did you mean Declined?` |
| PM0704 | a Scenario Outline whose `Examples:` has a header row only | `the outline has Examples but no rows, so it never runs; add a row under the header, or make it a Scenario` |

## Wiring and fakes (PM08xx)

PM0801 is a verdict a generated fake reports at run time (Proofmark.Testing); the rest are generator errors at the
wiring class, method or Given. A doc claim that names scenario names (`_orders.Place("tea", "card") --> "out of stock"
given _inventory.Stock("tea") == 0`) is composed from the test project's one `[ProofmarkWiring]` class, with a fake
for each unwired collaborator from its exact Givens; its PM08xx are at the claim's line.

| Code | Example | Message |
|---|---|---|
| PM0801 | `_inventory.Stock("mug")` runs, but only `Stock("tea")` is given | `_inventory.Stock("mug") has no Given; the conditions cover Stock("tea")` |
| PM0805 | `[ProofmarkWiring] class OrdersWiring` | `OrdersWiring must be partial, so Proofmark can add to it` |
| PM0806 | a static wiring class | `a scenario can't make OrdersWiring: it is static; a wiring class needs a constructor without parameters` |
| PM0807 | a private wiring method | `OrdersWiring.Payments can't wire IPayments: a test can't reach it; make it internal or public` |
| PM0808 | `Orders()` and `StubOrders()` both return `IOrders` | `OrdersWiring.Orders and OrdersWiring.StubOrders both wire IOrders; keep one` |
| PM0809 | `Orders(TimeSpan timeout)` | `OrdersWiring.Orders takes 'timeout' as a TimeSpan; a wiring method takes interfaces, each wired or faked` |
| PM0810 | `Orders(IPayments p)` and `Payments(IOrders o)` | `OrdersWiring wires in a circle: Orders needs IPayments and Payments needs IOrders; fake one of them by removing its wiring method` |
| PM0811 | `store` is an `IPayments` in one method, an `IInventory` in another | `_store means IPayments in Orders and IInventory in Payments; rename one` |
| PM0812 | a Given on `_payments`, which `Payments()` wires | `_payments is wired by OrdersWiring.Payments, so a Given can't fake it; remove the Given, or the wiring method so it is faked` |
| PM0813 | `_shipping` in a scenario, not in the wiring | `_shipping is not in OrdersWiring; its names are _orders, _payments and _audit` |
| PM0814 | a fake for an interface with an event | `a fake for _clock can't implement IClock.Ticked: it is an event; wire IClock instead` |
| PM0815 | `Given _payments.Ping() == 1` for a void `Ping` | `_payments.Ping() returns nothing, so a Given can't give it a value` |
| PM0816 | `Stock("tea") == 0` and `Stock("tea") == 5` | `_inventory.Stock("tea") is given twice, as 0 and 5; keep one` |
| PM0817 | a wiring class the test project doesn't hold | `DeskWiring takes _clock as Shop.IClock, which this test project can't find; build the wiring class in it` |

## Hosts (PM09xx)

Reported by `HostCatalog` at the document's first line; a host's own reading errors use the host's own codes.

| Code | Example | Message |
|---|---|---|
| PM0901 | `notes.txt`, no host reads it | `no host reads 'notes.txt'; the hosts are yaml-claims` |
| PM0902 | two hosts read `add.claims.yaml` | `a and b each read 'add.claims.yaml'; a document has one host, so narrow what all but one of them read` |
| PM0903 | the host throws | `the yaml-claims host failed on 'add.claims.yaml'; the fault is in the host, not in the document` |
| PM0904 | text mapped to `other.yaml` | `the yaml-claims host mapped text to 'other.yaml' while reading 'add.claims.yaml'; a host maps text into the document it read` |

## Backends (PM10xx)

Reported by `proofmark run`, whose claims are run by a language's [backend](./18-backends.md). A claim that does not hold
is PM0501, PM0502 or PM0701 as in C#, and one that stops its backend is PM1002; every other code refuses the claim.

| Code | Example | Message |
|---|---|---|
| PM1001 | `-- pyton -m proofmark shop` | `the backend did not start: 'pyton' can't run (No such file or directory)` |
| PM1002 | `3 -- Kit.exit() --> runs`, which ends its process | `3 -- Kit.exit() --> runs does not hold: the backend stopped: it exited with code 3` |
| PM1003 | a backend answers `{"value":5}` | `the backend sent a value it did not encode: 5 encodes no value; a number is {"int":"5"} or {"double":"1.5"}` |
| PM1004 | `Shop.cost`, which `shop` lacks | `the Python backend has no member 'Shop.cost'; write the name it is found by, as docs/18-backends.md lists for each language` |
| PM1005 | `2 -- add() --> 2` for `add(a: int, b: int)` | `(2) does not fit Kit.add(a: int, b: int) -> int: 'b' is missing` |
| PM1006 | `1, 2 -- either() --> 1` for `(int, double)` and `(double, int)` | `(1, 2) fits more than one overload of Lab.either: Lab.either(a: int, b: double) -> string or Lab.either(a: double, b: int) -> string; name the one the block documents, such as Lab.either(int, double)` |
| PM1008 | `2, 3 -- add() --> 5 given clock.now() == 1` | `'given clock.now() == 1' sets up a stand-in or a fake, which a backend can't build; pass the value or a lambda instead` |
| PM1009 | `-- opaque() --> opaque() + 1` | `Opaque shows no fields, so CEL can't read it; call one of its members` |
| PM1010 | a claims block in a comment or a page that never closes | `this claims block never closes, so its claims are not run: the file ends first; close it under its first line` |
| PM1011 | a `claims fails` block with `2, 3 -- add() --> 5` | `2, 3 -- add() --> 5 holds, and its block says it fails` |
| PM1012 | a comment on `wide(short x)`, which the backend has no such overload of | `these claims are on wide(short), which is none of Lab.wide(x: int) -> string or Lab.wide(x: long) -> string or Lab.wide(x: std::string) -> string; write the one they call above them, such as Lab.wide(int)` |
