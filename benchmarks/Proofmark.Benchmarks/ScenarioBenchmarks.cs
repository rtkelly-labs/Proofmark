using BenchmarkDotNet.Attributes;
using Proofmark.Expressions;
using Proofmark.Scenarios;
using Proofmark.Scenarios.Gherkin;

namespace Proofmark.Benchmarks;

/// <summary>
/// The scenario model's readers: Resultful's parity claims line by line and block by block, and Cucumber's good
/// feature files through the Gherkin parser and the scenario parser above it.
/// </summary>
public class ScenarioBenchmarks
{
    private string[] _lines = [];
    private string[] _blocks = [];
    private string[] _features = [];
    private string _veryLong = string.Empty;
    private string _brokenTable = string.Empty;

    /// <summary>Flattens the corpora into the inputs each reader takes.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _lines = [.. Corpus.ClaimMembers.SelectMany(member => member.Lines)];
        _blocks = [.. Corpus.ClaimMembers.Select(member => string.Join("\n", member.Lines))];
        _features = [.. Corpus.Features.Values];
        _veryLong = Corpus.Features["very_long.feature"];
        _brokenTable = "Feature: f\n  Scenario: s\n    Given a\n"
            + string.Concat(Enumerable.Range(0, 4000).Select(row => row % 2 == 0 ? "    | a |\n" : "    | a | b |\n"));
    }

    /// <summary>Reads every parity claim line on its own.</summary>
    [Benchmark(Baseline = true)]
    public int ClaimLines()
    {
        var read = 0;
        foreach (var line in _lines)
        {
            read += ClaimParser.ParseLine(line, new Position(1, 1)).Line is null ? 0 : 1;
        }

        return read;
    }

    /// <summary>Reads every parity member's block, definitions resolved.</summary>
    [Benchmark]
    public int ClaimBlocks()
    {
        var claims = 0;
        foreach (var block in _blocks)
        {
            claims += ClaimParser.ParseBlock(block, new Position(1, 1)).Claims.Count;
        }

        return claims;
    }

    /// <summary>Parses Cucumber's very_long.feature.</summary>
    [Benchmark]
    public int GherkinVeryLong() => GherkinParser.Parse(_veryLong).Diagnostics.Count;

    /// <summary>A 4000-row table with every other row the wrong width: 2000 diagnostics, each located in the file.</summary>
    [Benchmark]
    public int GherkinBrokenTable() => GherkinParser.Parse(_brokenTable).Diagnostics.Count;

    /// <summary>Parses every good Cucumber feature file.</summary>
    [Benchmark]
    public int GherkinAll()
    {
        var diagnostics = 0;
        foreach (var feature in _features)
        {
            diagnostics += GherkinParser.Parse(feature).Diagnostics.Count;
        }

        return diagnostics;
    }

    /// <summary>Reads every good Cucumber feature file as claims (its steps are prose to the claim reader).</summary>
    [Benchmark]
    public int ScenariosAll()
    {
        var diagnostics = 0;
        foreach (var feature in _features)
        {
            diagnostics += ScenarioParser.Parse(feature).Diagnostics.Count;
        }

        return diagnostics;
    }
}
