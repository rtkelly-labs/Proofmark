# Orders: a lifecycle

An order is pending, then paid, then shipped, and can be cancelled until it ships. `Apply` is the whole state
machine; each claim is one transition or one refusal.

```text
Pending -- Apply(Pay) --> Paid
Paid -- Apply(Ship) --> Shipped
Pending -- Apply(Ship) --> throws InvalidOperationException    an unpaid order never ships
[Pay, Cancel] -- Replay() --> Cancelled
Shipped -- CanCancel() --> false
Pending -- Notify(Pay, tell) --> tell(Paid) runs
Pending -- Notify(Ship, tell) --> throws InvalidOperationException    (tell not called)
```

- Statuses and events are registered names (`OrderTags` in `Samples.Tests/Tags.cs`), so the claims read as the domain.
- `Apply` is an extension method: the input is its receiver.
- `tell` is a stand-in: the claim never defines it, so Proofmark records its calls. `tell(Paid) runs` checks it was
  called with `Paid`; `(tell not called)` checks a refused event tells no one.
