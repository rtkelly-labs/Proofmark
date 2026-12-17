# Slugs: strings

```text
"Hello, World!" -- From() --> "hello-world"
"Crème brûlée" -- From() --> "creme-brulee"
"TITLE" -- From() --> "title"    the same in every culture, Turkish included
"hello--world" -- IsSlug() --> false
"hello-big-world", 11 -- Truncate() --> "hello-big"
```

Strings are CEL strings, so a claim reads like the example in a spec. The `TITLE` claim guards invariant casing:
CI reruns the suites under tr-TR, where `"TITLE".ToLower()` is `"tıtle"`.
