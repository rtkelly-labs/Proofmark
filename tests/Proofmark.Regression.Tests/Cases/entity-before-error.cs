// guards: an expression error after an XML entity lands on the source column, past the entity's extra characters
// expect: PM0103 at entity-before-error.cs:6:29
public sealed class Box
{
    /// <code>
    /// 2 ── Map(x =&gt; x +) ──▶ 3
    /// </code>
    public int Map(System.Func<int, int> f) => f(2);
}
