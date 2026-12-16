namespace Proofmark.Hosting;

/// <summary>
/// The hosting catalogue's messages (PM09xx). Each echoes at most 60 characters of a path and lists at most 10
/// names, so a document can't flood a log or a PR comment.
/// </summary>
internal static class Diagnostics
{
    internal const int MaxQuoted = 60;
    internal const int MaxNames = 10;

    internal static (string Code, string Message) NoHost(string path, IEnumerable<string> hosts)
    {
        var names = hosts.ToList();
        return ("PM0901", names.Count == 0
            ? $"no host reads {Quote(path)}; the catalogue has no hosts"
            : $"no host reads {Quote(path)}; the hosts are {List(names)}");
    }

    internal static (string Code, string Message) TwoHosts(IEnumerable<string> hosts, string path) =>
        ("PM0902", $"{List([.. hosts])} each read {Quote(path)}; a document has one host, so narrow what all but one of them read");

    internal static (string Code, string Message) HostFailed(string host, string path) =>
        ("PM0903", $"the {host} host failed on {Quote(path)}; the fault is in the host, not in the document");

    internal static (string Code, string Message) StrayFragment(string host, string elsewhere, string path) =>
        ("PM0904", $"the {host} host mapped text to {Quote(elsewhere)} while reading {Quote(path)}; a host maps text into the document it read");

    /// <summary>Quotes text, cut to <see cref="MaxQuoted"/> characters: <c>"a.yaml" ──▶ "'a.yaml'"</c>.</summary>
    internal static string Quote(string text) =>
        text.Length <= MaxQuoted ? $"'{text}'" : $"'{text.Substring(0, MaxQuoted)}…'";

    /// <summary>
    /// Lists names as prose, at most <see cref="MaxNames"/>: <c>[a] ──▶ "a"</c>, <c>[a, b, c] ──▶ "a, b and c"</c>,
    /// and twelve names ──▶ ten of them, <c>"and 2 more"</c>.
    /// </summary>
    internal static string List(IReadOnlyList<string> names)
    {
        if (names.Count > MaxNames)
        {
            return $"{string.Join(", ", names.Take(MaxNames))} and {names.Count - MaxNames} more";
        }

        return names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[names.Count - 1]}";
    }
}
