extern alias ClaimOracleTests;

using ClaimOracleTests::Proofmark.Claims.Tests.Oracle;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Claims;
using Proofmark.Generator.Binding;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Gherkin;
using Proofmark.Generator.Model;
using Proofmark.Generator.Tests.Binding;
using Proofmark.Generator.Wiring;
using Proofmark.Testing;
using Proofmark.Testing.Gherkin;
using Xunit;

namespace Proofmark.Generator.Tests.Oracle;

internal static class CompilerMatrix
{
    public static async Task Check(HostChecks hosts)
    {
        var codes = FramingTests.CheckCorpus(hosts);
        CheckHelpers(codes);
        CheckRegressions();
        var cases = CompilerCases.All();
        int generated = 0, executed = 0;
        foreach (var item in cases)
        {
            if (!item.ForwardedDoc && item.ClaimsSource is { } source)
            {
                hosts.Check(source, Host.Claims);
            }

            var project = DocProject.Of(item.LibrarySource);
            if (item.Timings)
            {
                project.With("ProofmarkTimings", "true");
            }

            string[] tests = item.TestSource is { } text ? [text] : [];
            var result = item.ForwardedDoc
                ? project.Generate(item.IncludeLibraryReference, tests)
                : project.GenerateClaims(item.ClaimsSource!, DocProject.ClaimsPath, tests);
            var context = $"{item.Id} {item.Feature} {item.Mutation}";
            Assert.Null(Assert.Single(result.Run.Results).Exception);
            Assert.True(result.Errors.Count == 0, $"{context} {string.Join(" ", result.Errors)}");
            var diagnostics = result.Run.Diagnostics.Select(d => d.Id).ToArray();
            codes.UnionWith(diagnostics);
            generated += result.Sources.Values.Sum(s => s.Split('\n').Count(line =>
                line.TrimStart().StartsWith("[global::Xunit.Fact(", StringComparison.Ordinal) ||
                line.TrimStart().StartsWith("[global::Xunit.Theory(", StringComparison.Ordinal)));
            if (item.ExpectedDiagnostic is { } wanted)
            {
                Assert.True(diagnostics.Contains(wanted), $"{context} expected {wanted}, got {string.Join(" ", diagnostics)}");
                continue;
            }

            Assert.Empty(result.Diagnostics);

            var outcomes = await result.RunTests();
            executed += outcomes.Count;
            Assert.True(outcomes.Count > 0, context);
            var failures = outcomes.Values.OfType<ClaimFailedException>().Select(e => e.Code).ToArray();
            codes.UnionWith(failures);
            if (item.ExpectedRuntime is { } runtime)
            {
                Assert.True(failures is [var failure] && failure == runtime, $"{context} expected {runtime}, got {string.Join(" ", outcomes.Values)}");
            }
            else
            {
                Assert.All(outcomes.Values, Assert.Null);
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{hosts.Frames} frames, {hosts.Expressions} expressions, {cases.Count} cases, {generated} generated, {executed} executed, {codes.Count} codes");
        Assert.Equal(111, cases.Count);
        Assert.Equal(75, generated);
        Assert.Equal(66, executed);
        Assert.Equal(63, codes.Count);
    }

    private static void CheckRegressions()
    {
        static void Refusal(Generated result, string code, int column)
        {
            Assert.Null(Assert.Single(result.Run.Results).Exception);
            Assert.Empty(result.Errors);
            var diagnostic = Assert.Single(result.Run.Diagnostics);
            Assert.Equal(code, diagnostic.Id);
            var location = diagnostic.Location.GetLineSpan();
            Assert.Equal(DocProject.ClaimsPath, location.Path);
            Assert.Equal(2, location.StartLinePosition.Line + 1);
            Assert.Equal(column, location.StartLinePosition.Character + 1);
        }

        const string library = """
            namespace Shop;
            public interface IPayments { string Charge(string card, decimal amount); }
            public interface IInventory { int Stock(string item); }
            public interface IOrders { string Place(string item, string card); }
            public interface IClock { event System.Action Ticked; int Hour { get; } }
            public sealed class Orders(IPayments payments, IInventory inventory) : IOrders
            {
                public string Place(string item, string card) => "placed";
            }
            """;
        const string test = """
            using Proofmark.Testing.Wiring;
            namespace Shop.Tests;
            [ProofmarkWiring]
            public partial class OrdersWiring
            {
                public Shop.IOrders Orders(Shop.IPayments payments, Shop.IInventory inventory, Shop.IClock clock) => new Shop.Orders(payments, inventory);
            }
            """;

        Refusal(DocProject.Of(library).GenerateClaims("Shop.IOrders.Place\n    _orders.Place(\"tea\", \"card\") --> \"placed\"    given _clock.Hour == 1\n", DocProject.ClaimsPath, test), "PM0814", 5);
        var calc = DocProject.Of("namespace Lib; public static class Calc { public static int Add(int a, int b) => a + b; public static int Add(int a, int b, int c) => a + b + c; }");
        Refusal(calc.GenerateClaims("Lib.Calc.Add\n    2 -- Add(1) -- Add(1) --> 4\n"), "PM0620", 17);
        Refusal(calc.GenerateClaims("Lib.Calc.Add\n    await Add(2, 3) --> 5\n"), "PM0511", 5);
    }

    // These diagnostics belong to planning and runtime helpers outside the generator's source pipeline.
    private static void CheckHelpers(HashSet<string> codes)
    {
        var noRows = ScenarioParser.Parse("""
            Feature: f
              Scenario Outline: s
                When f()
                Then 1
                Examples:
                  | answer |
            """);
        var planned = GherkinPlan.Plan(noRows.Claims, "FFeature");
        var plan = Assert.Single(planned.Problems).Message;
        Assert.StartsWith("PM0704", plan, StringComparison.Ordinal);
        _ = codes.Add(plan[..6]);

        var setup = Assert.Throws<ClaimFailedException>(() => ScenarioVerdict.SetupGave("createPet(NewPet(\"Rex\")) --> Created", "Conflict"));
        var then = Assert.Throws<ClaimFailedException>(() => ScenarioVerdict.DoesNotHold("response.total > 0", ("total", -5)));
        var cell = GherkinExamples.CellMismatch(2, "answer", "Err(Declned)", "a value of IPayments.Charge's result", "Declined");
        Assert.Equal("PM0701", setup.Code);
        Assert.Equal("PM0702", then.Code);
        Assert.StartsWith("PM0703", cell, StringComparison.Ordinal);
        codes.UnionWith([setup.Code, then.Code, cell[..6]]);

        var compilation = CSharpCompilation.Create("Empty");
        var claim = ClaimParser.ParseBlock("_desk.Greet() --> 1", new(1, 1)).Claims[0];
        var wiring = new WiringModel(
            "DeskWiring",
            "global::Shop.Tests.DeskWiring",
            EquatableArray.From([new WiringMethod("Desk", "_desk", "global::Shop.IDesk", "IDesk", false, EquatableArray.From([new WiringParameter("_clock", "global::Shop.IClock", "IClock")]), null)]),
            EquatableArray<WiringDiagnostic>.Empty);
        var target = new DocTarget("global::Shop.IDesk", "Greet", DocMemberKind.Method, false, false, [], "Shop", "M:Shop.IDesk.Greet", "IDesk.Greet()");
        var diagnostics = new List<ClaimDiagnostic>();
        var setupFromCompose = ClaimWiring.Compose(
            claim,
            ClaimWiring.Names(claim),
            wiring,
            compilation,
            new ClaimLowering(ClaimScope.Of(compilation), target, new Dictionary<string, ClaimText>()),
            new SourceSpot("/lib/Lib.cs", 7, 9),
            0,
            diagnostics,
            TestContext.Current.CancellationToken);

        Assert.Null(setupFromCompose);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("PM0817", diagnostic.Id);
        _ = codes.Add(diagnostic.Id);
    }
}
