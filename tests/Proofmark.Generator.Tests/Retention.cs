using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator.DocClaims;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>
/// What the generator keeps alive between runs, which the IDE holds for as long as the project is open: never the
/// compilation an edit replaced, and members no bigger than the claims they carry. The benchmarks report the heap
/// figures (<c>--memory</c>); these hold the parts that don't depend on the runtime.
/// </summary>
public sealed class Retention
{
    private const string Shop = """
        public class Shop
        {
            /// <summary>Pays.</summary>
            /// <code>
            /// a ── Pay(x =&gt; x + 1) ──▶ b
            /// [1, 2] ── Pay(x =&gt; x * 2) ──▶ [2, 4]
            /// </code>
            public int Pay(int amount)
            {
                var total = amount * 2;
                return total;
            }

            /// <code lang="gherkin">
            /// Scenario: refund
            ///   When a ── Refund()
            ///   Then b
            /// </code>
            public void Refund() { }
        }
        """;

    // Measured: the 2 members hold 33 objects and 236 characters (their lines, the lines as written where an entity
    // was decoded, the IDs and names; the file path is shared); budgets are about 20% over.
    private const int ObjectBudget = 40;
    private const int CharacterBudget = 285;

    [Fact]
    public void The_driver_lets_go_of_the_compilation_an_edit_replaced()
    {
        var (driver, replaced) = RunThenEdit();

        Collect();

        Assert.False(replaced.IsAlive);
        GC.KeepAlive(driver);
    }

    [Fact]
    public void Members_keep_little_more_than_their_claims()
    {
        var walk = new Walk();
        var members = Driver.Members(Shop);
        foreach (var member in members)
        {
            walk.Visit(member);
        }

        var claims = members.SelectMany(member => member.Blocks).SelectMany(block => block.Lines).Sum(line => line.Text.Length);

        Assert.Equal(2, members.Count);
        Assert.InRange(walk.Objects, members.Count, ObjectBudget);
        Assert.InRange(walk.Characters, claims, CharacterBudget);
    }

    [Fact]
    public void With_binding_on_twenty_edits_leave_no_replaced_compilation_alive()
    {
        var (driver, replaced) = BoundEdits(20);

        Collect();

        Assert.Equal(20, replaced.Length);
        Assert.All(replaced, compilation => Assert.False(compilation.IsAlive));
        GC.KeepAlive(driver);
    }

    [Fact]
    public void Bound_models_hold_no_compilation_symbol_or_syntax_and_little_more_than_their_tests()
    {
        var run = BoundRun(new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        var walk = new Walk();
        var bound = run.TrackedOutputSteps["ImplementationSourceOutput"].Single().Inputs.Single().Source.Outputs.Single().Value;
        walk.Visit(bound);
        foreach (var read in run.TrackedSteps[TrackingNames.LibraryMembers].SelectMany(step => step.Outputs))
        {
            walk.Visit(read.Value);
        }

        var tests = run.GeneratedSources.Sum(source => source.SourceText.Length);

        Assert.Equal("BindResult", bound.GetType().Name);
        Assert.Empty(walk.Forbidden);
        Assert.InRange(walk.Characters, tests, BoundCharacterBudget);
        Assert.InRange(walk.Objects, run.GeneratedSources.Length, BoundObjectBudget);
    }

    // Measured: the bound result and the forwarded file's members hold 45 objects and 2,781 characters (the generated
    // tests' text, the claims and their keys, and each claim's timing key); budgets are about 20% over.
    private const int BoundObjectBudget = 54;
    private const int BoundCharacterBudget = 3300;

    private const string Lib = """
        namespace Lib;

        public static class Calc
        {
            /// <code>
            /// 2, 3 ── Add() ──▶ 5
            /// -2, 2 ── Add() ──▶ 0
            /// </code>
            public static int Add(int a, int b) => a + b;

            /// <code>[1, 2] ── Add(3) ──▶ [1, 2, 3]</code>
            public static int[] Add(int[] items, int item) => [.. items, item];
        }
        """;

    private static readonly CSharpParseOptions BoundParse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private const string LibTests = """
        namespace Lib.Tests;

        public static class Helper
        {
            public static int Value() => 1;
        }
        """;

    /// <summary>One run of the generator, binding on, over a test project for <see cref="Lib"/>.</summary>
    private static GeneratorRunResult BoundRun(GeneratorDriverOptions options)
    {
        var (driver, compilation) = Bound(options);
        var run = driver.RunGenerators(compilation, TestContext.Current.CancellationToken).GetRunResult().Results.Single();
        Assert.Null(run.Exception);
        Assert.NotEmpty(run.GeneratedSources);
        return run;
    }

    private static (GeneratorDriver Driver, Compilation Compilation) Bound(GeneratorDriverOptions options)
    {
        var project = Binding.DocProject.Of(Lib);
        var compilation = CSharpCompilation.Create(
            "Lib.Tests",
            [CSharpSyntaxTree.ParseText(LibTests, BoundParse, "/tests/Helper.cs", cancellationToken: TestContext.Current.CancellationToken)],
            [.. Binding.DocProject.Platform.Value, project.LibraryReference],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var additional = new Binding.DocProject.Text(Binding.DocProject.LibPath, Lib);
        var driver = CSharpGeneratorDriver.Create([new ClaimGenerator().AsSourceGenerator()], [additional], BoundParse, new Binding.DocProject.Options(additional), options);
        return (driver, compilation);
    }

    /// <summary>A driver, binding on and without tracking as a build runs it, over <paramref name="edits"/> edits; each replaced compilation, weakly.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (GeneratorDriver Driver, WeakReference[] Replaced) BoundEdits(int edits)
    {
        var (driver, compilation) = Bound(new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None));
        driver = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);
        var replaced = new WeakReference[edits];
        for (var edit = 0; edit < edits; edit++)
        {
            var tree = compilation.SyntaxTrees.Single();
            var text = tree.GetText(TestContext.Current.CancellationToken);
            var at = text.ToString().IndexOf("=> ", StringComparison.Ordinal) + 3;
            var next = compilation.ReplaceSyntaxTree(tree, tree.WithChangedText(text.WithChanges(new TextChange(new TextSpan(at, 1), (edit + 2).ToString(System.Globalization.CultureInfo.InvariantCulture)[^1..]))));
            driver = driver.RunGenerators(next, TestContext.Current.CancellationToken);
            Assert.NotEmpty(driver.GetRunResult().Results.Single().GeneratedSources);
            replaced[edit] = new WeakReference(compilation);
            compilation = next;
        }

        return (driver, replaced);
    }

    /// <summary>Runs a driver without step tracking, as the IDE does, then over an edit, and drops the first compilation.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (GeneratorDriver Driver, WeakReference Replaced) RunThenEdit()
    {
        var compilation = Driver.Compile(Shop);
        var driver = CSharpGeneratorDriver.Create([new ClaimGenerator().AsSourceGenerator()], parseOptions: Driver.Parse)
            .RunGenerators(compilation);
        var tree = compilation.SyntaxTrees.Single();
        var text = tree.GetText(TestContext.Current.CancellationToken);
        var at = text.ToString().IndexOf("* 2;", StringComparison.Ordinal);
        var edited = compilation.ReplaceSyntaxTree(tree, tree.WithChangedText(text.WithChanges(new TextChange(new TextSpan(at, 3), "* 3"))));
        return (driver.RunGenerators(edited), new WeakReference(compilation));
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    /// <summary>Counts the distinct objects reachable from a model and the characters of its distinct strings.</summary>
    private sealed class Walk
    {
        private readonly HashSet<object> _seen = new(ReferenceEqualityComparer.Instance);

        public int Objects { get; private set; }

        public int Characters { get; private set; }

        /// <summary>What a cached model must never hold: each compiler object found, by type.</summary>
        public List<string> Forbidden { get; } = [];

        public void Visit(object? value)
        {
            if (value is null || value.GetType() is { IsPrimitive: true } or { IsEnum: true })
            {
                return;
            }

            if (value is Compilation or ISymbol or SemanticModel or SyntaxNode or SyntaxTree)
            {
                Forbidden.Add(value.GetType().Name);
                return;
            }

            if (!value.GetType().IsValueType)
            {
                if (!_seen.Add(value))
                {
                    return;
                }

                Objects++;
            }

            if (value is string text)
            {
                Characters += text.Length;
            }
            else if (value is Array items)
            {
                foreach (var item in items)
                {
                    Visit(item);
                }
            }
            else
            {
                foreach (var field in value.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    Visit(field.GetValue(value));
                }
            }
        }
    }
}
