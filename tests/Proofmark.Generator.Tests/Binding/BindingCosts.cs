using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// What binding costs, with it on (a test project that references xUnit v3 and Proofmark.Testing, and a library
/// forwarded by <c>&lt;ProofmarkDocProject&gt;</c>): the driver still lets go of the compilation an edit replaced, and
/// a keystroke in the test project allocates within its budget.
/// Binding reruns at every compilation, since an edit anywhere can change what a claim binds to; its result is
/// equatable, so the output step, which adds the tests, reruns only when the tests change.
/// </summary>
[Collection(Alone.Name)]
public sealed class BindingCosts
{
    private const string Calc = """
        namespace Lib;

        public static class Calc
        {
            /// <summary>Adds.</summary>
            /// <code>
            /// 2, 3 ── Add() ──▶ 5
            /// 2, 3 ── Add() ──▶ 5.0
            /// </code>
            public static int Add(int a, int b) => a + b;
        }
        """;

    private const string Tests = """
        namespace Lib.Tests;

        public static class Helper
        {
            public static int Value() => 1;
        }

        public interface IClock { int Now(); }

        [Proofmark.Testing.Wiring.ProofmarkWiring]
        public partial class ClockWiring
        {
            public IClock Clock() => null!;
        }
        """;

    /// <summary><see cref="Calc"/>'s two claims, about the compiled library, in a <c>.claims</c> file.</summary>
    private const string ClaimsFile = "M:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 ── Add() ──▶ 5\n    2, 3 ── Add() ──▶ 5.0\n";

    // Measured: a keystroke in the test project, with two claims bound, compiled and unchanged and a wiring class read,
    // allocates 680 KB (binding and the compile check of the generated tests). The second claim's 5.0 can't be given the
    // call's int, so its class is checked twice, the second time comparing any two values: a claim C# can't type by its
    // call costs a second check. The budget is about a fifth over.
    private const long KeystrokeBudget = 820_000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void With_binding_on_the_driver_lets_go_of_the_compilation_an_edit_replaced()
    {
        var (driver, replaced) = RunThenEdit();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(replaced.IsAlive);
        GC.KeepAlive(driver);
    }

    /// <summary>The tests are an implementation output: the IDE, which turns those off, never binds on a keystroke.</summary>
    [Fact]
    public void The_IDE_does_not_bind()
    {
        var project = DocProject.Of(Calc);
        var additional = new DocProject.Text(DocProject.LibPath, Calc);
        var compilation = CSharpCompilation.Create(
            "Lib.Tests",
            [CSharpSyntaxTree.ParseText(Tests, Parse, "/tests/Helper.cs", cancellationToken: Token)],
            [.. project.Library.References, project.LibraryReference],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var ide = CSharpGeneratorDriver.Create(
            [new ClaimGenerator().AsSourceGenerator()],
            [additional],
            Parse,
            new DocProject.Options(additional),
            new GeneratorDriverOptions(IncrementalGeneratorOutputKind.Implementation));

        var run = ide.RunGenerators(compilation, Token).GetRunResult().Results.Single();

        Assert.Empty(run.GeneratedSources);
        Assert.Empty(run.Diagnostics);
    }

    /// <summary>
    /// The same two claims, forwarded in the library's source or written in a <c>.claims</c> file against the compiled
    /// library, cost a keystroke the same budget.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_keystroke_in_the_test_project_allocates_within_its_budget(bool claimsFile)
    {
        var (driver, compilation) = Warm(claimsFile);
        var tree = compilation.SyntaxTrees.Single();
        var edits = Enumerable.Range(0, 4).Select(n => compilation.ReplaceSyntaxTree(tree, Edit(tree, "=> 1;", $"=> {n + 2};"))).ToList();
        _ = driver.RunGenerators(edits[0], Token);

        var least = long.MaxValue;
        foreach (var edited in edits.Skip(1))
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var run = driver.RunGenerators(edited, Token).GetRunResult();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            _ = Assert.Single(run.Results.Single().GeneratedSources);
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"a keystroke allocates {least:N0} bytes");
        Assert.True(least <= KeystrokeBudget, $"a keystroke allocated {least:N0} bytes; its budget is {KeystrokeBudget:N0}");
    }

    private static readonly CSharpParseOptions Parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    /// <summary>A driver, without step tracking as the IDE runs it, that has seen the test project once.</summary>
    private static (GeneratorDriver Driver, Compilation Compilation) Warm(bool claimsFile = false)
    {
        var project = DocProject.Of(Calc);
        var additional = claimsFile
            ? new DocProject.Text(DocProject.ClaimsPath, ClaimsFile)
            : new DocProject.Text(DocProject.LibPath, Calc);
        var compilation = CSharpCompilation.Create(
            "Lib.Tests",
            [CSharpSyntaxTree.ParseText(Tests, Parse, "/tests/Helper.cs", cancellationToken: Token)],
            [.. project.Library.References, project.LibraryReference],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var options = claimsFile ? new DocProject.Options(Proofmark.Generator.DocClaims.ClaimsFile.Metadata, additional) : new DocProject.Options(additional);
        var driver = CSharpGeneratorDriver.Create([new ClaimGenerator().AsSourceGenerator()], [additional], Parse, options)
            .RunGenerators(compilation, Token);
        _ = Assert.Single(driver.GetRunResult().Results.Single().GeneratedSources);
        return (driver, compilation);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (GeneratorDriver Driver, WeakReference Replaced) RunThenEdit()
    {
        var (driver, compilation) = Warm();
        var tree = compilation.SyntaxTrees.Single();
        return (driver.RunGenerators(compilation.ReplaceSyntaxTree(tree, Edit(tree, "=> 1;", "=> 2;")), Token), new WeakReference(compilation));
    }

    private static SyntaxTree Edit(SyntaxTree tree, string find, string replace)
    {
        var text = tree.GetText(Token);
        var at = text.ToString().IndexOf(find, StringComparison.Ordinal);
        return tree.WithChangedText(text.WithChanges(new TextChange(new TextSpan(at, find.Length), replace)));
    }
}

/// <summary>
/// Classes that measure allocation run alone, after the parallel suites: Roslyn pools objects across threads, so a
/// suite running beside a measurement drains the pools and the measured thread allocates what it would have reused.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Alone
{
    public const string Name = "Measured alone";
}
