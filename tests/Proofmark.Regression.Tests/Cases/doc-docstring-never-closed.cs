// guards: an unclosed doc string in a doc comment reports on the block's own lines, and names where it opened
// expect: PM0611 at doc-docstring-never-closed.cs:9:25
public sealed class Orders
{
    /// <code lang="gherkin">
    /// Scenario: Pay
    ///   Given load() ──▶ Ok()
    ///     """
    ///     never closed
    /// </code>
    public int Place(int cart) => cart;
}
