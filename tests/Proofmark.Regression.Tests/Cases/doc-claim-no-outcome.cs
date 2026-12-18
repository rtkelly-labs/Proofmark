// guards: a claim-line refusal in a doc comment lands on the arrow's source column
// expect: PM0622 at doc-claim-no-outcome.cs:6:19
public static class Calc
{
    /// <code>
    /// Add(1, 2) ──▶
    /// </code>
    public static int Add(int a, int b) => a + b;
}
