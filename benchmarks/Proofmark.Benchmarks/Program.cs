using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Exporters.Json;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;

namespace Proofmark.Benchmarks;

/// <summary>
/// Runs the suites with the estate's shape: in-process, one launch, 3 warm-ups and 10 iterations, allocations measured,
/// JSON and GitHub Markdown exported. <c>--smoke</c> runs each benchmark once (BenchmarkDotNet's Dry job), as the pull
/// request check does; <c>--memory claims|empty</c> reports retained memory instead (<see cref="MemoryReport"/>); every
/// other argument goes to BenchmarkDotNet (<c>--filter *Generator*</c>).
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args is ["--memory", var mode])
        {
            return MemoryReport.Run(mode);
        }

        var smoke = args.Contains("--smoke", StringComparer.Ordinal);
        var job = (smoke ? Job.Dry : Job.Default.WithLaunchCount(1).WithWarmupCount(3).WithIterationCount(10))
            .WithToolchain(InProcessEmitToolchain.Instance);
        var config = ManualConfig.CreateEmpty()
            .AddJob(job)
            .AddColumnProvider(DefaultColumnProviders.Instance)
            .AddDiagnoser(MemoryDiagnoser.Default)
            .AddExporter(JsonExporter.Full, MarkdownExporter.GitHub)
            .AddLogger(BenchmarkDotNet.Loggers.ConsoleLogger.Default)
            .WithOptions(ConfigOptions.DisableOptimizationsValidator | ConfigOptions.StopOnFirstError);
        var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly)
            .Run([.. args.Where(arg => arg != "--smoke")], config).ToList();
        // A setup that throws (a benchmark that did not do its pinned work) can leave a case without a report.
        return summaries.Count == 0 || summaries.Any(summary => summary.HasCriticalValidationErrors
            || summary.Reports.Length != summary.BenchmarksCases.Length
            || summary.Reports.Any(report => !report.Success)) ? 1 : 0;
    }
}
