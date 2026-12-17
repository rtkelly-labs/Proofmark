using BenchmarkDotNet.Attributes;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Benchmarks;

/// <summary>
/// The evaluator's macros over lists of 32 to 1,024 items: <c>map</c> and <c>filter</c> join a running list once per
/// item they keep (charged as copying, built by appending), <c>all</c> and <c>exists</c> fold to a bool and may stop
/// early, and <c>transformMap</c> inserts into a running map (appended, charged as copied). Setup checks every result first, so a macro that
/// returned an error (PM0318 included) can't be timed as fast.
/// </summary>
public class MacroBenchmarks
{
    private Dictionary<string, Value> _bindings = [];
    private Expr _map = null!;
    private Expr _filterHalf = null!;
    private Expr _mapFiltered = null!;
    private Expr _all = null!;
    private Expr _existsFirst = null!;
    private Expr _transformMap = null!;

    /// <summary>The items in the list.</summary>
    [Params(32, 128, 512, 1024)]
    public int Items { get; set; }

    /// <summary>Parses each macro and checks what it gives over the list.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _bindings = new(StringComparer.Ordinal) { ["xs"] = Value.List(Enumerable.Range(0, Items).Select(static i => Value.Of((long)i))) };
        _map = Parse("xs.map(x, x)");
        _filterHalf = Parse("xs.filter(x, x % 2 == 0)");
        _mapFiltered = Parse("xs.map(x, x < 8, x * 2)");
        _all = Parse("xs.all(x, x >= 0)");
        _existsFirst = Parse("xs.exists(x, x == 0)");
        _transformMap = Parse("xs.transformMap(i, x, x)");
        Expect(Map(), $"{Items} items", static v => ((ListValue)v).Items.Count, Items);
        Expect(FilterHalf(), "half", static v => ((ListValue)v).Items.Count, Items / 2);
        Expect(MapFiltered(), "eight", static v => ((ListValue)v).Items.Count, 8);
        Expect(All(), "true", static v => v.ToString(), "true");
        Expect(ExistsFirst(), "true", static v => v.ToString(), "true");
        Expect(TransformMap(), $"{Items} entries", static v => ((MapValue)v).Count, Items);
    }

    /// <summary>Every item kept and joined on.</summary>
    [Benchmark(Baseline = true)]
    public Value Map() => Evaluator.Evaluate(_map, _bindings);

    /// <summary>Half the items kept.</summary>
    [Benchmark]
    public Value FilterHalf() => Evaluator.Evaluate(_filterHalf, _bindings);

    /// <summary>A map with a filter that keeps eight items.</summary>
    [Benchmark]
    public Value MapFiltered() => Evaluator.Evaluate(_mapFiltered, _bindings);

    /// <summary>A fold over every item, building nothing.</summary>
    [Benchmark]
    public Value All() => Evaluator.Evaluate(_all, _bindings);

    /// <summary>A fold that is settled by the first item; the loop still runs, its condition stops the steps.</summary>
    [Benchmark]
    public Value ExistsFirst() => Evaluator.Evaluate(_existsFirst, _bindings);

    /// <summary>A map built entry by entry: appended to one buffer, charged as if each insert copied.</summary>
    [Benchmark]
    public Value TransformMap() => Evaluator.Evaluate(_transformMap, _bindings);

    private static Expr Parse(string text) => Parser.Parse(text).Expression ?? throw new InvalidOperationException($"{text} does not parse");

    private static void Expect<T>(Value value, string what, Func<Value, T> measure, T expected)
    {
        if (value is ErrorValue || !EqualityComparer<T>.Default.Equals(measure(value), expected))
        {
            throw new InvalidOperationException($"expected {what}, got {value}");
        }
    }
}
