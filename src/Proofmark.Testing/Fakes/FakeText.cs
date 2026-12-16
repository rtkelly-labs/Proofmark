using System.Globalization;

namespace Proofmark.Testing.Fakes;

/// <summary>
/// How fakes show calls in messages: values in claim notation (<see cref="Notation"/>), and each echoed call bounded so
/// input can't flood a log.
/// </summary>
internal static class FakeText
{
    /// <summary><c>["tea", 2]</c> ──▶ <c>("tea", 2)</c></summary>
    internal static string Arguments(IReadOnlyList<object?> arguments) =>
        "(" + string.Join(", ", arguments.Select(Notation.Describe)) + ")";

    /// <summary>Text over 60 characters ──▶ its first 59 and <c>…</c></summary>
    internal static string Bounded(string text) =>
        text.Length <= Notation.MaxText ? text : string.Concat(text.AsSpan(0, Notation.MaxText - 1), "…");

    /// <summary><c>1</c> ──▶ <c>once</c>, <c>2</c> ──▶ <c>twice</c>, <c>3</c> ──▶ <c>3 times</c></summary>
    internal static string Times(int count) => count switch
    {
        1 => "once",
        2 => "twice",
        _ => count.ToString(CultureInfo.InvariantCulture) + " times",
    };
}
