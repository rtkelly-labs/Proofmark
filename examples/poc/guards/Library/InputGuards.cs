using Ardalis.GuardClauses;

namespace Examples.InputGuardsDemo;

/// <summary>Example consumer of Ardalis.GuardClauses.</summary>
public static class InputGuards
{
    /// <summary>Rejects empty and whitespace-only names.</summary>
    /// <remarks>
    /// <code>
    /// "hello world" -- Required() --> "hello world"
    /// "0" -- Required() --> "0"
    /// "" -- Required() --> throws ArgumentException
    /// "   " -- Required() --> throws ArgumentException
    /// </code>
    /// </remarks>
    public static string Required(string name) => Guard.Against.NullOrWhiteSpace(name);

    /// <summary>Requires a strictly positive count.</summary>
    /// <remarks>
    /// <code>
    /// 1 -- Positive() --> 1
    /// 2147483647 -- Positive() --> 2147483647
    /// 0 -- Positive() --> throws ArgumentException
    /// -1 -- Positive() --> throws ArgumentException
    /// </code>
    /// </remarks>
    public static int Positive(int count) => Guard.Against.NegativeOrZero(count);
}
