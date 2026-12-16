namespace Proofmark.Values;

public static partial class ValueOperations
{
    /// <summary>Logical not.</summary>
    /// <param name="operand">The operand.</param>
    /// <returns><c>!true ──▶ false</c>, <c>!1 ──▶ error</c>.</returns>
    public static Value Not(Value operand) => operand switch
    {
        ErrorValue => operand,
        BoolValue b => Value.Of(!b.Truth),
        _ => Errors.Needs("'!'", "a bool", operand),
    };

    /// <summary>
    /// Logical and, over operands that are both already evaluated. <c>false</c> on either side wins over an error
    /// or a non-bool on the other, in either order; otherwise an error passes through.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>false &amp;&amp; error ──▶ false</c>, <c>error &amp;&amp; false ──▶ false</c>, <c>true &amp;&amp; error ──▶ error</c>.</returns>
    public static Value And(Value left, Value right) => Junction(left, right, absorbing: false, "'&&'");

    /// <summary>
    /// Logical or, over operands that are both already evaluated. <c>true</c> on either side wins over an error or
    /// a non-bool on the other, in either order; otherwise an error passes through.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>true || error ──▶ true</c>, <c>error || true ──▶ true</c>, <c>false || error ──▶ error</c>.</returns>
    public static Value Or(Value left, Value right) => Junction(left, right, absorbing: true, "'||'");

    /// <summary>The conditional <c>c ? a : b</c>: only the branch chosen is evaluated.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="whenTrue">Evaluates the branch for <c>true</c>.</param>
    /// <param name="whenFalse">Evaluates the branch for <c>false</c>.</param>
    /// <returns><c>true ? 1 : 2 ──▶ 1</c>, <c>1 ? 1 : 2 ──▶ error</c>.</returns>
    public static Value Conditional(Value condition, Func<Value> whenTrue, Func<Value> whenFalse) => condition switch
    {
        ErrorValue => condition,
        BoolValue { Truth: true } => whenTrue?.Invoke() ?? Value.Null,
        BoolValue => whenFalse?.Invoke() ?? Value.Null,
        _ => Errors.Needs("'?'", "a bool condition", condition),
    };

    /// <summary>Whether a value is anything but <c>false</c>; the loop condition of <c>all</c> and <c>exists</c>.</summary>
    internal static Value NotStrictlyFalse(Value operand) => Value.Of(operand is not BoolValue { Truth: false });

    private static Value Junction(Value left, Value right, bool absorbing, string op)
    {
        if (left is BoolValue l && l.Truth == absorbing)
        {
            return left;
        }

        if (right is BoolValue r && r.Truth == absorbing)
        {
            return right;
        }

        if (left is BoolValue && right is BoolValue)
        {
            return left;
        }

        return left as ErrorValue
            ?? right as ErrorValue
            ?? Errors.Needs(op, "bools", left is BoolValue ? right : left);
    }
}
