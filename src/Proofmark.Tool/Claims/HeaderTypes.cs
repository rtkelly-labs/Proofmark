using Proofmark.Claims.Headers;

namespace Proofmark.Tool.Claims;

/// <summary>
/// What a header's type writes, read from the text Proofmark.Claims prints it as (its kinds are its own): each dotted
/// name one atom (a hole too), its type arguments nested in square brackets, an array's rank in brackets of commas only.
/// <code>
/// IEnumerable[Func[_, int]]   atoms 4, depth 2      int?[,]   atoms 1, depth 0      _   a hole
/// </code>
/// </summary>
internal static class HeaderTypes
{
    /// <summary>Whether <paramref name="type"/> is the hole, <c>_</c>: any type.</summary>
    public static bool IsHole(ClaimTypeName type) => type.ToString() == "_";

    /// <summary>The names <paramref name="type"/> writes: one for itself and one for each type argument, holes included.</summary>
    public static int Atoms(ClaimTypeName type) => Read(type.ToString()).Atoms;

    /// <summary>How deep <paramref name="type"/>'s type arguments nest: 0 for <c>int</c>, 1 for <c>List[int]</c>.</summary>
    public static int Depth(ClaimTypeName type) => Read(type.ToString()).Depth;

    /// <summary>How specific <paramref name="type"/> is: a hole 1, a name 2. A header that writes less is read more widely.</summary>
    public static int Specificity(ClaimTypeName type)
    {
        var (atoms, holes, _) = Read(type.ToString());
        return (2 * atoms) - holes;
    }

    private static (int Atoms, int Holes, int Depth) Read(string text)
    {
        var (atoms, holes, depth, open) = (0, 0, 0, 0);
        for (var at = 0; at < text.Length; at++)
        {
            if (char.IsLetter(text[at]) || text[at] == '_')
            {
                var start = at;
                while (at + 1 < text.Length && (char.IsLetterOrDigit(text[at + 1]) || text[at + 1] is '_' or '.'))
                {
                    at++;
                }

                (atoms, holes) = (atoms + 1, holes + (at == start && text[at] == '_' ? 1 : 0));
            }
            else if (text[at] == '[' && text.IndexOfAny([']', '['], at + 1) is var close && text[(at + 1)..close].Trim(',', ' ').Length > 0)
            {
                depth = Math.Max(depth, ++open);
            }
            else if (text[at] == ']' && text.LastIndexOf('[', at) is var start && text[(start + 1)..at].Trim(',', ' ').Length > 0)
            {
                open--;
            }
        }

        return (atoms, holes, depth);
    }
}
