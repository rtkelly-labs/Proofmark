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
    private readonly ClaimsHeader _header;

    /// <summary>Reads a header; PM1004 when it names no member the backend has, PM1008 when it is one only C# writes.</summary>
    public MemberNames(BackendConnection backend, IReadOnlyList<string> usings, string header)
    {
        _backend = backend;
        _usings = usings;
        if (!ClaimsHeader.Names(header) || ClaimsHeader.Parse(header, out _) is not { Operator: null } read || read.Segments.Any(static segment => segment.Arguments is not null))
        {
            throw new ClaimRefusedException("PM1008", $"'{header}' names a member as only C# does; with a backend, write its name, such as Calc.add or Calc.add(_, int)");
        }

        _header = read;
        var name = string.Join(".", read.Segments.Select(static segment => segment.Name));
        Own = read.Segments[^1].Name;
        Member = Find(name) ?? throw new ClaimRefusedException("PM1004", $"the {backend.Language} backend has no member '{name}'; write the name it is found by, as docs/18-backends.md lists for each language");
        Container = Member.Name.Length > Own.Length ? Member.Name[..(Member.Name.Length - Own.Length - 1)] : "";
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

    /// <summary>Whether the header leaves an overload in: every one for a bare name, else those of its parameter types.</summary>
    public bool Considers(HostMember member, HostSignature signature)
    {
        if (_header.Parameters is not { } parameters || member != Member)
        {
            return true;
        }

        return signature.Parameters.Count == parameters.Count
            && signature.Parameters.Zip(parameters).All(static pair => pair.Second.ToString() is var written && (written == "_" || written == pair.First.Type.ToString()));
    }

    private HostMember? Find(string name) =>
        _backend.Bind(name) ?? _usings.Select(prefix => _backend.Bind($"{prefix}.{name}")).FirstOrDefault(static found => found is not null);
}
