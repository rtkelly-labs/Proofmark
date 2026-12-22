using Proofmark.Expressions;

namespace Proofmark.Hosting;

/// <summary>
/// The hosts a build knows, and the one rule for choosing among them: each document has exactly one host, never a
/// hidden pick.
/// <code>
/// hosts: yaml-claims (*.claims.yaml)
/// Read(add.claims.yaml) ──▶ yaml-claims' reading
/// Read(notes.txt)       ──▶ PM0901 no host reads 'notes.txt'; the hosts are yaml-claims
/// </code>
/// </summary>
/// <remarks>
/// The catalogue checks the host contract: a host that throws (PM0903) or maps a fragment into another document
/// (PM0904) is reported as the host's fault, at the document's first line, and its reading is dropped.
/// </remarks>
/// <param name="hosts">The hosts, in the order messages list them.</param>
public sealed class HostCatalog(IEnumerable<IHost> hosts)
{
    private static readonly Position Start = new(1, 1);

    /// <summary>The hosts, in the order messages list them.</summary>
    public IReadOnlyList<IHost> Hosts { get; } = [.. hosts];

    /// <summary>
    /// Finds the document's host and reads the document with it. Errors are values: every problem, including a
    /// host's fault, comes back as a diagnostic.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>The host's reading, or the diagnostics saying why there is none.</returns>
    /// <exception cref="OperationCanceledException">Reading was cancelled.</exception>
    public HostReading Read(HostDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();

        var readers = new List<IHost>();
        foreach (var host in Hosts)
        {
            bool reads;
            try
            {
                reads = host.Reads(document.Path);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Fault(document, Diagnostics.HostFailed(host.Name, document.Path));
            }

            if (reads)
            {
                readers.Add(host);
            }
        }

        if (readers.Count == 0)
        {
            return Fault(document, Diagnostics.NoHost(document.Path, Hosts.Select(static h => h.Name)));
        }

        if (readers.Count > 1)
        {
            return Fault(document, Diagnostics.TwoHosts(readers.Select(static h => h.Name), document.Path));
        }

        var reader = readers[0];
        try
        {
            var reading = reader.Read(document, cancellationToken);
            if (reading is null)
            {
                return Fault(document, Diagnostics.HostFailed(reader.Name, document.Path));
            }

            foreach (var fragment in reading.Fragments)
            {
                if (fragment?.Map is null)
                {
                    return Fault(document, Diagnostics.HostFailed(reader.Name, document.Path));
                }

                if (!string.Equals(fragment.Map.Path, document.Path, StringComparison.Ordinal))
                {
                    return Fault(document, Diagnostics.StrayFragment(reader.Name, fragment.Map.Path, document.Path));
                }
            }

            return reading;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Fault(document, Diagnostics.HostFailed(reader.Name, document.Path));
        }

        static HostReading Fault(HostDocument document, (string Code, string Message) diagnostic) =>
            new([], [new HostDiagnostic(diagnostic.Code, diagnostic.Message, new SourceLocation(document.Path, Start.Line, Start.Column))]);
    }
}
