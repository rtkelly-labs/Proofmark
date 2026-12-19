extern alias CelOracleTests;
extern alias ClaimOracleTests;

using System.Text.Json;
using CelOracleTests::Proofmark.Cel.Tests.Oracle;
using ClaimOracleTests::Proofmark.Claims.Tests.Oracle;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Expressions;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Tests.Binding;
using Xunit;

namespace Proofmark.Generator.Tests.Oracle;

/// <summary>The public entry point the generated tests bind to in this test assembly.</summary>
public static class Verification
{
    [method: System.Text.Json.Serialization.JsonConstructor]
    private readonly record struct Option(string? Mode, string? Host, int Line = 1, int Column = 1);
    private readonly record struct Case(string Option, string Input, string? Error, int[]? Span);
    private readonly record struct Table(Dictionary<string, Option> Options, Case[] Cases, string[] Suites);

    internal static string Read(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Oracle", file));
    private static Table Load() => JsonSerializer.Deserialize<Table>(Read("Options.json"));
    internal static string[] Scheduled => Load().Suites;

    public static async Task<bool> Verify(string suite)
    {
        var table = Load();
        Assert.Contains(suite, table.Suites);
        var slr = new SlrParser();
        var production = new ProductionSyntax();
        var syntax = new CelOracle(production, slr);
        var framing = new TableFraming(slr);
        var hosts = new HostChecks(new FileFraming(), framing, syntax);
        var suites = new Suites(slr, syntax);
        switch (suite)
        {
            case "examples":
                Examples(table, syntax, hosts);
                var reverse = new CelOracle(slr, production);
                Examples(table, reverse, new HostChecks(new TableFraming(slr), new FileFraming(), reverse));
                break;
            case "witnesses":
                suites.Witnesses();
                break;
            case "mutations":
                suites.Mutations();
                break;
            case "typed":
                suites.Typed();
                break;
            case "compiler":
                await CompilerMatrix.Check(hosts);
                Assert.Equal(24, framing.Visited.Count);
                break;
            default:
                throw new InvalidDataException(suite);
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{suite} compared {syntax.Trees} trees and {syntax.Refusals} diagnostic sequences");
        return true;
    }

    private static void Examples(Table table, CelOracle syntax, HostChecks hosts)
    {
        Assert.NotEmpty(table.Cases);
        Assert.True(table.Options.Keys.ToHashSet().SetEquals(table.Cases.Select(row => row.Option)));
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
                var framed = hosts.Check(row.Input, Enum.Parse<Host>(option.Host!));
                faults = framed.Diagnostics;
                success = framed.Succeeded;
            }
            bool expected = row.Error == null
                ? success && faults.Count == 0 && row.Span == null
                : !success && faults is [var f] && f.Code == row.Error && row.Span is [int start, int end] && f.Span == new Span(start, end);
            Assert.True(expected, $"Table expectation failed for {row.Input}: {string.Join(", ", faults)}");
        }
    }
}

public sealed class OracleClaims
{
    [Fact]
    public async Task Proofmark_generates_and_runs_every_scheduled_check()
    {
        var claims = Verification.Read("Verification.claims");
        var scheduled = Verification.Scheduled;
        Assert.NotEmpty(scheduled);
        Assert.Distinct(scheduled);
        foreach (var suite in scheduled)
        {
            Assert.Contains($"\"{suite}\" -- Verify()", claims, StringComparison.Ordinal);
        }

        var compilation = CSharpCompilation.Create(
            "Oracle.Tests",
            references: [.. DocProject.Platform.Value, MetadataReference.CreateFromFile(typeof(Verification).Assembly.Location)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var source = new DocProject.Text("/tests/Verification.claims", claims);
        var driver = CSharpGeneratorDriver.Create(
            [new ClaimGenerator().AsSourceGenerator()],
            [source],
            CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            new DocProject.Options(ClaimsFile.Metadata, source));
        var ran = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, TestContext.Current.CancellationToken);
        var generated = new Generated(null, ran.GetRunResult(), output);
        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(scheduled.Length, outcomes.Count);
        Assert.All(outcomes, item => Assert.True(item.Value is null, $"{item.Key} {item.Value}"));
    }
}
