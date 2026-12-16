// guards: a doc claim block decodes entities, resolves its definitions, binds to its member and survives the round trip
// expect: nothing
public sealed class Box
{
    /// <summary>Maps the value.</summary>
    /// <code>
    /// (big = Limit() == 100)
    /// 2 ── Map(x =&gt; x + 1) ──▶ 3    given big
    /// </code>
    public int Map(System.Func<int, int> f) => f(2);
}
