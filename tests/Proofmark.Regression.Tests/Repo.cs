namespace Proofmark.Regression.Tests;

/// <summary>Where the repository is, found from the test's output folder by the global.json at its root.</summary>
internal static class Repo
{
    public static readonly string Root = FindRoot();

    /// <summary>Whether a path is under a bin or obj folder, which hold build output rather than sources.</summary>
    public static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

    private static string FindRoot()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "global.json")))
        {
            directory = Path.GetDirectoryName(directory)!;
        }

        return directory;
    }
}
