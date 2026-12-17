# Durations: a parser returning a result

```text
"1m30s" -- Parse() --> Seconds(90)
"5x" -- Parse() --> Failed(2, "unknown unit 'x'; use h, m or s")
"1s1m" -- Parse() --> Failed(4, "'m' can't follow 's'; write the largest unit first")
90 -- Format() --> "1m30s"
```

`Seconds` and `Failed` are registered factories (`DurationTags`), so a failure claim states the column and the
whole message: the doc shows a reader exactly what they will see.
