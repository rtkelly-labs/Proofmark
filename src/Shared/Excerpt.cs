namespace Proofmark;

/// <summary>
/// How a message quotes text it did not write, so input can't flood it: one convention for every Proofmark assembly,
/// compiled into each that can't see another's (linked from <c>src/Shared</c>).
/// </summary>
internal static class Excerpt
{
    /// <summary>The most characters an excerpt holds, its ellipsis included.</summary>
    public const int Max = 60;

    /// <summary>
    /// Text of at most 60 characters ──▶ itself; longer ──▶ its first 59 and <c>…</c>, or its first 58 when the 59th
    /// would split a surrogate pair.
    /// </summary>
    public static string Of(string text) =>
        text.Length <= Max ? text : $"{text.Substring(0, char.IsHighSurrogate(text[Max - 2]) ? Max - 2 : Max - 1)}…";
}
