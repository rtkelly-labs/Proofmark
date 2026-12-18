using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.Wiring;

/// <summary>
/// Where a wiring or fake diagnostic points, as values: the file, the span of text and its lines, so the IDE underlines
/// the whole name. A scenario's place is known only by where it starts, so it is a point.
/// </summary>
/// <param name="Path">The file, as the compiler names it.</param>
/// <param name="Span">The characters it covers.</param>
/// <param name="Lines">The same characters as 0-based lines and columns.</param>
internal sealed record SourceRange(string Path, TextSpan Span, LinePositionSpan Lines)
{
    /// <summary>A scenario's spot, as a point: <c>Orders.feature(3,5)</c>; no spot, no range.</summary>
    public static SourceRange? At(SourceSpot? spot) =>
        spot is null
            ? null
            : new SourceRange(spot.Path, default, new LinePositionSpan(new(spot.Line - 1, spot.Column - 1), new(spot.Line - 1, spot.Column - 1)));

    /// <summary>The range as a compiler location: <c>Orders.cs(9,20)</c>, covering <c>Orders</c>.</summary>
    public Location ToLocation() => Location.Create(Path, Span, Lines);
}

/// <summary>Turns symbols into <see cref="SourceRange"/> values.</summary>
internal static class Spots
{
    /// <summary>Where a symbol's name is declared, or <see langword="null"/> when it has no source.</summary>
    public static SourceRange? Of(ISymbol symbol) =>
        symbol.Locations.FirstOrDefault(location => location.IsInSource) is { } location
            ? new SourceRange(location.SourceTree!.FilePath, location.SourceSpan, location.GetLineSpan().Span)
            : null;
}

/// <summary>A wiring or fake diagnostic: its code, its whole message, and where it points.</summary>
internal sealed record WiringDiagnostic(string Id, string Message, SourceRange? Spot)
{
    public Diagnostic ToDiagnostic() =>
        Diagnostic.Create(WiringDiagnostics.Descriptor(Id), Spot?.ToLocation() ?? Location.None, Message);

    /// <summary><c>PM0813 _x is not in OrdersWiring; …</c></summary>
    public override string ToString() => Id + " " + Message;
}

/// <summary>
/// The PM08xx catalogue: wiring and generated fakes. PM0801 is a runtime verdict (Proofmark.Testing); a fake member
/// that ran when the claim says it was not called fails with PM0502, as any stand-in does. PM0802, the refusal of open
/// conditions, waits on the core's condition parser. PM0803 and PM0804 are retired: a collaborator nobody names is
/// faked, and a fake's "not called" is PM0502.
/// </summary>
internal static class WiringDiagnostics
{
    public const string NotPartial = "PM0805";
    public const string CantConstruct = "PM0806";
    public const string CantWire = "PM0807";
    public const string WiredTwice = "PM0808";
    public const string BadParameter = "PM0809";
    public const string Circle = "PM0810";
    public const string NameMeansTwo = "PM0811";
    public const string GivenOnWired = "PM0812";
    public const string UnknownName = "PM0813";
    public const string CantFakeMember = "PM0814";
    public const string GivenOnNothing = "PM0815";
    public const string GivenTwice = "PM0816";
    public const string Unresolved = "PM0817";

    private static readonly Dictionary<string, (string Title, DiagnosticSeverity Severity)> Catalogue = new(StringComparer.Ordinal)
    {
        [NotPartial] = ("A wiring class must be partial", DiagnosticSeverity.Error),
        [CantConstruct] = ("A scenario can't make the wiring class", DiagnosticSeverity.Error),
        [CantWire] = ("A method returning an interface can't wire it", DiagnosticSeverity.Error),
        [WiredTwice] = ("Two wiring methods wire the same interface", DiagnosticSeverity.Error),
        [BadParameter] = ("A wiring method's parameter can't be wired or faked", DiagnosticSeverity.Error),
        [Circle] = ("Wiring methods need each other in a circle", DiagnosticSeverity.Error),
        [NameMeansTwo] = ("A scenario name means two interfaces", DiagnosticSeverity.Error),
        [GivenOnWired] = ("A Given conditions a wired collaborator", DiagnosticSeverity.Error),
        [UnknownName] = ("A scenario name is not in the wiring", DiagnosticSeverity.Error),
        [CantFakeMember] = ("A fake can't implement an interface member", DiagnosticSeverity.Error),
        [GivenOnNothing] = ("A Given gives a value to a member that returns nothing", DiagnosticSeverity.Error),
        [GivenTwice] = ("A Given covers the same call twice", DiagnosticSeverity.Error),
        [Unresolved] = ("A collaborator's interface can't be found", DiagnosticSeverity.Error),
    };

    private static readonly Dictionary<string, DiagnosticDescriptor> Descriptors = Catalogue.ToDictionary(
        entry => entry.Key,
        entry => new DiagnosticDescriptor(entry.Key, entry.Value.Title, "{0}", "Proofmark.Wiring", entry.Value.Severity, isEnabledByDefault: true),
        StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Ids => Catalogue.Keys;

    public static DiagnosticDescriptor Descriptor(string id) => Descriptors[id];
}
