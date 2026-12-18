# Money: a value type

An amount in minor units, so arithmetic never rounds.

```text
3, 75 -- Gbp() --> Pence(375)
250 --> Pence(250)                                              an implicit conversion
Gbp(3, 75) --> 3.75                                             an explicit one, cast by the claim
Gbp(1, 50) + Gbp(2, 25) --> Gbp(3, 75)                          an operator claim runs the operator
[Gbp(1, 50), Gbp(2, 25)] -- Sum() --> Gbp(1, 50) + Gbp(2, 25)   the outcome uses Money's own +
[Gbp(1), Usd(1)] -- Sum() --> throws InvalidOperationException  two currencies never add
Gbp(10) -- Split(3) --> [Pence(334), Pence(333), Pence(333)]    no penny lost
Gbp(3, 75) -- ToString() --> "GBP 3.75"                         the same in every culture
```

Pending, for the engine (each stays in the doc with the code it gets):

- A claim that calls an operator by its method name (`Gbp(1, 50), Gbp(2, 25) -- op_Addition() --> Gbp(3, 75)`, and `*`
  and `<`) is PM0524: C# can't call an operator explicitly; write the operator instead, as above. Five claims.
