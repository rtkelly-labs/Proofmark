# Prior art

Running the examples in documentation is an old and good idea, and most languages have a tool for it. Proofmark is not
meant to replace any of them. It adds one thing beside them: a short notation for the cases, the same in every language.

**Keep the doc tests you have.** They show a reader how to use the code, in the reader's own language, which a claim can't.

## What each does well

| Tool | An example is | It is the better choice to |
|---|---|---|
| [Python doctest](https://docs.python.org/3/library/doctest.html) | a session at the prompt, `>>>` | show a session a reader can type; it comes with Python |
| [rustdoc](https://doc.rust-lang.org/rustdoc/write-documentation/documentation-tests.html) | a Rust program | show imports, `?` and ownership, and that wrong use does not compile |
| [Go examples](https://go.dev/blog/examples) | a function with an `// Output:` comment | show a whole use on the package's page, checked by the compiler |
| [Elixir](https://hexdocs.pm/ex_unit/ExUnit.DocTest.html) and [Haskell](https://github.com/sol/doctest) doctest | a session at the prompt | show a session, as in Python; Haskell's also takes QuickCheck properties |
| [yard-doctest](https://github.com/p0deje/yard-doctest), [doctest-js](https://github.com/supabase/doctest-js) | an `@example` with `#=>` or `//=>` | check the examples a project already has |
| [Deno](https://docs.deno.com/runtime/test/doc_tests/), [doctest for PHP](https://packagist.org/packages/texthtml/doctest), [doxytest](https://nessan.github.io/doxytest) | a fence of code with assertions | show and check any code, of any length |
| [byexample](https://github.com/byexamples/byexample) | a session, in many languages | check a tutorial that mixes languages and a shell |
| [Java snippets](https://openjdk.org/jeps/413) | code Javadoc shows, and can take from a file the build compiles | show code of any length; Javadoc itself runs none |

## What a claim adds

| | A doc test | A claim |
|---|---|---|
| Written in | the language | one notation for every language |
| Reads as | how to use it | what is true of it |
| One more case is | more code, or another prompt | one more line |
| A result matches | printed text, or an assertion you write | a value, with `_` for what does not matter |
| An error is | a traceback, an annotation or a `try` | `throws NotFound` |
| A callback is | a function you write | a lambda, or a name that stands in and records its calls |
| A failure is | at the example, as the tool reports it | at the claim's own line, with a code |

## What a claim gives up

- It is one more notation to learn, and nobody can paste it into a program.
- It says nothing about using the language: imports, ownership, generics, a `with` block, output.
- It needs the `proofmark` command and a [backend](./18-backends.md), and Go, Rust, C and C++ register their members.
- It sees values as CEL has them, so not what a type can only do in its own language.

## Which to write

| To | Write |
|---|---|
| show a newcomer how to call it | the language's own doc test |
| show several steps, or output | the language's own doc test |
| list the edge cases of one member | claims |
| state the same behaviour for several languages | one `.claims` file, as [every backend's example](../backends/example/shop.claims) is |
| test internals, or anything with real setup | an ordinary unit test |
| search for inputs nobody thought of | a property test: Hypothesis, QuickCheck or jqwik |

## Together

One doc comment can hold both, and each tool runs its own. The doctest shows the use and the claims list the cases:

```python from backends/python/example/tour.py
    """A title as a link has it.

    A doctest is a session to read; claims are the cases around it. Each tool runs its own.

    >>> slug("Hello, World")
    'hello-world'
```

Further down the same docstring, in a `` ```claims `` fence:

```python from backends/python/example/tour.py
    "Hello, World" -- slug() --> "hello-world"
    "  two   words  " -- slug() --> "two-words"
    "" -- slug() --> ""
```

```bash from backends/python/check.txt
proofmark run example/tour.py --minimum 17 -- python3 -m proofmark example/tour.py
python3 -m doctest example/tour.py
```

Go keeps the two apart, and `go test` runs both:

```go from backends/go/example/tour_test.go
func ExampleSlug() {
	fmt.Println(shop.Slug("Hello, World"))
	// Output: hello-world
}
```

| Beside | They stay apart because |
|---|---|
| Python doctest, Go examples | they read `>>>` and `Example` functions; CI runs both beside the samples' claims |
| rustdoc, Deno, doctest for PHP | they run fences of their own language, and leave a `` ```claims `` one alone |
| doctest-js, yard-doctest | they don't: both run every `@example`, and claims in one are a syntax error to them |

So where a tool runs `@example`, keep claims out of it. In JavaScript, put a `` ```claims `` fence above the first `@example`.
In any language, a `.claims` file is out of every other tool's way.

## What was borrowed

- Examples that can't go stale because they are run: Python's doctest.
- A block marked as failing, and held to it: rustdoc's `should_panic` and `compile_fail`.
- No header, since a comment is about what it documents: YARD, JSDoc and rustdoc.
- The language's own place for code in a comment: all of them.

The `>>>` prompt was left alone on purpose: Python's doctest would run the claims as its own.
