# Claims on other languages

Claims are read by one front end and checked in one CEL. A backend is the part a language adds: it finds the members
claims name, calls them, and turns their values into CEL's. C# has the [generator](./07-binding.md); a backend for another
language is a program the engine in `src/Proofmark.Backends` talks to, run by [`proofmark run`](./17-cli.md).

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
| `{"op":"hello","protocol":1}` | `{"hello":{"protocol":1,"language":"Go"}}` |
| `{"op":"bind","member":"Kit.add"}` | `{"bound":[{"parameters":[{"name":"a","type":"int"}],"result":"int"}]}`, one entry an overload, none when there is no such member |
| `{"op":"call","member":"Kit.add","overload":0,"arguments":[…]}` | `{"value":…}`, `{"threw":{"types":["KeyError","Exception"],"message":"…"}}`, or `{"refused":"…"}` when a value can't cross |
| `{"op":"show","object":{"object":"o1"}}` | `{"value":…}`, the object with its fields as they are now |
| `{"op":"equal","left":…,"right":…}` | `{"value":true}` when the language calls the two equal |
| `{"op":"reset"}` | `{"value":null}`, once the claim's objects are forgotten |

A fault of the backend's own is `{"error":"…"}`. During a call it may send
`{"op":"invoke","function":"f1","arguments":[…]}` to call a function the claim passed. The engine answers with `value` or
`threw`, and may ask for something else first.

A parameter may also be `optional`, `variadic` (the last one), or `named` (only a label fills it). A method's first parameter
is its object; a constructor is bound by its type's name; a constant has no parameters. Types are `int`, `uint`, `double`,
`bool`, `string`, `bytes`, `null`, `timestamp`, `duration`, `dyn`, `list(T)`, `map(K, V)`, `function(A, B) -> R` or an object
type's name, with `?` after one that takes null.

| Value | JSON |
|---|---|
| null, a bool, a string, a list | itself |
| a number | `{"int":"5"}`, `{"uint":"5"}`, `{"double":"1.5"}`; also `NaN`, `Infinity`, `-Infinity` |
| bytes, a map | `{"bytes":"AP8="}`, `{"map":[["a",{"int":"1"}]]}` |
| a time, a duration | `{"timestamp":"2024-02-29T00:00:00Z"}`, `{"duration":"1.5s"}` |
| an object | `{"object":"o1","type":"Cart","view":{"map":[…]}}`; `view`, its fields, may be left out |
| a function the claim passed | `{"function":"f1","arity":2}`; `arity` may be left out |
| an argument left out | `{"absent":true}` |

Write the kit's library in the language (`tests/Proofmark.KitBackend` is one in C#), then
`proofmark conform -- <backend>` until it conforms. A signature the engine can read is all it needs from a language without
reflection; one without types may give `dyn` throughout.
