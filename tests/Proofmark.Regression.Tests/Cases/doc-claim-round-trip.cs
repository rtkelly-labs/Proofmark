// guards: doc claim lines with an exception, a stand-in call and a note reach the round trip unchanged
// expect: nothing
public static class Calc
{
    /// <code>
    /// 1, 2 ── Add(a, b) ──▶ 3
    /// [] ── Sum() ──▶ throws ArgumentException
    /// x ── Apply(f) ──▶ f(x) runs    (g not called)
    /// </code>
    public static int Add(int a, int b) => a + b;
}
