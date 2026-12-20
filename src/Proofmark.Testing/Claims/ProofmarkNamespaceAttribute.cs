namespace Proofmark.Testing;

/// <summary>
/// Imports namespaces whose public types every claim of the project may name bare, as a C# <c>using</c> does: the
/// namespace itself, never its parents. A name two imports both hold is a build error naming each qualified form,
/// never a silent pick; a <c>.claims</c> file imports for itself with a <c>using</c> line above its first member.
/// <code>
/// [assembly: ProofmarkNamespace("NodaTime")]    ──▶ LocalDate(2010, 6, 19) constructs global::NodaTime.LocalDate
/// </code>
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ProofmarkNamespaceAttribute : Attribute
{
    /// <summary>Imports <paramref name="namespaces"/>.</summary>
    /// <param name="namespaces">The namespaces, each fully qualified, such as <c>NodaTime.Text</c>.</param>
    public ProofmarkNamespaceAttribute(params string[] namespaces) => Namespaces = [.. namespaces];

    /// <summary>The imported namespaces.</summary>
    public IReadOnlyList<string> Namespaces { get; }
}
