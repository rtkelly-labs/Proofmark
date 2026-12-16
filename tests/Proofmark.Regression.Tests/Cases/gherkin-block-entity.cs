// guards: a Gherkin step in a doc comment maps its expression error past an entity to the source column
// expect: PM0104 at gherkin-block-entity.cs:9:32
public sealed class Orders
{
    /// <code lang="gherkin">
    /// Scenario: A large order
    ///   Given cart.total &gt; 100
    ///   When Place(cart)
    ///   Then cart.total &gt; (1 + 2
    /// </code>
    public int Place(int cart) => cart;
}
