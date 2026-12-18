using System.Text.RegularExpressions;

namespace Proofmark.Tool.Shell;

/// <summary>
/// The test projects that bind a library's doc claims: each project of the repository that names the library in a
/// <c>&lt;ProofmarkDocProject Include="..."/&gt;</c> item. A library's own build runs no generator, so its claims are
/// checked by building these.
/// </summary>
internal static partial class Consumers
{
    /// <summary>The projects that name <paramref name="library"/> as a doc project, in path order; the repository is the
    /// nearest folder above it holding <c>.git</c>, else the library's parent folder.</summary>
    public static IReadOnlyList<string> Of(string library)
    {
        var root = Root(Path.GetDirectoryName(library)!);
        return [.. Inputs.Walk(root)
            .Where(static file => file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Where(project => DocProjects(project).Any(named => string.Equals(named, library, StringComparison.OrdinalIgnoreCase)))];
    }

    /// <summary>Each project <paramref name="project"/>'s <c>ProofmarkDocProject</c> items name, as full paths.</summary>
    public static IEnumerable<string> DocProjects(string project)
    {
        var directory = Path.GetDirectoryName(project)!;
        return DocProject().Matches(File.ReadAllText(project))
            .Select(match => Path.GetFullPath(match.Groups["path"].Value.Replace('\\', '/'), directory));
    }

    private static string Root(string start)
    {
        for (var directory = start; directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (Directory.Exists(Path.Combine(directory, ".git")) || File.Exists(Path.Combine(directory, ".git")))
            {
                return directory;
            }
        }

        return Path.GetFullPath(Path.Combine(start, ".."));
    }

    [GeneratedRegex("""<ProofmarkDocProject\s+Include\s*=\s*"(?<path>[^"]+)"\s*/?>""", RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant)]
    private static partial Regex DocProject();
}
