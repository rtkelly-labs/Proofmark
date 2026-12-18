using Proofmark.Tool.Claims;

namespace Proofmark.Tool.Optimising;

/// <summary>
/// R3's spellings of a header that names its member: each writes less than the header does, by leaving out its
/// parameter list or its member's type arguments, or by writing holes for some of the types in them; least specific
/// first. A build tries them in turn, and keeps the first under which every claim of the block binds the same.
/// <code>
/// NodaTime.Instant.Subtract(Instant, Duration)   NodaTime.Instant.Subtract, then .Subtract(_, _), then .Subtract(_, Duration), …
/// </code>
/// </summary>
internal static class HeaderLadder
{
    /// <summary>The most typed positions a list is tried with every mix of holes; beyond it, all holes or none.</summary>
    private const int Mixed = 4;

    /// <summary>The most spellings a header is tried with, so a long list costs a bounded number of builds.</summary>
    internal const int Rungs = 12;

    private static readonly HeaderType Hole = new(["_"], [], "");

    /// <summary>The spellings of <paramref name="header"/> that write less, least specific first. A conversion keeps its
    /// result type, which names it.</summary>
    public static IReadOnlyList<string> Of(MemberHeader header)
    {
        var member = header.Segments[^1];
        var written = Specificity(member.Arguments) + Specificity(header.Parameters);
        return
        [
            .. Options(member.Arguments)
                .SelectMany(arguments => Options(header.Parameters).Select(parameters => (arguments, parameters)))
                .Select(found => (Specific: Specificity(found.arguments) + Specificity(found.parameters), Text: (header with
                {
                    Segments = [.. header.Segments.Take(header.Segments.Count - 1), member with { Arguments = found.arguments }],
                    Parameters = found.parameters,
                }).ToString()))
                .Where(found => found.Specific < written)
                .OrderBy(static found => found.Specific)
                .Select(static found => found.Text)
                .Distinct(StringComparer.Ordinal)
                .Take(Rungs),
        ];
    }

    private static int Specificity(IReadOnlyList<HeaderType>? types) => types?.Sum(static type => type.Specificity) ?? 0;

    /// <summary>A list's spellings: none written, then holes for each mix of its typed positions.</summary>
    private static IEnumerable<IReadOnlyList<HeaderType>?> Options(IReadOnlyList<HeaderType>? types)
    {
        yield return null;
        if (types is null)
        {
            yield break;
        }

        var typed = Enumerable.Range(0, types.Count).Where(at => !types[at].IsHole).ToList();
        IEnumerable<int> masks = typed.Count <= Mixed ? Enumerable.Range(0, 1 << typed.Count) : [0, (1 << Mixed) - 1];
        foreach (var mask in masks)
        {
            yield return [.. types.Select((type, at) => typed.IndexOf(at) is var bit && bit >= 0 && (bit >= Mixed ? mask != 0 : (mask >> bit & 1) == 1) ? Hole : type)];
        }
    }
}
