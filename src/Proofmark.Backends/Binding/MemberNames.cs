using Proofmark.Backends.Protocol;
using Proofmark.Claims.Headers;

namespace Proofmark.Backends.Binding;

/// <summary>
/// Finds the member a name means in a block: the header's own member, one beside it or around that, one a <c>using</c> line brings in,
/// or the name as written.
/// <code>
/// using shop
/// Cart.total                        under this header, total ──▶ Cart.total or shop.Cart.total
///     Cart(3) -- total() --> 3      Cart ──▶ Cart.Cart, shop.Cart.Cart, shop.Cart: the first the backend has
/// </code>
/// </summary>
internal sealed class MemberNames
{
    private readonly BackendConnection _backend;
    private readonly IReadOnlyList<string> _usings;
    private readonly IReadOnlyList<HostSignature> _overloads;

    /// <summary>Reads a header; PM1004 when it names no member the backend has, PM1008 when it is one only C# writes.
    /// <paramref name="declared"/> is what a comment's declaration takes, when the header is only its name.</summary>
    public MemberNames(BackendConnection backend, IReadOnlyList<string> usings, string header, IReadOnlyList<IReadOnlyList<string>>? declared = null)
    {
        _backend = backend;
        _usings = usings;
        if (!ClaimsHeader.Names(header) || ClaimsHeader.Parse(header, out _) is not { Operator: null } read || read.Segments.Any(static segment => segment.Arguments is not null))
        {
            throw new ClaimRefusedException("PM1008", $"'{header}' names a member as only C# does; with a backend, write its name, such as Calc.add or Calc.add(_, int)");
        }

        var name = string.Join(".", read.Segments.Select(static segment => segment.Name));
        Own = read.Segments[^1].Name;
        Member = Find(name) ?? throw new ClaimRefusedException("PM1004", $"the {backend.Language} backend has no member '{name}'; write the name it is found by, as docs/18-backends.md lists for each language");
        Container = Member.Name.Length > Own.Length ? Member.Name[..(Member.Name.Length - Own.Length - 1)] : "";
        var callable = Callable(Member);
        _overloads = read.Parameters is { } types ? Of(callable, [.. types.Select(static type => type.ToString())])
            : declared is not null ? On(callable, declared)
            : callable;
    }

    /// <summary>The member the header names.</summary>
    public HostMember Member { get; }

    /// <summary>The header's member's own name: <c>add</c> for <c>Kit.add</c>.</summary>
    public string Own { get; }

    /// <summary>What declares the header's member: <c>Kit</c> for <c>Kit.add</c>.</summary>
    public string Container { get; }

    /// <summary>The container and each thing it is in, from the nearest: <c>Tour.Account</c>, <c>Tour</c>.</summary>
    private IEnumerable<string> Around
    {
        get
        {
            var parts = Container.Split('.', StringSplitOptions.RemoveEmptyEntries);
            return Enumerable.Range(0, parts.Length).Select(outer => string.Join('.', parts.SkipLast(outer)));
        }
    }

    /// <summary>The member <paramref name="name"/> means in this block, or null.</summary>
    public HostMember? Resolve(string name) =>
        name == Own ? Member
        : Around.Select(scope => _backend.Bind($"{scope}.{name}")).FirstOrDefault(static found => found is not null) ?? Find(name);

    /// <summary>A member of an object's type, or null.</summary>
    public HostMember? On(ObjectValue target, string name) => _backend.Bind($"{target.Type}.{name}");

    /// <summary>The overloads a call of a member may run: for the header's own, those its types or its comment's declaration
    /// leave.</summary>
    public IReadOnlyList<HostSignature> Overloads(HostMember member) => member == Member ? _overloads : Callable(member);

    private static IReadOnlyList<HostSignature> Callable(HostMember member) => [.. member.Overloads.Where(static signature => !signature.Implementation)];

    /// <summary>The overloads whose parameters are of the header's types, those with the most as their language writes them:
    /// <c>of(int)</c> is Java's <c>of(int)</c>, and never its <c>of(long)</c>, though both take an <c>int</c> here.</summary>
    private static IReadOnlyList<HostSignature> Of(IReadOnlyList<HostSignature> overloads, IReadOnlyList<string> types)
    {
        var ranked = overloads.Select(signature => (Signature: signature, Rank: Math.Max(Rank(signature.Parameters, types), Rank(signature.Declared, types)))).ToList();
        var most = ranked.Select(static each => each.Rank).DefaultIfEmpty(-1).Max();
        return most < 0 ? [] : [.. ranked.Where(each => each.Rank == most).Select(static each => each.Signature)];
    }

    /// <summary>How many of the types are written as their language does; -1 when the parameters are not of them.</summary>
    private static int Rank(IReadOnlyList<HostParameter> parameters, IReadOnlyList<string> types)
    {
        if (parameters.Count != types.Count)
        {
            return -1;
        }

        var own = 0;
        foreach (var (parameter, type) in parameters.Zip(types))
        {
            if (type != "_" && Enumerable.Range(0, TypeSpelling.Levels).Any(level => parameter.Spelled.Any(spelled => TypeSpelling.Same(spelled, type, level))))
            {
                own++;
            }
            else if (type != "_" && type != parameter.Type.ToString() && type != parameter.Type.ToString().TrimEnd('?'))
            {
                return -1;
            }
        }

        return own;
    }

    /// <summary>
    /// The overload a comment's claims are about: the one it stands on, and never another that would also take their
    /// arguments; PM1012 when the declaration is not one of them. A comment on the implementation is about every one.
    /// </summary>
    private IReadOnlyList<HostSignature> On(IReadOnlyList<HostSignature> overloads, IReadOnlyList<IReadOnlyList<string>> declared)
    {
        if (overloads.Count < 2 || overloads.Any(static signature => signature.Declared.Any(static parameter => parameter.Spelled.Count == 0)))
        {
            return overloads;
        }

        var found = Enumerable.Range(0, TypeSpelling.Levels)
            .Select(level => Member.Overloads.Where(signature => Matches(signature, level)).ToList())
            .FirstOrDefault(static matched => matched.Count > 0) ?? [];
        var called = found.Where(static signature => !signature.Implementation).ToList();
        return called.Count == 1 ? called
            : found.Count > 0 && called.Count == 0 ? overloads
            : throw new ClaimRefusedException("PM1012", $"these claims are on {Own}({string.Join(", ", declared.Select(static types => types[^1]))}), which is {(called.Count == 0 ? "none" : "more than one")} of {ArgumentFit.Shown(Member, overloads)}; write the one they call above them, such as {ArgumentFit.Header(Member, overloads[0])}");

        bool Matches(HostSignature signature, int level) => signature.Declared.Count == declared.Count
            && signature.Declared.Zip(declared).All(pair => pair.Second.Any(type => pair.First.Spelled.Any(spelled => TypeSpelling.Same(spelled, type, level))));
    }

    private HostMember? Find(string name) =>
        _backend.Bind(name) ?? _usings.Select(prefix => _backend.Bind($"{prefix}.{name}")).FirstOrDefault(static found => found is not null);
}
