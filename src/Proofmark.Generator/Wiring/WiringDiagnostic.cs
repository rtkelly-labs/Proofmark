using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.Wiring;

/// <summary>Turns symbols into <see cref="SourceSpot"/> values and spots back into locations.</summary>
internal static class Spots
{
    /// <summary>Where a symbol is declared, or <see langword="null"/> when it has no source.</summary>
    public static SourceSpot? Of(ISymbol symbol) =>
        symbol.Locations.FirstOrDefault(location => location.IsInSource) is { } location
            ? new SourceSpot(location.SourceTree!.FilePath, location.GetLineSpan().StartLinePosition.Line + 1, location.GetLineSpan().StartLinePosition.Character + 1)
            : null;

    /// <summary>The spot as a compiler location: <c>Orders.cs(9,20)</c>.</summary>
    public static Location ToLocation(this SourceSpot spot)
    {
        var start = new LinePosition(spot.Line - 1, spot.Column - 1);
        return Location.Create(spot.Path, default, new LinePositionSpan(start, start));
    }
}

/// <summary>A wiring or fake diagnostic: its code, its whole message, and where it points.</summary>
internal sealed record WiringDiagnostic(string Id, string Message, SourceSpot? Spot)
{
    public Diagnostic ToDiagnostic() =>
        Diagnostic.Create(WiringDiagnostics.Descriptor(Id), Spot?.ToLocation() ?? Location.None, Message);

    /// <summary><c>PM0803 OrdersWiring.Orders needs an IClock; …</c></summary>
    public override string ToString() => Id + " " + Message;
}

/// <summary>
/// The PM08xx catalogue: wiring and generated fakes. PM0801 and PM0804 are runtime verdicts (Proofmark.Testing);
/// PM0802, the refusal of open conditions, waits on the core's condition parser.
/// </summary>
internal static class WiringDiagnostics
{
    public const string NeedsCollaborator = "PM0803";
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

    private static readonly Dictionary<string, (string Title, DiagnosticSeverity Severity)> Catalogue = new(StringComparer.Ordinal)
    {
        [NeedsCollaborator] = ("A wired collaborator is neither wired nor named in a Given", DiagnosticSeverity.Error),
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
    };

    private static readonly Dictionary<string, DiagnosticDescriptor> Descriptors = Catalogue.ToDictionary(
        entry => entry.Key,
        entry => new DiagnosticDescriptor(entry.Key, entry.Value.Title, "{0}", "Proofmark.Wiring", entry.Value.Severity, isEnabledByDefault: true),
        StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Ids => Catalogue.Keys;

    public static DiagnosticDescriptor Descriptor(string id) => Descriptors[id];
}
