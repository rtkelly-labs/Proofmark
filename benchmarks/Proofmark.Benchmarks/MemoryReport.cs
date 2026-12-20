using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Loggers;
using Microsoft.CodeAnalysis;
using Proofmark.Generator;

namespace Proofmark.Benchmarks;

/// <summary>
/// What the generator keeps alive, rather than what it allocates per run: the managed heap after a full collection with
/// the IDE's state held (the compilation and the driver that has run over it), then without the driver, so the
/// difference is the driver's own state (its step tables, our models and the nodes they hold). Each mode runs in a
/// fresh process: <c>--memory claims</c> for the claim generator, <c>--memory empty</c> for a generator that does
/// nothing, which is the driver's floor. Heap figures are stable for one runtime; peak working set is the whole process.
/// </summary>
internal static class MemoryReport
{
    public static int Run(string mode)
    {
        // Everything held lives in the fields of one holder and is made in a helper that doesn't inline: unoptimised
        // code keeps a method's locals alive to its end, which would hide what dropping them frees.
        var held = new Held(mode == "empty"
            ? () => new EmptyGenerator().AsSourceGenerator()
            : () => new ClaimGenerator().AsSourceGenerator());
        Compile(held);
        var compiled = Heap();

        var before = GC.GetTotalAllocatedBytes(precise: true);
        RunCold(held);
        var cold = GC.GetTotalAllocatedBytes(precise: true) - before;
        var withDriver = Heap();
        held.Driver = null;
        var withoutDriver = Heap();

        RunCold(held);
        var replaced = RunEdited(held);
        var withDriverAfterEdit = Heap();
        var compilationLives = replaced.IsAlive;
        held.Driver = null;
        var withoutDriverAfterEdit = Heap();
        var peak = Process.GetCurrentProcess().PeakWorkingSet64;

        ConsoleLogger.Default.WriteLineResult(
            $"{mode}: heap with the compilation {Mb(compiled)}; the driver retains {Mb(withDriver - withoutDriver)} "
            + $"after a cold run, {Mb(withDriverAfterEdit - withoutDriverAfterEdit)} after an edit; the cold run "
            + $"allocated {Mb(cold)}; the replaced compilation is {(compilationLives ? "kept alive" : "collected")}; "
            + $"peak working set {(peak > 0 ? Mb(peak) : "not reported here")}.");
        return 0;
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
        held.Trees = GeneratorBenchmarks.Trees();
        held.Compilation = GeneratorBenchmarks.Library(held.Trees);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunCold(Held held) =>
        held.Driver = GeneratorBenchmarks.Driver(held.Generator()).RunGenerators(held.Compilation!);

    /// <summary>Runs the driver over an edited compilation and drops the one it replaced, as the IDE does.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunEdited(Held held)
    {
        var tree = held.Trees[0];
        var edited = held.Compilation!.ReplaceSyntaxTree(tree, GeneratorBenchmarks.Edit(tree, "var y = x * 2;", "var y = x * 3;"));
        held.Driver = held.Driver!.RunGenerators(edited);
        var replaced = new WeakReference(held.Compilation);
        held.Compilation = edited;
        return replaced;
    }

    private sealed class Held(Func<ISourceGenerator> generator)
    {
        public Func<ISourceGenerator> Generator { get; } = generator;

        public SyntaxTree[] Trees { get; set; } = [];

        public Microsoft.CodeAnalysis.CSharp.CSharpCompilation? Compilation { get; set; }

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
