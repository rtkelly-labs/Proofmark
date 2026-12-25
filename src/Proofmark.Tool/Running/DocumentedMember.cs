using System.Text.RegularExpressions;
using Proofmark.Backends.Protocol;
using Proofmark.Tool.Claims;

namespace Proofmark.Tool.Running;

/// <summary>
/// The member a comment's claims are about, when they don't name it: the one its declaration declares and they call.
/// <code>
/// "tea" -- price() --> 250      calls price
/// static price(name) {          declares price, in class Shop   ──▶ Shop.price
/// func Price(name string)       declares Price, and Go registers "Shop.price"   ──▶ Shop.price
/// </code>
/// </summary>
/// <param name="Members">The member's name as the backend has it; none when the declaration and the claims share none, so
/// they are under no member (PM0529); or each registered member it may be, when that is not one.</param>
/// <param name="Parameters">The types its declaration takes, which pick one of its overloads; null when it lists none.</param>
internal sealed partial record DocumentedMember(IReadOnlyList<string> Members, IReadOnlyList<IReadOnlyList<string>>? Parameters)
{
    private static readonly DocumentedMember None = new([], null);

    /// <summary>The member a block's claims are about.</summary>
    public static DocumentedMember Of(ClaimsBlockText block, CommentStyle style, Func<string, bool> has)
    {
        if (!block.Bare || block.Declaration is not { } declaration)
        {
            return None;
        }

        var words = block.Lines.SelectMany(static line => Word().Matches(line.Text)).Select(static match => match.Value).ToList();
        var called = words.Select(Plain).ToHashSet(StringComparer.Ordinal);

        // A name before a bracket is what is declared; any other is a type or a variable, or a constant's own name.
        var declared = Name().Matches(declaration.Text)
            .OrderBy(match => match.Index + match.Length < declaration.Text.Length && declaration.Text[match.Index + match.Length] is '(' or '<' or '[' ? 0 : 1)
            .Select(static match => (Name: match.Value.Replace("::", ".", StringComparison.Ordinal), End: match.Index + match.Length))
            .Where(name => called.Contains(Plain(Last(name.Name))))
            .DistinctBy(static name => name.Name, StringComparer.Ordinal);
        return declared.Select(name => new DocumentedMember(
                style.Members is { } members ? Registered(name.Name, declaration, members) : [.. Found(name.Name, declaration, has).Take(1)],
                DeclaredTypes.After(declaration.Whole, name.End)))
            .Where(static found => found.Members.Count > 0)
            .Select(found => found with { Members = [.. found.Members.Select(Spelled)] })
            .FirstOrDefault(None);

        // As the claims write it: they may call withdraw where Go has Withdraw.
        string Spelled(string member) => words.Contains(Last(member), StringComparer.Ordinal) ? member
            : member[..^Last(member).Length] + words.First(word => Plain(word) == Plain(Last(member)));
    }

    /// <summary>The one registered member of this name; of several, the one of a type the declaration is on or in.</summary>
    private static List<string> Registered(string name, Declaration declaration, IReadOnlyList<string> members)
    {
        var same = members.Where(member => Plain(Last(member)) == Plain(Last(name))).Distinct(StringComparer.Ordinal).ToList();
        if (same.Count > 1)
        {
            var near = declaration.Around.Prepend(declaration.Text).SelectMany(static text => Word().Matches(text)).Select(static match => match.Value).ToHashSet(StringComparer.Ordinal);
            var nearest = same.Where(member => member.Split('.') is [.., var owner, _] && near.Contains(owner)).ToList();
            return nearest.Count == 0 ? same : nearest;
        }

        return same;
    }

    /// <summary>The names the backend has, from the most qualified: the package and each type it is in, then fewer. The
    /// declaration's own qualifier may be no name, as in Ruby's <c>self.price</c>.</summary>
    private static IEnumerable<string> Found(string name, Declaration declaration, Func<string, bool> has)
    {
        var owners = declaration.Around.Select(static text => Owner().Match(text)).Where(static match => match.Success).Select(static match => match.Groups["name"].Value).Reverse();
        string[] path = [.. declaration.Package.Split('.', StringSplitOptions.RemoveEmptyEntries), .. owners];
        string[] spelled = [name, Last(name)];
        return spelled.Distinct(StringComparer.Ordinal)
            .SelectMany(own => Enumerable.Range(0, path.Length + 1).Select(skip => string.Join('.', path.Skip(skip).Append(own))))
            .Where(has);
    }

    /// <summary>A name as its declaration and its claims may both spell it: Go exports <c>Price</c>, and a claim calls
    /// <c>price</c>.</summary>
    private static string Plain(string name) => name.Replace("_", "", StringComparison.Ordinal).ToUpperInvariant();

    private static string Last(string name) => name[(name.LastIndexOf('.') + 1)..];

    [GeneratedRegex(@"[\p{L}_][\w]*")]
    private static partial Regex Word();

    [GeneratedRegex(@"[\p{L}_]\w*(?:(?:\.|::)\w+)*")]
    private static partial Regex Name();

    [GeneratedRegex(@"\b(?:class|interface|trait|struct|enum|record|module|namespace|object)\s+(?<name>\w+)|^(?<name>\w+)\s*=")]
    private static partial Regex Owner();
}
