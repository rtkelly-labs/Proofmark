using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Claims;
using Proofmark.Expressions;
using Proofmark.Generator;

namespace Proofmark.Fuzz;

/// <summary>
/// The claim generator over hostile claim text (docs/16-security.md, surface 1): the input is a doc-comment claim block,
/// its lines claims and definitions, on a static and an instance library member, read through <c>&lt;ProofmarkDocProject&gt;</c> as a pull request or a dependency would put it there.
/// The generator never throws; every file it adds parses cleanly; each test it writes is a public method whose body
/// is its timing, <c>using var proofmarkTiming = global::Proofmark.Testing.ClaimTiming.Start("key", line);</c>, then
/// <c>checked { await global::Proofmark.Testing.ClaimCheck.…(…); }</c> and nothing else; every name in it is one
/// the claim's parsed tree uses, the library declares, or Proofmark's helpers define, so no text of the claim becomes
/// a name it never wrote; and no compile error comes from generated code, because a claim that doesn't compile is a
/// PMxxxx, never a CSxxxx.
/// </summary>
internal static class GeneratorOracle
{
    private const string LibPath = "/lib/Lib.cs";

    private static readonly CSharpParseOptions Parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    // The attributes and row type the generated tests name, as stubs: the harness needs their shape, not xUnit.
    private const string XunitStubs = """
        namespace Xunit
        {
            public sealed class FactAttribute : System.Attribute { public string DisplayName { get; set; } }
            public sealed class TheoryAttribute : System.Attribute { public string DisplayName { get; set; } }
            [System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)]
            public sealed class TraitAttribute(string name, string value) : System.Attribute { }
            public sealed class MemberDataAttribute(string name) : System.Attribute { }
            public sealed class TheoryDataRow(params object[] values) { public string TestDisplayName { get; set; } }
        }
        """;

    private static readonly Lazy<ImmutableArray<MetadataReference>> Platform = new(static () =>
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(static path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard.dll" or "mscorlib.dll"))
            .Select(static path => MetadataReference.CreateFromFile(path)),
        MetadataReference.CreateFromFile(typeof(Proofmark.Testing.ClaimCheck).Assembly.Location),
    ]);

    public static void Check(string text)
    {
        // Each line of the input is a line of the doc comment: anything C# reads as a line break starts the next one.
        var line = string.Join("\n/// ", text.Split('\n', '\r', '\u0085', '\u2028', '\u2029'));
        var library = $$"""
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tags))]

            namespace Lib;

            public static class Tags
            {
                public static int One => 1;

                public static int Inc(int x) => x + 1;
            }

            public static class Calc
            {
                /// <summary>Adds.</summary>
                /// <code>
                /// {{line}}
                /// </code>
                public static int Add(int a, int b) => a + b;
            }

            // The same block on an instance member, so a claim written through its type reaches one: "Meter.Read(1) --> 1" seeds it.
            public sealed class Meter
            {
                /// <summary>Reads.</summary>
                /// <code>
                /// {{line}}
                /// </code>
                public int Read(int n) => n;
            }

            // The same block on a constructor, whose claims name its type: "Gauge(2).N --> 2" seeds it.
            public sealed class Gauge
            {
                /// <summary>Makes a gauge.</summary>
                /// <code>
                /// {{line}}
                /// </code>
                public Gauge(int n) => N = n;

                public int N { get; }
            }
            """;
        var compiled = CSharpCompilation.Create("Lib", [CSharpSyntaxTree.ParseText(library, Parse, LibPath)], Platform.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        if (!compiled.Emit(image).Success)
        {
            // The line itself broke the library (an unclosed tag, say): that is the library's compile error, not ours.
            return;
        }

        var tests = CSharpCompilation.Create(
            "Lib.Tests",
            [CSharpSyntaxTree.ParseText(XunitStubs, Parse, "/tests/Xunit.cs")],
            [.. Platform.Value, MetadataReference.CreateFromImage(image.ToArray())],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var forwarded = new Text(LibPath, library);
        var driver = CSharpGeneratorDriver.Create([new ClaimGenerator().AsSourceGenerator()], [forwarded], Parse, new Options(forwarded))
            .RunGeneratorsAndUpdateCompilation(tests, out var output, out _);
        var result = driver.GetRunResult().Results.Single();

        OracleException.Require(result.Exception is null, "the generator never throws", text, result.Exception?.ToString());
        foreach (var source in result.GeneratedSources)
        {
            var root = source.SyntaxTree.GetRoot();
            var parsed = string.Join("\n", source.SyntaxTree.GetDiagnostics().Select(static d => d.ToString()));
            OracleException.Require(parsed.Length == 0, "every generated file parses cleanly", text, $"{parsed}\n{source.SourceText}");
            var stray = Stray(root).Concat(Unwritten(root, Names(line))).ToList();
            OracleException.Require(stray.Count == 0, "a generated test is its timing, then checked { await ClaimCheck…; }, and nothing else", text, $"{string.Join("\n", stray)}\n{source.SourceText}");
        }

        var leaked = output.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true)
            .Select(static d => d.ToString())
            .ToList();
        OracleException.Require(leaked.Count == 0, "no compile error comes from generated code", text, string.Join("\n", leaked));
    }

    /// <summary>Every part of a generated file outside the one shape a doc-claim test has.</summary>
    private static IEnumerable<string> Stray(SyntaxNode root)
    {
        var unit = (CompilationUnitSyntax)root;
        foreach (var member in unit.Members)
        {
            if (member is not BaseNamespaceDeclarationSyntax { Name: var name } space || name.ToString() != "Proofmark.Claims")
            {
                yield return $"a top-level {member.Kind()}";
                continue;
            }

            foreach (var type in space.Members)
            {
                if (type is not ClassDeclarationSyntax @class)
                {
                    yield return $"a {type.Kind()} in the namespace";
                    continue;
                }

                foreach (var test in @class.Members)
                {
                    if (test is not MethodDeclarationSyntax { Body.Statements: [LocalDeclarationStatementSyntax timing, CheckedStatementSyntax { Block.Statements: [ExpressionStatementSyntax { Expression: AwaitExpressionSyntax { Expression: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax check } } }] }] }
                        || !Timing(timing)
                        || !check.Expression.ToString().Equals("global::Proofmark.Testing.ClaimCheck", StringComparison.Ordinal)
                            && !check.Expression.ToString().StartsWith("global::Proofmark.Testing.ClaimCheck.Of(", StringComparison.Ordinal))
                    {
                        yield return $"a member that is not one check: {test.ToString().Split('\n')[0]}";
                    }
                }
            }
        }
    }

    /// <summary>
    /// The test's timing, exactly <c>using var proofmarkTiming = global::Proofmark.Testing.ClaimTiming.Start("key", line);</c>:
    /// a string literal and a number, so no claim text reaches it as code.
    /// </summary>
    private static bool Timing(LocalDeclarationStatementSyntax timing) =>
        timing is { UsingKeyword.RawKind: (int)SyntaxKind.UsingKeyword, Declaration: { Type: IdentifierNameSyntax { IsVar: true }, Variables: [{ Identifier.ValueText: "proofmarkTiming", Initializer.Value: InvocationExpressionSyntax { Expression: var start, ArgumentList.Arguments: [{ Expression: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } }, { Expression: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NumericLiteralExpression } }] } }] } }
            && start.ToString().Equals("global::Proofmark.Testing.ClaimTiming.Start", StringComparison.Ordinal);

    // The names the generated code may use that no claim writes: the qualifiers of Proofmark's helpers and of LINQ, and
    // the library's own types and members.
    private static readonly HashSet<string> Helpers = new(StringComparer.Ordinal)
    {
        "global", "Proofmark", "Testing", "ClaimCheck", "ClaimTiming", "Start", "var", "Cel", "ClaimEquality", "System", "Linq", "Enumerable", "Array", "Empty", "Lib", "Calc", "Tags", "Add", "One", "Inc", "Meter", "Read", "Gauge", "N", "ClaimPattern", "Any", "Tag", "a",
    };

    /// <summary>
    /// Every name the block's parsed claims and definitions use: names, fields, functions, named arguments, lambda
    /// parameters. A definition is written in place where it is used, so its own name need not appear.
    /// </summary>
    private static HashSet<string> Names(string block)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var parsed = ClaimParser.ParseBlock(block.Replace("\n/// ", "\n", StringComparison.Ordinal), new Position(1, 1));
        var texts = parsed.Claims.SelectMany(static claim => claim.When.Inputs.SelectMany(static input => new[] { input.Name, input.Value })
            .Append(claim.When.Operation)
            .Concat(claim.Then.SelectMany(static outcome => outcome switch
            {
                ThenValue value => new ClaimText?[] { value.Text },
                ThenThrows throws => [throws.Exception],
                ThenRuns runs => [runs.Call],
                _ => [],
            })))
            .Concat(parsed.Lines.OfType<ClaimDefinition>().Select(static definition => definition.Value));
        foreach (var text in texts)
        {
            Walk(text?.Expression, names);
        }

        return names;
    }

    private static void Walk(Expr? expression, HashSet<string> names)
    {
        switch (expression)
        {
            case IdentifierExpr identifier:
                _ = names.Add(identifier.Name);
                break;
            case SelectExpr select:
                _ = names.Add(select.Field);
                Walk(select.Operand, names);
                break;
            case CallExpr call:
                _ = names.Add(call.Function);
                names.UnionWith(call.Names);
                Walk(call.Target, names);
                call.Arguments.ToList().ForEach(argument => Walk(argument, names));
                break;
            case ListExpr list:
                list.Elements.ToList().ForEach(element => Walk(element, names));
                break;
            case MapExpr map:
                map.Entries.ToList().ForEach(entry => { Walk(entry.Key, names); Walk(entry.Value, names); });
                break;
            case ComprehensionExpr comprehension:
                Walk(comprehension.Macro, names);
                break;
            case LambdaExpr lambda:
                names.UnionWith(lambda.Parameters);
                Walk(lambda.Body, names);
                break;
        }
    }

    /// <summary>Each name in a test's body that neither the claim nor Proofmark wrote: a member under Proofmark's helpers is Proofmark's.</summary>
    private static IEnumerable<string> Unwritten(SyntaxNode root, HashSet<string> claimed) =>
        root.DescendantNodes().OfType<MethodDeclarationSyntax>().SelectMany(static method => method.Body!.DescendantNodes().OfType<SimpleNameSyntax>())
            .Where(name => !Helpers.Contains(name.Identifier.ValueText) && !claimed.Contains(name.Identifier.ValueText)
                && !(name.Parent is MemberAccessExpressionSyntax access && access.Name == name
                    && access.Expression.ToString() is "global::Proofmark.Testing.ClaimCheck" or "global::Proofmark.Testing.Cel" or "global::Proofmark.Testing.ClaimEquality" or "global::System.Linq.Enumerable"
                        || name.Parent is MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Of" } } }))
            .Select(static name => $"a name the claim never wrote: {name.Identifier.ValueText} in {name.Parent}");

    private sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    // The metadata <ProofmarkDocProject> puts on a forwarded library file, which the generator reads.
    private sealed class Options(AdditionalText forwarded) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Values(false);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Values(false);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Values(textFile == forwarded);

        private sealed class Values(bool doc) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value)
            {
                value = "true";
                return doc && key == "build_metadata.AdditionalFiles.ProofmarkDocSource";
            }
        }
    }
}
