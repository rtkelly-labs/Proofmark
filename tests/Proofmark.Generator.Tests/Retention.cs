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

        public void Visit(object? value)
        {
            if (value is null || value.GetType() is { IsPrimitive: true } or { IsEnum: true })
            {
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
