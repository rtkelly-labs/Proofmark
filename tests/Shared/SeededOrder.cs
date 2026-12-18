using System.Globalization;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

[assembly: TestCollectionOrderer(typeof(Proofmark.TestSupport.SeededOrder))]
[assembly: TestClassOrderer(typeof(Proofmark.TestSupport.SeededOrder))]
[assembly: TestCaseOrderer(typeof(Proofmark.TestSupport.SeededOrder))]

namespace Proofmark.TestSupport;

/// <summary>
/// Runs collections, classes and cases in an order drawn from xUnit's seed, so no test can lean on another having run
/// first. xUnit picks a new seed each run and `--seed N` repeats one; <see cref="RunSeed"/> writes it into the report.
/// The order is a keyed hash of each test's unique ID, so one seed always gives one order, whatever order xUnit found
/// the tests in. Linked into every suite by tests/Directory.Build.props.
/// </summary>
public sealed class SeededOrder : ITestCollectionOrderer, ITestClassOrderer, ITestCaseOrderer
{
    public IReadOnlyCollection<TTestCollection> OrderTestCollections<TTestCollection>(IReadOnlyCollection<TTestCollection> testCollections)
        where TTestCollection : ITestCollection =>
        [.. testCollections.OrderBy(static c => Key(c.UniqueID)).ThenBy(static c => c.UniqueID, StringComparer.Ordinal)];

    public IReadOnlyCollection<TTestClass?> OrderTestClasses<TTestClass>(IReadOnlyCollection<TTestClass?> testClasses)
        where TTestClass : ITestClass =>
        [.. testClasses.OrderBy(static c => Key(c?.UniqueID ?? "")).ThenBy(static c => c?.UniqueID, StringComparer.Ordinal)];

    public IReadOnlyCollection<TTestCase> OrderTestCases<TTestCase>(IReadOnlyCollection<TTestCase> testCases)
        where TTestCase : notnull, ITestCase =>
        [.. testCases.OrderBy(static c => Key(c.UniqueID)).ThenBy(static c => c.UniqueID, StringComparer.Ordinal)];

    /// <summary>FNV-1a over the seed and the ID: stable across processes, unlike <see cref="HashCode"/>.</summary>
    private static ulong Key(string id)
    {
        var hash = 14695981039346656037UL;
        foreach (var c in Randomizer.Seed.ToString(CultureInfo.InvariantCulture) + "/" + id)
        {
            hash = (hash ^ c) * 1099511628211UL;
        }

        return hash;
    }
}

/// <summary>Writes the run's seed into the test report, so a failure that only one order shows can be repeated.</summary>
public sealed class RunSeed
{
    [Fact]
    public void The_run_records_its_seed()
    {
        var seed = Randomizer.Seed;
        TestContext.Current.TestOutputHelper!.WriteLine($"seed {seed.ToString(CultureInfo.InvariantCulture)}: rerun this order with --seed {seed.ToString(CultureInfo.InvariantCulture)}");
        TestContext.Current.AddAttachment("seed", seed.ToString(CultureInfo.InvariantCulture));
    }
}
