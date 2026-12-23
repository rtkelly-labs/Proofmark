using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.Binding;

/// <summary>
/// A diagnostic about a doc claim, as values: its code, its whole message and the claim's spot in the doc comment.
/// A claim's parse diagnostics keep the parser's own code; binding adds the PM052x and PM053x codes below.
/// </summary>
/// <param name="Id">The code: <c>PM0520</c>.</param>
/// <param name="Message">The whole message.</param>
/// <param name="Spot">Where in the doc comment it points.</param>
internal sealed record ClaimDiagnostic(string Id, string Message, SourceSpot Spot)
{
    /// <summary>The diagnostic as the compiler reports it, at the doc line: <c>Lib/Calc.cs(12,9): error PM0520: …</c>.</summary>
    public Diagnostic ToDiagnostic()
    {
        var at = new LinePosition(Spot.Line - 1, Spot.Column - 1);
        return Diagnostic.Create(ClaimDiagnostics.Descriptor(Id), Location.Create(Spot.Path, default, new LinePositionSpan(at, at)), Message);
    }
}

/// <summary>
/// The PM052x and PM053x catalogue: why a doc claim did not become a test. Each is an error at the claim's own doc line, and the
/// claim is left out of the tests, so the compiler never reports generated code (no <c>CSxxxx</c> reaches the user).
/// </summary>
internal static class ClaimDiagnostics
{
    /// <summary>A name in the claim that nothing in scope defines.</summary>
    public const string UnknownName = "PM0520";

    /// <summary>A name two registered classes both define.</summary>
    public const string Ambiguous = "PM0521";

    /// <summary>A claim form the generator does not run yet.</summary>
    public const string NotRunYet = "PM0522";

    /// <summary>The documented member is not in the referenced assemblies.</summary>
    public const string NoMember = "PM0523";

    /// <summary>The claim's C# does not compile against the documented member.</summary>
    public const string DoesNotBind = "PM0524";

    /// <summary>A stand-in (<c>f</c>, <c>log</c>) the generator does not run yet.</summary>
    public const string StandIn = "PM0525";

    /// <summary>A <c>[ProofmarkProjection]</c> method of a shape that can't project.</summary>
    public const string BadProjection = "PM0526";

    /// <summary>A type argument of the documented member that nothing in the claim fixes.</summary>
    public const string UnfixedType = "PM0527";

    /// <summary>A claim whose C# compiles with a warning the binder maps to the claim: a member marked obsolete.</summary>
    public const string CompilesWithWarning = "PM0528";

    /// <summary>A <c>.claims</c> file line that names no member: a type, field or event header, or a claim under no header.</summary>
    public const string NoHeader = "PM0529";

    /// <summary>A <c>.claims</c> file line that is neither a claim nor a definition: a claims file has no prose.</summary>
    public const string NotAClaim = "PM0530";

    /// <summary>A claim whose call C# binds to another overload than the documented one, which no cast can pick.</summary>
    public const string Unpinned = "PM0531";

    /// <summary>Claims on a member no claim form documents: an indexer, an event, a field or enum member, a finalizer.</summary>
    public const string Unclaimed = "PM0532";

    /// <summary>A claim that uses a definition its block refuses.</summary>
    public const string RefusedDefinition = "PM0533";

    /// <summary>A doc comment's <c>&lt;code&gt;</c> block with claims that never closes.</summary>
    public const string UnclosedBlock = "PM0534";

    /// <summary>How long a claim, and a member's claims, took to bind: info, only under <c>ProofmarkTimings=true</c>.</summary>
    public const string Timing = "PM0539";

    private static readonly Dictionary<string, string> Titles = new(StringComparer.Ordinal)
    {
        [UnknownName] = "A claim names something nothing in scope defines",
        [Ambiguous] = "Two registered classes define the same name",
        [NotRunYet] = "A claim form is not run as a test yet",
        [NoMember] = "The documented member is not in the referenced assemblies",
        [DoesNotBind] = "A claim does not compile against its member",
        [StandIn] = "A claim uses a stand-in, which is not run as a test yet",
        [BadProjection] = "A projection method has a shape that can't project",
        [UnfixedType] = "A type argument nothing in the claim fixes",
        [CompilesWithWarning] = "A claim compiles with a C# warning",
        [NoHeader] = "A claims file line names no member",
        [NotAClaim] = "A claims file line is not a claim",
        [Unpinned] = "A claim's call binds another overload than its member",
        [Unclaimed] = "Claims on a member no claim documents",
        [RefusedDefinition] = "A claim uses a refused definition",
        [UnclosedBlock] = "A claim block never closes",
        [Timing] = "How long a claim took to bind",
    };

    /// <summary>The PM052x and PM053x descriptors, built once: never changed after start-up.</summary>
    private static readonly Dictionary<string, DiagnosticDescriptor> Descriptors = Titles.ToDictionary(
        entry => entry.Key,
        entry => Create(entry.Key, entry.Value),
        StringComparer.Ordinal);

    /// <summary>
    /// The descriptor for <paramref name="id"/>: one of the codes above, a wiring code, or a claim parser's own code, whose
    /// descriptor is made when asked for (descriptors compare by value).
    /// </summary>
    public static DiagnosticDescriptor Descriptor(string id) =>
        id.StartsWith("PM08", StringComparison.Ordinal) ? Wiring.WiringDiagnostics.Descriptor(id)
        : Descriptors.TryGetValue(id, out var descriptor) ? descriptor
        : Create(id, id.StartsWith("PM02", StringComparison.Ordinal) ? "A doc claim's CEL is ill-typed" : "A doc claim does not parse");

    private static DiagnosticDescriptor Create(string id, string title) => new(
        id,
        title,
        "{0}",
        "Proofmark.Claims",
        id == CompilesWithWarning ? DiagnosticSeverity.Warning : id == Timing ? DiagnosticSeverity.Info : DiagnosticSeverity.Error,
        isEnabledByDefault: true);
}
