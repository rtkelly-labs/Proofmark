using System.Text.Json;
using Proofmark.Tool.Binding;
using Proofmark.Hosting;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Commands;

/// <summary>
/// <c>proofmark check &lt;paths&gt;</c>: each project's claims bound by its build, and each claims file or docs fence
/// that no build binds, parsed; every diagnostic printed as the IDE shows it. Exit code 1 when any is an error.
/// </summary>
internal static class CheckCommand
{
    public const string Help = """
        proofmark check <paths> [options]

        Binds the claims of each project (its doc comments and .claims files) and prints every PMxxxx as the IDE shows it:
        file:line:col: severity PMxxxx: message. Needs a build: it runs `dotnet build` on each project (incremental, the
        MSBuild server kept warm). A .claims or .cs file is checked through the project above it; a Markdown page's
        ```claims fences are parsed only, and say so ("parsed, not bound"): the docs suite binds them.

        Paths: project files, .claims files, .cs files, Markdown pages, or directories (every project, .claims file and
        page under them).

        Options:
          --no-build                 Parse only: no build, so every result is "parsed, not bound".
          --format text|json         Output format (default text).
          -c, --configuration <c>    The build configuration.
          -f, --framework <tfm>      Build one target framework.
          -p:Name=Value              An MSBuild property for the build, such as -p:ProofmarkPackageVersion=1.2.3.

        Exit code: 0 when no diagnostic is an error, 1 when one is, 2 for a usage error.
        """;

    private static readonly OptionSpec Options = new(
        ["--no-build"],
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["--format"] = "--format",
            ["-c"] = "--configuration",
            ["--configuration"] = "--configuration",
            ["-f"] = "--framework",
            ["--framework"] = "--framework",
        },
        Properties: true);

    private static readonly string[] Named = [".csproj", ".claims", ".md", ".cs"];
    private static readonly string[] Walked = [".csproj", ".claims", ".md"];

    public static async Task<int> Run(IReadOnlyList<string> args, ToolContext context, CancellationToken cancellationToken)
    {
        var arguments = Arguments.Parse(args, Options, out var error);
        var format = arguments.Value("--format") ?? "text";
        error ??= format is "text" or "json" ? null : $"--format is text or json, not '{format}'";
        error ??= arguments.Paths.Count == 0 ? "name at least one path" : null;
        var inputs = error is null ? Inputs.Resolve(context, arguments.Paths, Named, Walked, out error) : [];
        if (error is not null)
        {
            return Output.Usage(context, error, Help);
        }

        var noBuild = arguments.Has("--no-build");
        var diagnostics = new List<ToolDiagnostic>();
        var parsed = new SortedSet<string>(StringComparer.Ordinal);
        var built = new List<string>();

        // A page is parsed whatever the build: no project's build holds its fences.
        foreach (var page in inputs.Where(static input => input.Extension == ".md"))
        {
            diagnostics = [.. diagnostics, .. Fences(page.Path, await File.ReadAllTextAsync(page.Path, cancellationToken).ConfigureAwait(false))];
            _ = parsed.Add(page.Path);
        }

        var claims = inputs.Where(static input => input.Extension is ".claims" or ".csproj" or ".cs").ToList();
        if (noBuild || claims.Count == 0)
        {
            foreach (var file in claims.SelectMany(ClaimsFilesOf).Distinct(StringComparer.Ordinal))
            {
                diagnostics = [.. diagnostics, .. SyntaxCheck.Check(file, await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false), bound: false)];
                _ = parsed.Add(file);
            }
        }
        else
        {
            // A file under no project can't be built: it is parsed. Each project is built once, for all its inputs.
            foreach (var loose in claims.Where(static input => input.Project is null))
            {
                diagnostics = [.. diagnostics, .. SyntaxCheck.Check(loose.Path, await File.ReadAllTextAsync(loose.Path, cancellationToken).ConfigureAwait(false), bound: false)];
                _ = parsed.Add(loose.Path);
            }

            // Each input is checked by the projects that bind it: a library's doc claims by the test projects that name it
            // in <ProofmarkDocProject>, anything else by its own project. Each project is built once, for all its inputs.
            var targets = claims.Where(static input => input.Project is not null)
                .SelectMany(static input => Targets(input))
                .GroupBy(static target => target.Project, StringComparer.Ordinal);
            foreach (var target in targets)
            {
                var request = new BindingRequest(target.Key, arguments.Value("--configuration"), arguments.Value("--framework"), arguments.Properties);
                var result = await context.Binding.Bind(request, cancellationToken).ConfigureAwait(false);
                diagnostics = [.. diagnostics, .. result.Diagnostics.Where(diagnostic => diagnostic.Code == "BUILD" || target.Any(found => found.Scope.Holds(diagnostic.File)))];
                built.Add(target.Key);
            }
        }

        var all = diagnostics.DistinctBy(static diagnostic => diagnostic.Key).Order(ToolDiagnostic.Order).ToList();
        var errors = all.Count(static diagnostic => diagnostic.IsError);
        var warnings = all.Count(static diagnostic => diagnostic.Severity == ToolDiagnostic.Warning);
        var output = format == "json"
            ? JsonSerializer.Serialize(
                new CheckReport([.. all.Select(diagnostic => CheckDiagnostic.Of(diagnostic, context))], errors, warnings, [.. built.Select(context.Show)], [.. parsed.Select(context.Show)]),
                ToolJson.Readable.CheckReport)
            : string.Join("\n", [.. all.Select(diagnostic => Line(diagnostic, context)), Summary(errors, warnings, built.Count, parsed.Count)]);
        await Output.Write(context, output, cancellationToken).ConfigureAwait(false);
        return errors > 0 ? 1 : 0;
    }

    /// <summary>A diagnostic as the IDE shows it, with "(parsed, not bound)" when nothing bound it.</summary>
    public static string Line(ToolDiagnostic diagnostic, ToolContext context)
    {
        var at = diagnostic.Line == 0 ? context.Show(diagnostic.File) : $"{context.Show(diagnostic.File)}:{diagnostic.Line}:{diagnostic.Column}";
        return $"{at}: {diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}{(diagnostic.Bound ? "" : " (parsed, not bound)")}";
    }

    private static string Summary(int errors, int warnings, int built, int parsed) =>
        $"{Output.Count(errors, "error")}, {Output.Count(warnings, "warning")}; {Output.Count(built, "project")} built, {Output.Count(parsed, "file")} parsed, not bound";

    /// <summary>The diagnostics of a page's claims fences, parsed; a <c>claims refuses PMxxxx</c> fence's own code is what
    /// the page expects, so it is not reported.</summary>
    private static IEnumerable<ToolDiagnostic> Fences(string path, string page) =>
        ClaimsBlocks.Page(path, page).SelectMany(fence => fence.Unclosed is { } unclosed
            ? [unclosed]
            : Checked(path, fence.Read(null))
                .Where(diagnostic => !fence.Refuses.Contains(diagnostic.Code, StringComparer.Ordinal)));

    private static IReadOnlyList<ToolDiagnostic> Checked(string path, HostedFragment fence) => SyntaxCheck.Check(path, fence.Text, bound: false, fence.Map);

    /// <summary>The projects whose builds bind <paramref name="input"/>, each with the files of its diagnostics that concern
    /// the input: a project's own build concerns all of them.</summary>
    private static IEnumerable<(string Project, Scope Scope)> Targets(Input input)
    {
        var project = input.Project!;
        var consumers = Consumers.Of(project);
        if (consumers.Count == 0)
        {
            return [(project, input.IsProject ? Scope.All : Scope.File(input.Path))];
        }

        var scope = input.IsProject ? Scope.Under(Path.GetDirectoryName(project)!) : Scope.File(input.Path);
        return consumers.Select(consumer => (consumer, scope));
    }

    /// <summary>The .claims files an input stands for without a build: itself, or every one under a project's folder.</summary>
    private static IEnumerable<string> ClaimsFilesOf(Input input) => input.Extension switch
    {
        ".claims" => [input.Path],
        ".csproj" => Inputs.Walk(Path.GetDirectoryName(input.Path)!).Where(static file => file.EndsWith(".claims", StringComparison.OrdinalIgnoreCase)),
        _ => [],
    };
}

/// <summary>Which of a build's diagnostics concern an input: all of them, one file's, or those of the files under a folder.</summary>
internal sealed record Scope(string? Path, bool Folder)
{
    /// <summary>Every diagnostic.</summary>
    public static Scope All { get; } = new(null, false);

    /// <summary>The diagnostics of one file.</summary>
    public static Scope File(string path) => new(path, false);

    /// <summary>The diagnostics of the files under <paramref name="folder"/>.</summary>
    public static Scope Under(string folder) => new(folder.TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar, true);

    /// <summary>Whether a diagnostic in <paramref name="file"/> concerns the input.</summary>
    public bool Holds(string file) => Path is null
        || (Folder ? file.StartsWith(Path, StringComparison.OrdinalIgnoreCase) : string.Equals(file, Path, StringComparison.OrdinalIgnoreCase));
}
