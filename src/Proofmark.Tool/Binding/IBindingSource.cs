using Proofmark.Tool.Claims;

namespace Proofmark.Tool.Binding;

/// <summary>
/// Where a project's bound claim diagnostics come from. Today that is <c>dotnet build</c>
/// (<see cref="BuildBindingSource"/>): Roslyn has no supported NativeAOT build, so the tool never compiles in-process. An
/// in-process source can replace it behind this seam if Roslyn ever publishes with no trim or AOT warning.
/// </summary>
internal interface IBindingSource
{
    /// <summary>Binds <paramref name="request"/>'s project and gives every diagnostic its build reported.</summary>
    Task<BindingResult> Bind(BindingRequest request, CancellationToken cancellationToken);
}

/// <summary>A project to bind, and the build settings to bind it with.</summary>
/// <param name="Project">The project file's full path.</param>
/// <param name="Configuration">The build configuration, or null for the project's default.</param>
/// <param name="Framework">One target framework, or null for all of them.</param>
/// <param name="Properties">MSBuild properties as <c>Name=Value</c>, passed through as <c>-p:</c>.</param>
internal sealed record BindingRequest(string Project, string? Configuration, string? Framework, IReadOnlyList<string> Properties);

/// <summary>What binding gave: whether the build succeeded, and every diagnostic it reported, once each.</summary>
/// <param name="Succeeded">Whether the build succeeded.</param>
/// <param name="Diagnostics">Each diagnostic: a project's claim codes, and every error that stopped the build.</param>
internal sealed record BindingResult(bool Succeeded, IReadOnlyList<ToolDiagnostic> Diagnostics);
