namespace Proofmark.Hosting;

/// <summary>
/// A kind of document Proofmark text lives in, such as YAML claims, an OpenAPI spec's <c>x-proofmark</c>, or a
/// <c>.feature</c> file. A host finds Proofmark text and says where it is; it adds no grammar and gives no meaning.
/// <code>
/// add.yaml:  add:
///              - 1, 2 ── add(a, b) ──▶ 3
/// Read(add.yaml) ──▶ one Claims fragment, subject "add", mapped to add.yaml:2:5
/// </code>
/// </summary>
/// <remarks>
/// A host must not throw for a bad document: it reports a <see cref="HostDiagnostic"/> at the document's own line
/// and column, and returns what it could read. A host that throws anyway is caught by <see cref="HostCatalog"/>,
/// which reports the fault as the host's, so the build that runs it never crashes.
/// </remarks>
public interface IHost
{
    /// <summary>The host's name in messages, such as <c>yaml-claims</c> or <c>openapi</c>.</summary>
    string Name { get; }

    /// <summary>
    /// Says whether this host reads a document, from its path alone: <c>"add.claims.yaml" ──▶ true</c>.
    /// </summary>
    /// <param name="path">The document's path.</param>
    /// <returns>Whether the host reads it.</returns>
    bool Reads(string path);

    /// <summary>Finds the Proofmark text in a document.</summary>
    /// <param name="document">The document.</param>
    /// <param name="cancellationToken">Stops reading; a host may throw <see cref="OperationCanceledException"/>.</param>
    /// <returns>The fragments found, in document order, and the diagnostics for what couldn't be read.</returns>
    HostReading Read(HostDocument document, CancellationToken cancellationToken);
}

/// <summary>What a host found in one document: its fragments, and diagnostics for what it couldn't read.</summary>
/// <param name="fragments">The fragments, in document order.</param>
/// <param name="diagnostics">The diagnostics, in document order.</param>
public sealed class HostReading(IReadOnlyList<HostedFragment> fragments, IReadOnlyList<HostDiagnostic> diagnostics)
{
    /// <summary>A reading that found nothing and reported nothing.</summary>
    public static HostReading Empty { get; } = new([], []);

    /// <summary>The fragments, in document order.</summary>
    public IReadOnlyList<HostedFragment> Fragments { get; } = fragments;

    /// <summary>The diagnostics, in document order.</summary>
    public IReadOnlyList<HostDiagnostic> Diagnostics { get; } = diagnostics;
}
