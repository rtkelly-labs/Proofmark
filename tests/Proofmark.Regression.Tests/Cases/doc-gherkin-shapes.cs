// guards: doc Gherkin: a Background scenario reaches the round trip; a scenario-shape refusal maps to its doc line
// expect: PM0604 at doc-gherkin-shapes.cs:15:9
public sealed class Orders
{
    /// <code lang="gherkin">
    /// Background:
    ///   Given _payments.Charge(card, amount) == Ok(1)
    /// Scenario: Pay
    ///   When cart, card ── _orders.Place(cart, card)
    ///   Then Ok(201)
    /// </code>
    public int Place(int cart, int card) => 0;

    /// <code lang="gherkin">
    /// Scenario: Refund
    ///   Given total &lt; 0
    ///   Then Ok(1)
    /// </code>
    public int Refund(int cart) => 0;
}
