using Proofmark.Tool.Claims;
using Proofmark.Tool.Processes;

namespace Proofmark.Tool.Binding;

/// <summary>
/// Binds a project by building it: the generator inside the build binds its doc comments and <c>.claims</c> files, and
/// its PMxxxx are read from the build's output (<see cref="MsBuildOutput"/>). The build is incremental, and the MSBuild
/// server stays warm between runs. A build that compiles nothing prints nothing, so when the first build reports nothing
/// for the project, the project alone is rebuilt (its references stay as they are) to have its diagnostics again.
/// </summary>
internal sealed class BuildBindingSource(IProcessRunner runner, string dotnet) : IBindingSource
{
    public async Task<BindingResult> Bind(BindingRequest request, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(request.Project)!;
        var first = await runner.Run(dotnet, Arguments(request, []), directory, cancellationToken).ConfigureAwait(false);
        var read = MsBuildOutput.Read(first.Output).ToList();
        var result = first;
        if (first.ExitCode == 0 && !read.Any(found => Same(found.Project, request.Project)))
        {
            result = await runner.Run(dotnet, Arguments(request, ["--no-restore", "--no-dependencies", "-t:Rebuild"]), directory, cancellationToken).ConfigureAwait(false);
            read = [.. read, .. MsBuildOutput.Read(result.Output)];
        }

        var diagnostics = read
            .Select(static found => found.Diagnostic)
            .Where(static diagnostic => diagnostic.IsError || diagnostic.Code.StartsWith("PM", StringComparison.Ordinal))
            .DistinctBy(static diagnostic => diagnostic.Key)
            .ToList();
        if (result.ExitCode != 0 && !diagnostics.Any(static diagnostic => diagnostic.IsError))
        {
            var tail = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(5);
            diagnostics.Add(new ToolDiagnostic(request.Project, 0, 0, ToolDiagnostic.Error, "BUILD", $"the build failed (exit code {result.ExitCode}): {string.Join(" / ", tail)}", Bound: true));
        }

        return new BindingResult(result.ExitCode == 0, diagnostics);
    }

    private static List<string> Arguments(BindingRequest request, IEnumerable<string> extra)
    {
        List<string> arguments = ["build", request.Project, "-nologo", "-v:q", "-clp:NoSummary", "-m:2", .. extra];
        if (request.Configuration is { } configuration)
        {
            arguments = [.. arguments, "-c", configuration];
        }

        if (request.Framework is { } framework)
        {
            arguments = [.. arguments, "-f", framework];
        }

        return [.. arguments, .. request.Properties.Select(static property => $"-p:{property}")];
    }

    private static bool Same(string? project, string expected) =>
        project is not null && string.Equals(Path.GetFullPath(project), expected, StringComparison.OrdinalIgnoreCase);
}
