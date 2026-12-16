using System.Globalization;
using System.Text;

namespace Proofmark.Testing.Gherkin;

/// <summary>
/// The failure messages of a running Gherkin scenario. A failed setup names the <c>Given</c> that broke, not the
/// <c>Then</c>; a predicate that does not hold shows the values its subject had.
/// </summary>
internal static class GherkinMessages
{
    /// <summary>The most characters of one value a message quotes.</summary>
    internal const int MaxQuoted = 60;

    /// <summary>The most subject values a message lists before it counts the rest.</summary>
    internal const int MaxListed = 10;

    /// <summary>
    /// The <c>PM0701</c> message for a <c>Given</c> prior call that did not give what it claims.
    /// <para><c>(createPet(NewPet(name: "Rex")) ──▶ Created, Conflict) ──▶ "PM0701 setup failed: Given createPet(NewPet(name: "Rex")) ──▶ Created gave Conflict"</c></para>
    /// </summary>
    /// <param name="given">The <c>Given</c> step's text, after its keyword.</param>
    /// <param name="gave">The value the call gave, in house notation.</param>
    internal static string SetupFailed(string given, string gave) =>
        "PM0701 setup failed: Given " + given + " gave " + Quote(gave);

    /// <summary>
    /// The <c>PM0702</c> message for a <c>Then</c> predicate that does not hold, with the values its subject had, in
    /// the order the predicate names them.
    /// <para><c>(response.total > 0, [total: -5]) ──▶ "PM0702 Then response.total > 0 does not hold: total is -5"</c></para>
    /// <para><c>(a &lt; b, [a: 2, b: 1]) ──▶ "PM0702 Then a &lt; b does not hold: a is 2, b is 1"</c></para>
    /// <para><c>(false, []) ──▶ "PM0702 Then false does not hold"</c></para>
    /// </summary>
    /// <param name="predicate">The <c>Then</c> step's text, after its keyword.</param>
    /// <param name="subject">Each value the predicate reads, by the name it reads it under, in house notation.</param>
    internal static string PredicateFailed(string predicate, IReadOnlyList<KeyValuePair<string, string>> subject)
    {
        var message = new StringBuilder("PM0702 Then ").Append(predicate).Append(" does not hold");
        var listed = subject.Count <= MaxListed ? subject.Count : MaxListed;
        for (var i = 0; i < listed; i++)
        {
            _ = message.Append(i == 0 ? ": " : ", ").Append(subject[i].Key).Append(" is ").Append(Quote(subject[i].Value));
        }

        if (subject.Count > listed)
        {
            _ = message.Append(", and ").Append((subject.Count - listed).ToString(CultureInfo.InvariantCulture)).Append(" more");
        }

        return message.ToString();
    }

    private static string Quote(string value) =>
        value.Length <= MaxQuoted ? value : value.Substring(0, MaxQuoted) + "…";
}
