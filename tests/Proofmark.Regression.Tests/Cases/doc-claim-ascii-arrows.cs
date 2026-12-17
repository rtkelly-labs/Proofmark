// guards: ASCII arrows, escaped or not, split a doc claim only with white space around them; 1--2 stays CEL
// expect: nothing
public static class Calc
{
    /// <code>
    /// 1, 2 -- Add(a, b) --&gt; 3
    /// 1--2 --> -1
    /// x -- Sub(x, 1--2) --> x + 3    given f(1--2) --> Ok
    /// </code>
    public static int Add(int a, int b) => a + b;
}
