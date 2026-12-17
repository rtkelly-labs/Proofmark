# Proofmark error catalogue

Every diagnostic and runtime error has a stable code, listed here once. A test in each layer's suite fails when a
code is used but not listed, listed but not used, or listed twice. Messages are one sentence in Proofmark's words,
then a hint after a semicolon when the fix is known; a rendered diagnostic adds the position, the source line (at
most 60 characters of it) and a caret. A message that names another position (PM0102, PM0104, PM0105 for a
missing `:`, PM0611 and PM0628) carries it as `Diagnostic.Related`, so a host maps it into its document as it maps the caret.

Ranges: PM01xx syntax, PM02xx types, PM03xx runtime, PM04xx macros, named arguments and lambdas (slice 1); PM05xx claims and the
generator, PM06xx scenarios, PM07xx Gherkin scenarios run as tests, PM08xx wiring and fakes, PM09xx hosts.

A doc claim that does not become a test is a build error at its line. While a library adopts Proofmark, set
`<ProofmarkClaimSeverity>warning</ProofmarkClaimSeverity>` in the test project: the codes a claim's own text can cause
(PM01xx, PM02xx, PM04xx, PM0510–PM0530 but PM0526, and PM06xx) become warnings, kept warnings under
`TreatWarningsAsErrors`, and the claims that bind run. A projection's shape (PM0526), wiring (PM08xx), hosts (PM09xx)
and a generator that throws (CS8785) stay errors, as do Gherkin scenarios run as tests (PM07xx). The default, `error`,
is what CI should run.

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
| PM0215 | `[?1]` | `'?' marks an optional element, so it needs an optional, but this one is an int; drop the '?', or write optional.of(x)` |
| PM0216 | `[1].optMap(x, x)` | `optMap() works on an optional, but got a list of ints` |
| PM0217 | `optional.of(1).optFlatMap(x, x)` | `optFlatMap() needs a transform that gives an optional, but it gives an int; use optMap() for a plain value` |

## Runtime (PM03xx)

Runtime errors are values, never exceptions. `Evaluator.Evaluate` is bounded: a step is a node evaluated or a loop
turn, `+` on lists, strings and bytes costs one more per element it builds, and the default limit is a million steps.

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

Named arguments and lambdas belong to the spec surface (claims and Gherkin steps, read by `Proofmark.Scenarios`).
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

The claim-line rules slice 2 owns; the rest of PM05xx belongs to the generator. Examples are one-line claims.

| Code | Example | Message |
|---|---|---|
| PM0510 | `f() --> None    (log(1) runs)` | `notes are prose or (x not called); move 'log(1) runs' to the outcome` |
| PM0511 | `await f(1) --> 1` | `Proofmark has no async: tasks are awaited for you; write f(1)` |

## Claims bound to their members (PM0520–PM0531)

Why a doc claim did not become a test. Each is a build error at the claim's own doc line, and the claim is left out of
the tests, so no generated code reaches the compiler with an error (no `CSxxxx` reaches the user). Examples document
`static int Add(int a, int b)` in `Calc`. When public types of the documented member's assembly (a static class, an enum) define a name PM0520
can't find, its hint names them instead: `Lib.Sums defines it: register it with [assembly: ProofmarkFunctions(typeof(Lib.Sums))]`.

| Code | Example | Message |
|---|---|---|
| PM0520 | `2, 3 -- Add() --> Sum(5)`, nothing defines `Sum` | `'Sum' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]` |
| PM0521 | `Some(1)`, registered by `Tags` and `Others` | `'Some' is registered by Tags and Others; register only one of them with [assembly: ProofmarkFunctions(typeof(...))]` |
| PM0522 | `2, 3 -- Add() --> 5    given f() == 1` | `'given f() == 1' sets up a stand-in or a fake, which is not run as a test yet` |
| PM0523 | the test project doesn't reference the library | `Lib.Calc.Add(int,int) is not in the assemblies this project references; reference the project it is documented in` |
| PM0524 | `2, "three" -- Add() --> 5` | `'2, "three" -- Add() --> 5' does not compile against Calc.Add(int, int): Argument 2: cannot convert from 'string' to 'int'` |
| PM0525 | `Some(5) -- Map(f) --> Some(f(5))` | `'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)` |
| PM0526 | `[ProofmarkProjection] static object CompareAs<T>(T value)` in a registered class | `Tags.CompareAs can't be a projection: a generic projection takes a generic type over its own type parameters, each without constraints, such as CompareAs<T>(Result<T> result)` |
| PM0527 | `[] -- Any() --> false`, documenting `static bool Any<T>(IEnumerable<T> items)` | `'[] -- Any() --> false' never says what T is, nor does [], so Sums.Any<T>(IEnumerable<T>) has nothing to take it from; give an input, a lambda's result or the outcome a value of that type` |
| PM0528 | `2, 3 -- Add() --> 5`, `Add` marked `[Obsolete("use Sum")]` (a warning) | `'2, 3 -- Add() --> 5' compiles with C#'s warning CS0618: 'Calc.Add(int, int)' is obsolete: 'use Sum'` |
| PM0529 | a `.claims` file header `T:Lib.Calc` | `'T:Lib.Calc' names a type; a claims file names a method (M:) or a property (P:), such as M:Lib.Calc.Add(System.Int32,System.Int32)` |
| PM0530 | a `.claims` file line `adds two numbers` under a header | `'adds two numbers' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment` |
| PM0531 | `Count("a", "b") --> 2`, documenting `Count<TError>(params TError[])` beside `Count<T>(params string[])` | `'Count("a", "b") --> 2' calls Errors.Count<T>(params string[]), not Errors.Count<TError>(params TError[]): C# picks that overload for these arguments whatever types the call writes; give arguments only Errors.Count<TError>(params TError[]) takes` |

A claim runs the member it documents, never another overload of its name. The documented member's type parameters
are solved from the claim's typed inputs (`Ok(1)`, `"x"`), its lambdas' constant results (`e => 0`) and its typed
outcome; a registered call fixes what its overloads that give the place's own type agree on (`Ok(1)` at a
`Result<T, TError>` says `T` is `int` through `Ok<T, TError>(T)`, and nothing of `TError`). A tag has no type of its
place's own: a registered value such as `None`, an empty list `[]`, or a registered call C# may bind to another overload
than the one its place takes, such as `Fail<T>(params string[]) : Result<T>`. Each tag is written as its place's
solved type: `None` becomes `(Option<string>)(None)`, `[]` as a `Bag` receiver `(Bag)([])`, `Fail(["no"])` becomes
`Fail<int>(["no"])`, and a list of tags an array of the place's element type. A claim on a generic, overloaded or
conversion member is then pinned to it: a generic method's call writes its type arguments (`Map<int, int>(…)`), an
overloaded member's arguments are cast to their places' types (a list an array doesn't convert to is spread into a
collection expression, and a value that doesn't convert implicitly is left to C#, whose error names it), and a
conversion claim casts its operand to the operator's result (`(Money)(250)`). A type parameter nothing in the claim
says is PM0527: none is invented, even where C# would bind another overload as written (`Fail(["no"]) -- Map(x => x +
1) --> Fail(["no"])` on `Map<T, U>(Result<T>, Func<T, U>)` never says what `T` is; `Ok(1)` would). A place an
expression C# types itself stands at (`1 + 1`, `x => x + 1`) is C#'s to infer, and such a claim is not pinned. A claim
pinned to an overloaded member or a conversion is checked after it compiles: one whose call C# still binds to another
overload, as it does `Count<string>("a")` to `Count<T>(params string[])` over `Count<TError>(params TError[])`, or whose
cast applies no conversion, its value already the operator's result type, is PM0531. A claim's pure CEL (literals, operators, lists, maps, and macros over them) is typed with the Checker's rules: one CEL
refuses keeps the Checker's PM02xx at the operator (`1, 2 -- Add() --> 1 + 1.5` is PM0202), and the rest runs as CEL
does, ints 64-bit and checked. Names .NET types (a call, a member, a lambda's parameters) are C#'s to decide.
Claims never say async: a plain input at a place that takes a `Task<T>` or `ValueTask<T>` is given as a completed one,
and a lambda for a delegate that returns one is written async.
A claim checks a stand-in at a delegate parameter of the documented member: `(f not called)` and `f(1) runs` name it
by the parameter or by the name the claim passes. A lambda or a definition passed there records its calls; a name the
claim never defines becomes a delegate that records its calls and returns a default (a completed task for a task),
unless the call infers a type argument from what it returns (`Map(f)`), which only a definition can give. A note fails
as PM0502 when the stand-in ran, and `f(1) runs` as PM0501 when no call had those arguments; a check on a name
nothing records could never fail, so it is PM0525 (`2, 3 -- Add() --> 5    (log not called)` gives `'(log not called)'
checks a stand-in the claim passes no lambda or name for, which is not run as a test yet`).
A `.claims` file ([claims-files.md](claims-files.md)) names each member by documentation ID: a header no referenced
assembly has is PM0523 at the header's line (`M:Lib.Calc.Ad(System.Int32,System.Int32) is not in the assemblies this
project references; check the package reference and the documentation ID`), a line that names no member (a type,
field or event header, a margin line that is no ID, or a claim under no header) is PM0529, and an indented line that is
neither a claim nor a definition is PM0530: a claims file has no prose.
A registered class's `[ProofmarkProjection]` method says how claims compare and write a type whose own
equality doesn't (a `VoidResult` as `Unit` or its list of errors); claims never compare by reflection. A generic one
takes a generic type over its own type parameters (`CompareAs<T>(Result<T> result)`, each without constraints, one for
each generic type) and is registered for each closed type of it the bound claims compare: the documented member's
result and the outcome as the claim's typing closes them, or as C# binds the claim where the typing can't. A closed
projection of the same type is the one used.

## Scenarios (PM06xx)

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
for each unwired collaborator from its exact Givens; its PM08xx are at the claim's line. PM0802 is reserved for refusing open conditions. PM0803 and PM0804 are retired: a
collaborator nobody names is faked, and a fake's "not called" is PM0502.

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
| PM0814 | a fake for an interface with a property | `a fake for _clock can't implement IClock.Now: it is a property; wire IClock instead` |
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
