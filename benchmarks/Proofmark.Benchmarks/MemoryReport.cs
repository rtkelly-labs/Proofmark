using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Loggers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.Tests.Parity;

namespace Proofmark.Benchmarks;

/// <summary>
/// What the generator keeps alive, rather than what it allocates per run, over Resultful compiled as the project with
/// binding on (<see cref="GeneratorBenchmarks"/>' workload): the managed heap after a full collection with the IDE's
/// state held (the compilation and the driver that has run over it), then without the driver, so the difference is the
/// driver's own state (its step tables and our models); then the same after twenty edits, each a new compilation, with
/// how many of the replaced compilations are still alive. Each mode runs in a fresh process: <c>--memory claims</c> for
/// the claim generator, <c>--memory empty</c> for a generator that does nothing, which is the driver's floor. The first
/// run is checked against the pin, or the report fails. Heap figures are stable for one runtime; peak working set is the
/// whole process.
/// </summary>
internal static class MemoryReport
{
    private const int Edits = 20;

    public static int Run(string mode)
    {
        // Everything held lives in the fields of one holder and is made in a helper that doesn't inline: unoptimised
        // code keeps a method's locals alive to its end, which would hide what dropping them frees.
        var claims = mode != "empty";
        var held = new Held(claims ? () => new Generator.ClaimGenerator().AsSourceGenerator() : () => new EmptyGenerator().AsSourceGenerator());
        Compile(held);
        var compiled = Heap();

        var before = GC.GetTotalAllocatedBytes(precise: true);
        RunCold(held, claims);
        var cold = GC.GetTotalAllocatedBytes(precise: true) - before;
        var withDriver = Heap();
        held.Driver = null;
        var withoutDriver = Heap();

        RunCold(held, claims);
        var replaced = RunEdited(held, claims);
        var withDriverAfterEdits = Heap();
        var alive = replaced.Count(compilation => compilation.IsAlive);
        held.Driver = null;
        var withoutDriverAfterEdits = Heap();
        var peak = Process.GetCurrentProcess().PeakWorkingSet64;

        ConsoleLogger.Default.WriteLineResult(
            $"{mode}: heap with the compilation {Mb(compiled)}; the driver retains {Mb(withDriver - withoutDriver)} "
            + $"after a cold run, {Mb(withDriverAfterEdits - withoutDriverAfterEdits)} after {Edits} edits; the cold run "
            + $"allocated {Mb(cold)}; {alive} of the {Edits} replaced compilations kept alive; "
            + $"peak working set {(peak > 0 ? Mb(peak) : "not reported here")}.");
        return alive == 0 ? 0 : 1;
    }

    private static string Mb(long bytes) => $"{bytes / 1e6:F2} MB";

    private static long Heap()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Compile(Held held)
    {
        held.Trees = ResultfulWorkload.Trees(Pinned.Sources, CancellationToken.None);
        held.Compilation = GeneratorBenchmarks.Project(held.Trees);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunCold(Held held, bool claims)
    {
        held.Driver = CSharpGeneratorDriver.Create([held.Generator()], parseOptions: ResultfulWorkload.Parse).RunGenerators(held.Compilation!);
        if (claims)
        {
            _ = Pinned.Work("rewritten, own", held.Driver, "the memory report's first run");
        }
    }

    /// <summary>Runs the driver over <see cref="Edits"/> edits, each a new compilation, dropping each one it replaced, as the IDE does.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> RunEdited(Held held, bool claims)
    {
        var replaced = new List<WeakReference>(Edits);
        var original = held.Trees.Single(tree => tree.FilePath == "/Resultful/Option.cs");
        for (var edit = 0; edit < Edits; edit++)
        {
            // return (value); then return ((value)); and so on: a different body each time.
            var tree = held.Compilation!.SyntaxTrees.Single(tree => tree.FilePath == original.FilePath);
            var body = $"return {new string('(', edit + 1)}value{new string(')', edit + 1)};";
            var edited = held.Compilation.ReplaceSyntaxTree(tree, Pinned.Edit(original, "return value;", body));
            held.Driver = held.Driver!.RunGenerators(edited);
            if (claims)
            {
                _ = Pinned.Work("rewritten, own", held.Driver, $"edit {edit + 1}");
            }

            replaced.Add(new WeakReference(held.Compilation));
            held.Compilation = edited;
        }

        return replaced;
    }

    private sealed class Held(Func<ISourceGenerator> generator)
    {
        public Func<ISourceGenerator> Generator { get; } = generator;

        public ImmutableArray<SyntaxTree> Trees { get; set; }

        public CSharpCompilation? Compilation { get; set; }

        public GeneratorDriver? Driver { get; set; }
    }

    /// <summary>A generator that registers nothing: the driver's own cost.</summary>
    private sealed class EmptyGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
        }
    }
}
