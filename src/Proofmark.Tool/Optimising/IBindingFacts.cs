using Proofmark.Tool.Claims;

namespace Proofmark.Tool.Optimising;

/// <summary>
/// What each claim line of a project binds, for a version of its <c>.claims</c> files: optimise builds the files as they
/// are and as it would rewrite them, and keeps a rewrite only where the line binds the same. One seam, so the source of
/// these facts (the compiled tests today) can change without optimise changing.
/// </summary>
internal interface IBindingFacts
{
    /// <summary>Builds <paramref name="request"/>'s project with its texts in place of its files', and gives what each
    /// claim line binds.</summary>
    Task<FactsResult> Bind(FactsRequest request, CancellationToken cancellationToken);
}

/// <summary>A project to build, and the texts to build in place of some of its <c>.claims</c> files.</summary>
/// <param name="Project">The project file's full path.</param>
/// <param name="Configuration">The build configuration, or null for the project's default.</param>
/// <param name="Framework">One target framework, or null for the project's (its first, when it has several).</param>
/// <param name="Properties">MSBuild properties as <c>Name=Value</c>.</param>
/// <param name="Texts">By a <c>.claims</c> file's full path, the text to build in its place; every other file is built
/// as it is. The files themselves are never written.</param>
internal sealed record FactsRequest(
    string Project, string? Configuration, string? Framework, IReadOnlyList<string> Properties, IReadOnlyDictionary<string, string> Texts);

/// <summary>What a build gave: whether it succeeded, its diagnostics, and what each claim line binds.</summary>
/// <param name="Succeeded">Whether the build succeeded.</param>
/// <param name="Diagnostics">Its errors and claim codes, at the real files' lines.</param>
/// <param name="Facts">By a <c>.claims</c> file's full path and a line, what its test binds; a line that became no test
/// has none.</param>
internal sealed record FactsResult(
    bool Succeeded, IReadOnlyList<ToolDiagnostic> Diagnostics, IReadOnlyDictionary<(string File, int Line), IReadOnlyList<string>> Facts);
