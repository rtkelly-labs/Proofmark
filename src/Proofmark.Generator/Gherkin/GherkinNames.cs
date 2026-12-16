using System.Globalization;
using System.Text;

namespace Proofmark.Generator.Gherkin;

/// <summary>
/// Names a generated test after its Gherkin source: a C# method name from the scenario's title, and the display name
/// shown in the test explorer.
/// </summary>
internal static class GherkinNames
{
    /// <summary>The separator between the feature, rule and scenario in a display name.</summary>
    internal const string Separator = " › ";

    /// <summary>
    /// A C# method name for a scenario title: each run of letters and digits becomes a capitalised word.
    /// <para><c>"Pay with a declined card" ──▶ PayWithADeclinedCard</c></para>
    /// <para><c>"2 items, 1 coupon" ──▶ _2Items1Coupon</c></para>
    /// <para><c>"" at line 12 ──▶ ScenarioAtLine12</c></para>
    /// </summary>
    /// <param name="title">The scenario's title, possibly empty.</param>
    /// <param name="line">The scenario's line, which names a scenario with no letters or digits in its title.</param>
    internal static string MethodName(string title, int line)
    {
        var name = new StringBuilder(title.Length);
        var startOfWord = true;
        foreach (var c in title)
        {
            if (!char.IsLetterOrDigit(c))
            {
                startOfWord = true;
                continue;
            }

            _ = name.Append(startOfWord ? char.ToUpperInvariant(c) : c);
            startOfWord = false;
        }

        if (name.Length == 0)
        {
            return "ScenarioAtLine" + line.ToString(CultureInfo.InvariantCulture);
        }

        return char.IsDigit(name[0]) ? name.Insert(0, '_').ToString() : name.ToString();
    }

    /// <summary>
    /// Makes names unique in order: a repeat gets the first free suffix from <c>_2</c>, so no name is lost and the
    /// first of each keeps its own.
    /// <para><c>[Pay, Pay, Pay_2] ──▶ [Pay, Pay_3, Pay_2]</c></para>
    /// </summary>
    /// <param name="names">The names, in source order.</param>
    internal static IReadOnlyList<string> Unique(IReadOnlyList<string> names)
    {
        var taken = new HashSet<string>(names, StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>(names.Count);
        foreach (var name in names)
        {
            var unique = name;
            var n = 2;
            while (!used.Add(unique))
            {
                do
                {
                    unique = name + "_" + n++.ToString(CultureInfo.InvariantCulture);
                }
                while (taken.Contains(unique));
            }

            result.Add(unique);
        }

        return result;
    }

    /// <summary>
    /// The display name of a scenario: its feature, rule and own title, leaving out any that are blank.
    /// <para><c>("Checkout", "Declined cards", "Pay") ──▶ "Checkout › Declined cards › Pay"</c></para>
    /// <para><c>("Checkout", "", "Pay") ──▶ "Checkout › Pay"</c></para>
    /// </summary>
    /// <param name="parts">The feature, rule and scenario titles, outermost first.</param>
    internal static string DisplayName(params string[] parts)
    {
        var display = new StringBuilder();
        foreach (var part in parts)
        {
            var trimmed = part.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            _ = display.Append(display.Length == 0 ? string.Empty : Separator).Append(trimmed);
        }

        return display.ToString();
    }
}
