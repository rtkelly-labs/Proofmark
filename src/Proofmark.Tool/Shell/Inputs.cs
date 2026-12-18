namespace Proofmark.Tool.Shell;

/// <summary>What a path argument names: a project to build, or a file to read, and the project a file belongs to.</summary>
/// <param name="Path">The full path.</param>
/// <param name="Project">The project file that holds it (itself for a project), or null for a file in none.</param>
internal sealed record Input(string Path, string? Project)
{
    /// <summary>Whether the path is a project file.</summary>
    public bool IsProject => Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);

    /// <summary>The file's extension, lower case: <c>.claims</c>, <c>.md</c>, <c>.cs</c>, <c>.csproj</c>.</summary>
    public string Extension => System.IO.Path.GetExtension(Path).ToLowerInvariant();
}

/// <summary>Turns path arguments into inputs: a file as it is, a directory as every file of the given kinds under it
/// (build output and hidden folders skipped).</summary>
internal static class Inputs
{
    private static readonly string[] Skipped = ["bin", "obj", "node_modules", "artifacts", "paket-files", "TestResults"];

    /// <summary>The inputs <paramref name="paths"/> name, in path order: a named file with one of <paramref name="named"/>,
    /// and each file under a named directory with one of <paramref name="walked"/>; <paramref name="error"/> names a path
    /// that is missing or of another kind.</summary>
    public static IReadOnlyList<Input> Resolve(ToolContext context, IReadOnlyList<string> paths, IReadOnlyCollection<string> named, IReadOnlyCollection<string> walked, out string? error)
    {
        error = null;
        var found = new SortedDictionary<string, Input>(StringComparer.Ordinal);
        foreach (var argument in paths)
        {
            var path = context.Full(argument);
            if (Directory.Exists(path))
            {
                foreach (var file in Walk(path).Where(file => walked.Contains(System.IO.Path.GetExtension(file).ToLowerInvariant())))
                {
                    found[file] = new Input(file, ProjectOf(file));
                }
            }
            else if (File.Exists(path) && named.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant()))
            {
                found[path] = new Input(path, ProjectOf(path));
            }
            else
            {
                error = File.Exists(path)
                    ? $"{argument} is no {string.Join(", ", named)} file"
                    : $"{argument} is no file or directory";
                return [];
            }
        }

        return [.. found.Values];
    }

    /// <summary>The project file nearest above <paramref name="file"/> (the file itself when it is one), or null.</summary>
    public static string? ProjectOf(string file)
    {
        if (file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            return file;
        }

        for (var directory = System.IO.Path.GetDirectoryName(file); directory is not null; directory = System.IO.Path.GetDirectoryName(directory))
        {
            if (Directory.GetFiles(directory, "*.csproj").Order(StringComparer.Ordinal).FirstOrDefault() is { } project)
            {
                return project;
            }
        }

        return null;
    }

    /// <summary>Every file under <paramref name="directory"/>, in path order, build output and hidden folders skipped.</summary>
    public static IEnumerable<string> Walk(string directory)
    {
        foreach (var file in Directory.GetFiles(directory).Order(StringComparer.Ordinal))
        {
            yield return file;
        }

        foreach (var child in Directory.GetDirectories(directory).Order(StringComparer.Ordinal))
        {
            var name = System.IO.Path.GetFileName(child);
            if (name.StartsWith('.') || Skipped.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var file in Walk(child))
            {
                yield return file;
            }
        }
    }
}
