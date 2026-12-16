namespace Proofmark.Fuzz;

/// <summary>Runs saved inputs through a target without libFuzzer: to check a crash, or a whole corpus, on any machine.</summary>
internal static class Replay
{
    public static int Run(Target target, IEnumerable<string> paths)
    {
        var files = paths
            .SelectMany(static path => Directory.Exists(path) ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories) : [path])
            .Order(StringComparer.Ordinal)
            .ToList();
        var failures = 0;
        foreach (var file in files)
        {
            try
            {
                target.Check(File.ReadAllBytes(file));
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                failures++;
                Console.Out.WriteLine($"FAIL {file}\n{exception.GetType().Name}: {exception.Message}\n{exception.StackTrace}\n");
            }
        }

        Console.Out.WriteLine($"{target.Name}: {files.Count} inputs, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
