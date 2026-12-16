using Proofmark.Generator.Emit;

namespace Proofmark.Generator.Gherkin;

/// <summary>
/// Turns Gherkin tags into xUnit traits. A test carries the tags of every level above it: feature, rule, scenario,
/// then the Examples block its row came from.
/// </summary>
internal static class GherkinTraits
{
    /// <summary>The trait name a bare tag is filed under.</summary>
    internal const string Category = "Category";

    /// <summary>
    /// The traits for one test, from its tags outermost first. <c>@name</c> is a category; <c>@name:value</c> is a
    /// named trait. A repeated tag gives one trait, where it first appears.
    /// <para><c>[@smoke, @owner:payments] ──▶ [Category=smoke, owner=payments]</c></para>
    /// <para><c>[@smoke], [@smoke, @slow] ──▶ [Category=smoke, Category=slow]</c></para>
    /// </summary>
    /// <param name="levels">The tags of each level, outermost first, each with or without its leading <c>@</c>.</param>
    internal static IReadOnlyList<TestTrait> FromTags(params IEnumerable<string>[] levels)
    {
        var seen = new HashSet<TestTrait>();
        var traits = new List<TestTrait>();
        foreach (var level in levels)
        {
            foreach (var tag in level)
            {
                var trait = FromTag(tag);
                if (seen.Add(trait))
                {
                    traits.Add(trait);
                }
            }
        }

        return traits;
    }

    /// <summary>
    /// One tag as a trait. The name and value split at the first colon, when there is text on both sides of it.
    /// <para><c>@smoke ──▶ Category=smoke</c></para>
    /// <para><c>@owner:payments ──▶ owner=payments</c></para>
    /// <para><c>@issue:PM:12 ──▶ issue=PM:12</c></para>
    /// <para><c>@:odd ──▶ Category=:odd</c></para>
    /// </summary>
    /// <param name="tag">The tag, with or without its leading <c>@</c>.</param>
    internal static TestTrait FromTag(string tag)
    {
        var name = tag.StartsWith("@", StringComparison.Ordinal) ? tag.Substring(1) : tag;
        var colon = name.IndexOf(':');
        return colon > 0 && colon < name.Length - 1
            ? new TestTrait(name.Substring(0, colon), name.Substring(colon + 1))
            : new TestTrait(Category, name);
    }
}
