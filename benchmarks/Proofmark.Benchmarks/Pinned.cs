using Microsoft.CodeAnalysis;
using Proofmark.Generator.Tests.Parity;

namespace Proofmark.Benchmarks;

/// <summary>
/// The check every generator benchmark runs in its setup, untimed, before anything is measured: each operation, run
/// once, must do the work resultful.workload.txt pins (the generator suites pin it from the same workload), or the
/// editor's nothing, or the setup throws and the run fails. A benchmark that binds nothing can't report a speed-up.
/// </summary>
internal static class Pinned
{
    private static readonly string Pin = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Corpus", "resultful.workload.txt")).ReplaceLineEndings("\n");

    /// <summary>The platform, OneOf, xUnit v3 and Proofmark.Testing, as a test project over Resultful references them.</summary>
    public static System.Collections.Immutable.ImmutableArray<MetadataReference> Platform { get; } =
        ResultfulWorkload.Platform(typeof(OneOf.OneOf<,>).Assembly.Location);

    /// <summary>
    /// Resultful's vendored files with their claims rewritten as Resultful will write them, so binding sees the whole
    /// corpus (the raw lines mostly stop at parsing: 31 tests, against 200).
    /// </summary>
    public static System.Collections.Immutable.ImmutableArray<(string Path, string Text)> Sources { get; } =
        ResultfulWorkload.Rewritten(
            ResultfulWorkload.Sources(Path.Combine(AppContext.BaseDirectory, "Corpus", "resultful")),
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Corpus", "resultful.raw.claims")),
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Corpus", "resultful.claims")));

    /// <summary>Throws unless <paramref name="driver"/>'s last run gave the counts pinned under <paramref name="heading"/>.</summary>
    public static GeneratorDriver Work(string heading, GeneratorDriver driver, string operation)
    {
        var expected = ResultfulWorkload.Section(Pin, heading);
        var actual = ResultfulWorkload.Counts(heading, driver.GetRunResult().Results.Single());
        return expected.Length > 0 && actual == expected
            ? driver
            : throw new InvalidOperationException($"{operation} did not do the pinned work.\nPinned:\n{expected}\nGot:\n{actual}");
    }

    /// <summary>Throws unless <paramref name="driver"/>'s last run, as the editor runs it, generated and reported nothing.</summary>
    public static GeneratorDriver Nothing(GeneratorDriver driver, string operation)
    {
        var run = driver.GetRunResult().Results.Single();
        return run.Exception is null && run.GeneratedSources.IsEmpty && run.Diagnostics.IsEmpty
            ? driver
            : throw new InvalidOperationException($"{operation}, as the editor runs it, should generate nothing: {ResultfulWorkload.Counts("editor", run)}");
    }

    /// <summary>Throws unless <paramref name="compilation"/> emits without an error.</summary>
    public static bool Emits(Compilation compilation, string operation)
    {
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        return emitted.Success
            ? true
            : throw new InvalidOperationException($"{operation} does not emit: {string.Join("; ", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(5))}");
    }

    /// <summary>
    /// The bytes one call allocates in the process (the compiler binds on pool threads, so this thread's count misses
    /// most of it; nothing else runs in setup): the least of three runs, after one to warm up.
    /// </summary>
    public static long LeastAllocated(Func<object> operation)
    {
        _ = operation();
        var least = long.MaxValue;
        for (var run = 0; run < 3; run++)
        {
            var before = GC.GetTotalAllocatedBytes(precise: true);
            _ = operation();
            least = Math.Min(least, GC.GetTotalAllocatedBytes(precise: true) - before);
        }

        return least;
    }

    /// <summary>The tree with the first <paramref name="find"/> replaced, reparsed incrementally as the IDE does.</summary>
    public static SyntaxTree Edit(SyntaxTree tree, string find, string replace)
    {
        var text = tree.GetText();
        var at = text.ToString().IndexOf(find, StringComparison.Ordinal);
        return at < 0
            ? throw new InvalidOperationException($"'{find}' is not in {tree.FilePath}")
            : tree.WithChangedText(text.WithChanges(new Microsoft.CodeAnalysis.Text.TextChange(new Microsoft.CodeAnalysis.Text.TextSpan(at, find.Length), replace)));
    }
}
