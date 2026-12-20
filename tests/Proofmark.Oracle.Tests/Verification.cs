using System.Text.Json;
using Proofmark.Expressions;
using Xunit;
namespace Proofmark.Oracle.Tests;

public static class Verification
{
    [method: System.Text.Json.Serialization.JsonConstructor]
    private readonly record struct Option(string? Mode, string? Host, int Line = 1, int Column = 1);
    private readonly record struct Case(string Option, string Input, string? Error, int[]? Span);
    private readonly record struct Entry(string Option, string Input);
    private readonly record struct Table(Dictionary<string, Option> Options, Case[] Cases, Entry[] Corpus, string[] Suites);
    internal static string Read(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file));
    private static Table Load() => JsonSerializer.Deserialize<Table>(Read("Options.json"))!;
    internal static string[] Scheduled => Load().Suites;
    public static bool Verify(string suite)
    {
        var table = Load();
        Assert.Contains(suite, table.Suites);
        Assert.Equal(["examples"], table.Suites);
        Examples(table);
        return true;
    }
    private static void Examples(Table table)
    {
        var production = new ProductionSyntax(); var syntax = new CelOracle(production, new FarkleParser());
        var framing = new ProductionFraming(); var upstream = new GherkinFraming();
        Assert.NotEmpty(table.Cases);
        Assert.True(table.Options.Keys.ToHashSet().SetEquals(table.Cases.Select(static row => row.Option)));
        foreach (var row in table.Cases)
        {
            var option = table.Options[row.Option];
            Assert.NotEqual(option.Mode == null, option.Host == null);
            IReadOnlyList<Fault> faults;
            bool success;
            if (option.Mode != null)
            {
                var parsed = syntax.Check(new Source(row.Input, option.Line, option.Column), Enum.Parse<Mode>(option.Mode));
                faults = parsed.Diagnostics;
                success = parsed.Succeeded;
            }
            else
            {
                Assert.Equal("Gherkin", option.Host);
                var expected = framing.Parse(row.Input);
                var actual = upstream.Parse(row.Input);
                Assert.Equal(expected.Succeeded, actual.Succeeded);
                if (expected.Succeeded)
                {
                    Assert.Equal(expected.Slices, actual.Slices);
                }
                faults = expected.Diagnostics;
                success = expected.Succeeded;
            }
            bool expectedRow = row.Error == null
                ? success && faults.Count == 0 && row.Span == null
                : !success && faults is [var fault] && fault.Code == row.Error &&
                  row.Span is [int start, int end] && fault.Span == new Span(start, end);
            Assert.True(expectedRow, $"Table expectation failed for {row.Input}: {string.Join(", ", faults)}");
        }
        foreach (var row in table.Corpus)
        {
            var option = table.Options[row.Option];
            if (option.Mode != null)
            {
                _ = syntax.Check(new Source(row.Input, option.Line, option.Column), Enum.Parse<Mode>(option.Mode));
            }
            else
            {
                var expected = framing.Parse(row.Input);
                var actual = upstream.Parse(row.Input);
                Assert.Equal(expected.Succeeded, actual.Succeeded);
                if (expected.Succeeded)
                {
                    Assert.Equal(expected.Slices, actual.Slices);
                }
            }
        }
    }
}
