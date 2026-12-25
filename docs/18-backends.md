# Claims on other languages

Claims are read by one front end and checked in one CEL. A backend is the part a language adds: it finds the members
claims name, calls them, and turns their values into CEL's. C# has the [generator](./07-binding.md). Ten more languages
have a backend in `backends/`, run by [`proofmark run`](./17-cli.md): Python, JavaScript, TypeScript, Java, Go, Rust, C,
C++, PHP and Ruby. [Blood](#blood)'s is experimental.

The same file runs against each of them:

```claims from backends/example/shop.claims
Shop.price
    "tea" -- price() --> 250
    "hat" -- price() --> throws NotFound

Shop.total
    ["tea", "mug"] -- total(price => price) --> 900
    ["tea", "mug"] -- total(price => price / 2) --> 450
    [] -- total(discount) --> 0    (discount not called)

Shop.receipt
    ["tea", "mug"] -- receipt(print) --> print("mug", 650) runs

Cart.add
    Cart("ada") -- add("tea") --> Cart("ada", ["tea"])
    Cart("ada") -- add("tea").add("mug").total() --> 900
```

A claim can also sit in the code's own documentation; see [Claims in comments and pages](#claims-in-comments-and-pages).

`price => price / 2` is evaluated by Proofmark each time the member calls it, whatever language that is. `discount` and
`print` are defined nowhere, so they stand in: they record their calls and give the default of their result type.

## Claims in comments and pages

`proofmark run` takes source files and Markdown pages too, and runs the blocks of claims in them. Each language keeps
claims where its own documentation keeps examples, so its formatter and its documentation tool leave them as written:

| Language | Claims stand in | Sample |
|---|---|---|
| JavaScript, TypeScript | JSDoc's `@example` | [tour.mjs](../backends/javascript/example/tour.mjs), [tour.ts](../backends/typescript/example/tour.ts) |
| Java | Javadoc's `{@snippet lang="claims" :` to `}` | [Tour.java](../backends/java/src/test/java/Tour.java) |
| Go | an indented block, as gofmt writes code | [tour.go](../backends/go/example/tour.go) |
| Ruby | YARD's `@example`, or an indented block, as RDoc reads code | [tour.rb](../backends/ruby/example/tour.rb) |
| C, C++ | Doxygen's `@code{.claims}` to `@endcode` | [tour.c](../backends/c/example/tour.c), [tour.cpp](../backends/cpp/example/tour.cpp) |
| Python, Rust, PHP, Blood, and each of the others too | a `` ```claims `` fence | [tour.py](../backends/python/example/tour.py), [tour.rs](../backends/rust/example/tour.rs), [tour.php](../backends/php/example/tour.php), [tour.blood](../backends/blood/example/tour.blood) |

Each sample is the same small library, documented by the same 17 claims: values, a claim over two lines, definitions,
errors, lambdas, a stand-in, an object's methods, and a claim shown failing. CI compiles and runs every one, so copy from
the one in your language. Claims sit beside a language's own doc tests: [Prior art](./19-prior-art.md) says when to
write which.

```javascript from backends/javascript/example/shop.mjs
  /**
   * What one item costs.
   *
   * @example
   * "tea" -- price() --> 250
   * "hat" -- price() --> throws NotFound
   */
  static price(name) {
```

```go from backends/go/example/shop.go
// Price is what one item costs.
//
//	"tea" -- price() --> 250
//	"hat" -- price() --> throws NotFound
func Price(name string) (int, error) {
```

```java from backends/java/src/test/java/Tour.java
         * <p>It gives a new account, so this does not hold:
         *
         * <pre>{@code
         * ```claims fails
         * (ada = Account("ada", 100))
         * ada -- withdraw(30) --> ada
         * ```
         * }</pre>
         */
        public Account withdraw(int amount) {
```

```bash from backends/java/check.txt
proofmark run src/test/java/Tour.java --minimum 17 -- java -cp target/classes:target/test-classes proofmark.Backend
```

The claims are about what the comment documents: the name it declares, in the type or package it is in. A name the
claims don't call, or one two registered members have, leaves them unrun and says so. Then, and in a page, the block
names its member as a claims file does:

```claims from backends/example/shop.claims
Shop.price
    "tea" -- price() --> 250
```

A claim too long for a line goes on to the next while a bracket or a string is open, after an arrow, a comma, `=>` or
`throws`, and before an arrow, `runs` or `(x not called)`, so a formatter may break it. Each result is at its own line of
the source file.

- A block that never closes is PM1010, and none of its claims run.
- A fence marked `claims fails` shows claims that don't hold, and `claims refuses PMxxxx` ones that can't run. Both are
  held to it: PM1011 is a claim that holds after all, or a code no claim got. Put the fence in the language's own block.
- A comment that stops being read as claims would only run fewer of them. `--minimum 17` fails such a run.
- An `@example` or an indented block with no `-->` is an ordinary example, and is left alone.
- In a `/* */` comment, write a string's `*/` as `*\x2f`; in a Python docstring with a backslash, use `r"""`.
- A directory stands for its claims files, its pages, and the source files of the backend's language.
- `run` and each language's test helper read these blocks. The other commands read `.claims` files and C#, and `check`
  parses a page's.

## Overloads

A claim in a comment runs the overload declared under it, as in C#, whichever other would take the same arguments:

```java from backends/java/src/test/java/Overloads.java
    /**
     * The bits a long takes.
     *
     * {@snippet lang="claims" :
     * 7 -- width() --> 64
     * }
     */
    public static int width(final long value) {
```

In a claims file or a page, the header's types say which:

```claims from backends/rust/claims/rust.claims
Shop.width(i32)
    7 -- width() --> 32
Shop.width(i64)
    7 -- width() --> 64
```

Write a type as its language does; `_` is any type, and `[ ]` holds type arguments. Without types, the arguments decide,
and two overloads that fit alike are refused, never guessed at.

- TypeScript and Python (`@typing.overload`, from 3.11) run one function for all: a comment on it is about them all.
- Go, Rust, C and C++ have overloads when a name is registered twice. C gives its own type in braces:
  `"Shop.width(value: int {int64_t}) -> int"`.
- JavaScript, Ruby, PHP and Blood have none.

## Python

Classes, functions and constants are found by their names in the modules after `python -m proofmark`; type annotations
are the parameter types, and one that is missing takes any value.

```bash from backends/python/check.txt
proofmark run ../example/shop.claims example/shop.py -- python3 -m proofmark example/shop.py
```

Under pytest, each claim of a collected `.claims` file, or of a `` ```claims `` block in a `.py` file or a page, is a test. The plugin loads with the package, and the
`proofmark_modules` setting names the modules:

```bash from backends/python/check.txt
python3 -m pytest -p proofmark.pytest_plugin --rootdir . -o proofmark_modules=example/shop.py ../example/shop.claims example/shop.py tests
```

## JavaScript and TypeScript

A module's exports are found by name. JavaScript has no parameter types, so a wrong argument is found by the call. The
TypeScript backend reads the declared types, overloads included, and refuses it before the call.

```bash from backends/javascript/check.txt
proofmark run ../example/shop.claims example/shop.mjs -- node main.mjs example/shop.mjs
```

```bash from backends/typescript/check.txt
proofmark run ../example/shop.claims example/shop.ts -- node main.mjs example/shop.ts
```

`claims` makes a test of each claim with node:test's `test`, and is written to take Vitest's or Jest's as well:

```javascript from backends/javascript/example/shop.test.mjs
import { test } from "node:test";
import { claims } from "proofmark";

claims(test, ["../example/shop.claims"], ["example/shop.mjs"]);
```

A whole number crosses as an `int`, so an outcome of `2.0` is written `2`. A promise is awaited.

## Java

Classes are found on the class path, by simple name under a `using` line or by full name. Compile the code under test
with `-parameters`, so labelled inputs have names to match.

```bash from backends/java/check.txt
proofmark run ../example/shop.claims src/test/java/Shop.java -- java -cp target/classes:target/test-classes proofmark.Backend
```

```java from backends/java/src/test/java/ClaimsTest.java
    @TestFactory
    Stream<DynamicTest> claims() {
        return Claims.run("../example/shop.claims").stream().map(claim -> dynamicTest(claim.name(), claim::check));
    }
```

## Go

Go keeps no list of its functions, so a test registers the ones claims name. Parameter names are read from the source.

```go from backends/go/example/shop_test.go
func TestClaims(t *testing.T) {
	proofmark.Test(t, proofmark.New().
		Func("Shop.price", shop.Price).
		Func("Shop.total", shop.Total).
		Func("Shop.receipt", shop.Receipt).
		Error("NotFound", shop.ErrNotFound).
		Func("Cart", shop.NewCart).
		Func("Cart", func(owner string, names []string) shop.Cart { return shop.NewCart(owner, names...) }).
		Type("Cart", shop.Cart{}),
		"../../example/shop.claims", "shop.go")
}
```

A last `error` result that is not nil is what `throws` names: by its type, or by the name `Error` gave a sentinel. A panic
is `throws panic`. A `context.Context` parameter is filled in, and no claim writes it.

`go test` runs again when a claims file or a comment in the module changes. It caches a result whatever happens outside the
module, so for claims kept there, as these are, add `-count=1`:

```bash from backends/go/check.txt
go test -race -count=1 ./...
```

## Rust

A test target with `harness = false` registers what claims name, and runs them:

```rust from backends/rust/example/shop.rs
fn main() {
    let mut shop = Registry::new();
    shop.function("Shop.price", ["name"], price)
        .function("Shop.total", ["names", "discount"], total)
        .function("Shop.receipt", ["names", "line"], receipt)
```

`object!(Cart { owner, names })` lets claims hold a type and read those fields. An `Err` is what `throws` names, by its type
or its variant; a panic is `throws panic`; an `Option` parameter may be left out; `Rest<T>` takes the arguments left over.

## C and C++

Both register each member under its signature, and the program that does is the test: run it, or add it to CTest. In C a
function of a few lines reads the arguments and gives the value:

```c from backends/c/example/shop.c
static pm_value shop_price(const pm_value *a, size_t count) {
    (void)count;
    return pm_int(found(pm_to_string(a[0])));
}
```

```c from backends/c/example/shop.c
    pm_function(shop, "Shop.price(name: string) -> int", shop_price);
```

C++ reads the types from the function itself, and an exception is what `throws` names, by its type or a base's:

```cpp from backends/cpp/example/shop.cpp
        .function("Shop.price", {"name"}, price)
        .function("Shop.total", {"names", "discount"}, total)
        .function("Shop.receipt", {"names", "line"}, receipt);
    return shop.claims(argc, argv, "../example/shop.claims");
```

The program is a backend too, so `run` takes the claims in its source:

```bash from backends/c/check.txt
proofmark run example/shop.c -- build/check/shop
```

Both need POSIX: they do not build on Windows.

## PHP

The files after `proofmark-php` load the code under test; for a Composer project that is `vendor/autoload.php`.

```bash from backends/php/check.txt
proofmark run ../example/shop.claims example/shop.php -- php bin/proofmark-php example/shop.php
```

`Claims::run` is a PHPUnit data provider:

```php from backends/php/tests/ClaimsTest.php
    public static function shop(): array
    {
        return Claims::run(['../example/shop.claims'], ['example/shop.php'], dirname(__DIR__));
    }
```

PHP has one empty array, so an empty map crosses as an empty list.

## Ruby

```bash from backends/ruby/check.txt
proofmark run ../example/shop.claims example/shop.rb -- ruby exe/proofmark-ruby example/shop.rb
```

A function given last goes to the method as its block. `empty` also finds `empty?` and `empty!`. Under Minitest:

```ruby from backends/ruby/test/claims_test.rb
class ShopClaims < Minitest::Test
  Proofmark.tests(self, ["../example/shop.claims"], ["example/shop.rb"])
end
```

Ruby has no parameter types either, so a wrong argument is found by the call.

## Blood

This backend is experimental: Blood is an alpha whose releases may break it, so it is held to version 0.0.23, and its CI
job reports a failure without failing the build.

Blood has no reflection. A generator reads the signatures from the compiler and writes the backend as a program of the
workspace; run it again when they change, and delete the old one first if it stops the workspace loading. It lists each
member no claim can use, and why. The package `proofmark` holds the generator and what the program needs, and the project
calls it from a `main` of its own:

```blood from backends/blood/generate/generate.blood
pub fn main() -> u8 { provide { std.sys.Host } { proofmark.generate.command(std.os.args()) } }
```

```bash from backends/blood/check.txt
blood run generate.main -- --namespace shop.claims -o example/claims/main.blood shop
blood build shop.claims.main -o build/shop
proofmark run ../example/shop.claims example/shop.blood -- build/shop
```

From a test:

```blood from backends/blood/example/shop_tests.blood
test "the shop's claims hold" {
    provide { std.sys.Host } { proofmark.claims("../example/shop.claims", ["blood", "run", "shop.claims.main"])? }
}
```

- `throws` names an error by its type or its variant. An `Err` that a member returns is thrown too.
- A struct is made by its `new`, or else by its public fields; an enum by its variants, `Status.Open()`, and
  `variant` reads which it is.
- Only the last arguments can be left out, as in Blood. `proofmark.Rest<T>` takes the arguments left over, and
  `proofmark.Value` any value.
- `--provide LAYER` gives the members a service that has no default: `--provide lab.Rates.Fixed(2)`.
- A function parameter should pass failures on, `i64 -> i64 fails E`. One that can't fail gets a zero or an empty value
  when the claim's lambda throws, and the claim gets what was thrown once the member returns.
- A trap, such as an overflow, ends the process, so `throws` can't name it, and the claim fails with PM1002.
- Generic functions, `fn` pointers, and types that are linear or can't be copied can't be claimed on.

## What differs from C#

- A header is a member's name, `Shop.price` or `Shop.price(_, int)`; operators, indexers and documentation IDs are C#'s.
- `given` takes only a call that must hold first, as in `given c.increment() --> 2`. A fake needs a
  [wiring class](./08-wiring.md), so with a backend pass a lambda or a stand-in instead.
- A lambda is a call's argument or a definition's value, never an input.
- A claim's macros can't call the backend: `[1, 2].map(x, x * 2)` is CEL alone. A macro over what the member gave is fine.
- Two objects are equal when their language says so, or when they have one type and equal fields.
- Claims run in a process of the backend's. One that ends it, or outlasts `--timeout`, fails alone, and the next claim
  starts another. A backend has a minute to start, however short `--timeout` is.

## Write a backend

A backend reads one JSON message a line on standard input and answers on standard output. Each of its messages starts
with the character U+001E and ends with a line feed; anything else it prints is the code under test talking, and is
passed on. It ends when its input does.

| The engine asks | The backend answers |
|---|---|
| `{"op":"hello","protocol":1}` | `{"hello":{"protocol":1,"language":"Go","comments":{…}}}` |
| `{"op":"bind","member":"Kit.add"}` | `{"bound":[{"parameters":[{"name":"a","type":"int"}],"result":"int"}]}`, one entry an overload, none when there is no such member |
| `{"op":"call","member":"Kit.add","overload":0,"arguments":[…]}` | `{"value":…}`, `{"threw":{"types":["KeyError","Exception"],"message":"…"}}`, or `{"refused":"…"}` when a value can't cross |
| `{"op":"show","object":{"object":"o1"}}` | `{"value":…}`, the object with its fields as they are now |
| `{"op":"equal","left":…,"right":…}` | `{"value":true}` when the language calls the two equal |
| `{"op":"reset"}` | `{"value":null}`, once the claim's objects are forgotten |

`comments` is how the language plugs in its [comments](#claims-in-comments-and-pages), and any part may be left out:

```javascript from backends/javascript/backend.mjs
const COMMENTS = { files: [".js", ".mjs", ".cjs", ".jsx", ".ts", ".mts", ".cts", ".tsx"], blocks: [{ open: "@example" }] };
```

`files` are its source files' extensions. A block of `blocks` is `open` with a `close`, the lines around it; `open` alone, a
tag whose block ends at the next `@` tag; or `indent`, the space before each of its lines. The `` ```claims `` fence needs
no entry. `above` is true when a comment is under what it documents, as a docstring is. `members` is every member's name,
from a language that registers them.

A fault of the backend's own is `{"error":"…"}`. During a call it may send
`{"op":"invoke","function":"f1","arguments":[…]}` to call a function the claim passed. The engine answers with `value` or
`threw`, and may ask for something else first.

A parameter may also be `optional`, `variadic` (the last one), or `named` (only a label fills it). A method's first parameter
is its object; a constructor is bound by its type's name; a constant has no parameters. Types are `int`, `uint`, `double`,
`bool`, `string`, `bytes`, `null`, `timestamp`, `duration`, `dyn`, `list(T)`, `map(K, V)`, `function(A, B) -> R` or an object
type's name, with `?` after one that takes null.

So that a header or a comment can pick an overload, `"spelled":["long"]` gives every name a parameter's type is declared
by, `""` for none. The object is named `this` or `self`. An overload marked `"implementation":true` runs the others.

| Value | JSON |
|---|---|
| null, a bool, a string, a list | itself |
| a number | `{"int":"5"}`, `{"uint":"5"}`, `{"double":"1.5"}`; also `NaN`, `Infinity`, `-Infinity` |
| bytes, a map | `{"bytes":"AP8="}`, `{"map":[["a",{"int":"1"}]]}` |
| a time, a duration | `{"timestamp":"2024-02-29T00:00:00Z"}`, `{"duration":"1.5s"}` |
| an object | `{"object":"o1","type":"Cart","view":{"map":[…]}}`; `view`, its fields, may be left out |
| a function the claim passed | `{"function":"f1","arity":2}`; `arity` may be left out |
| an argument left out | `{"absent":true}` |

Write the kit's library in the language ([`backends/python/kit/kit.py`](../backends/python/kit/kit.py) is one), then
`proofmark conform -- <backend>` until it conforms. A signature the engine can read is all it needs from a language without
reflection; one without types may give `dyn` throughout.
