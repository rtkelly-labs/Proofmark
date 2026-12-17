# Retry: backoff and stand-ins

```text
3 -- DelayMs() --> 400
7 -- DelayMs() --> 5000    capped
3 -- Run(n => true, wait) --> 1    (wait not called)
3 -- Run(n => n == 2, wait) --> wait(100) runs
3 -- Run(n => false, wait) --> wait(200) runs    the last wait doubles
3 -- RunAsync(n => n == 3, sleep) --> sleep(200) runs
```

- The operation is a lambda in the claim; `wait` and `sleep` are stand-ins the claim never defines, so Proofmark
  records each call. `wait(100) runs` passes when some call had those arguments; `(wait not called)` when none ran.
- `RunAsync` returns a task and takes async delegates: the claim is written the same way and awaited for you.
