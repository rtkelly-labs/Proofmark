using System.Text;

namespace Proofmark.Fuzz;

/// <summary>A fuzz target: a name, and an oracle that throws <see cref="OracleException"/> when the input breaks a law.</summary>
internal sealed record Target(string Name, Action<string> Oracle)
{
    /// <summary>Decodes the bytes as UTF-8 (invalid bytes become U+FFFD) and runs the oracle.</summary>
    public void Check(ReadOnlySpan<byte> bytes) => Oracle(Encoding.UTF8.GetString(bytes));
}

/// <summary>The targets: one per hand-written parser, and the host source maps.</summary>
internal static class Targets
{
    public static IReadOnlyList<Target> All { get; } =
    [
        new("expressions", ExpressionOracle.Check),
        new("claims", ClaimOracle.Check),
        new("gherkin", GherkinOracle.Check),
        new("sourcemaps", SourceMapOracle.Check),
        new("canary", static text => OracleException.Require(!text.Contains('(', StringComparison.Ordinal), "canary: the pipeline reports a crash", text)),
    ];

    public static Target? Find(string name) => All.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));
}

/// <summary>An input broke a law the parsers promise: a crash, as far as the fuzzer is concerned.</summary>
internal sealed class OracleException(string message) : Exception(message)
{
    public OracleException()
        : this("an oracle failed")
    {
    }

    public OracleException(string message, Exception inner)
        : this(message + ": " + inner.Message)
    {
    }

    /// <summary>Throws unless <paramref name="holds"/>, with the input quoted so the failure reads on its own.</summary>
    public static void Require(bool holds, string law, string input, string? detail = null)
    {
        if (!holds)
        {
            throw new OracleException($"{law}\ninput: {Quote(input)}" + (detail is null ? "" : "\n" + detail));
        }
    }

    public static string Quote(string text)
    {
        var shown = text.Length > 400 ? text[..400] + "…" : text;
        return "\"" + shown.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal) + "\"";
    }
}
