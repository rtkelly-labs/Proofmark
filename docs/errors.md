# Proofmark error catalogue

Every diagnostic and runtime error has a stable code, listed here once. A test in each layer's suite fails when a
code is used but not listed, listed but not used, or listed twice. Messages are one sentence in Proofmark's words,
then a hint after a semicolon when the fix is known; a rendered diagnostic adds the position, the source line (at
most 60 characters of it) and a caret. A message that names another position (PM0102, PM0104, PM0105 for a
missing `:`) carries it as `Diagnostic.Related`, so a host maps it into its document as it maps the caret.

Ranges: PM01xx syntax, PM02xx types, PM03xx runtime, PM04xx macros, named arguments and lambdas (Proofmark.Cel).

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
| PM0112 | `a.1` | `expected a field name after '.', but found '1'` |
| PM0113 | `Msg{a: 1}` | `Proofmark has no message construction; write a map, as in {"name": value}` |
| PM0114 | `.a` | `a name can't start with '.'; Proofmark has no namespaces` |
| PM0115 | `1e999` | `1e999 is out of the double range` |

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
| PM0311 | a pattern slower than a second | `matches() gave up on "…": it took longer than a second` |
| PM0312 | `x` unbound | `'x' has no value` |
| PM0313 | `foo(1)` unchecked | `there is no function 'foo'` |
| PM0314 | `string(b'\xff')` | `string() needs bytes that are valid UTF-8` |
| PM0315 | `[1][0.5]` | `a list index must be a whole number, but it was 0.5` |
| PM0316 | `(1).a` unchecked | `'.a' needs a map, but got an int` |
| PM0317 | a tree built in code 251 levels deep | `the expression nests more than 250 levels deep` |
| PM0318 | `xs.all(x, xs.all(y, true))` over 1,001 items | `the evaluation took more than 1000000 steps; it does too much work to finish` |

## Macros, named arguments and lambdas (PM04xx)

Named arguments and lambdas belong to the spec surface. Strict CEL (`Proofmark.Cel`'s `Parser`) refuses each of them,
wherever it stands, with PM0409 or PM0410.

| Code | Example | Message |
|---|---|---|
| PM0401 | `xs.all(x)` | `all() takes a variable name and a condition, as in xs.all(x, x > 0)` |
| PM0402 | `has(a)` | `has() takes a field selection, as in has(order.discount)` |
| PM0403 | `f(a: 1, 2)` | `a positional argument can't follow the named argument 'a'; name it too, or move it before 'a'` |
| PM0404 | `f(a: 1, a: 2)` | `the call names the argument 'a' twice; pass each argument once` |
| PM0407 | `x => x` | `a lambda can only be an argument to a call or the value of a definition` |
| PM0408 | `f((a, a) => a)` | `the lambda names 'a' twice; give each parameter its own name` |
| PM0409 | `f(a: 1)` in strict CEL | `named arguments aren't CEL; pass 'a' by position` |
| PM0410 | `f(() => 1)` in strict CEL | `lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)` |
