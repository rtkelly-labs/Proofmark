using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Proofmark.Generator.Binding;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Model;
using Xunit;

namespace Proofmark.Generator.Tests.Parity;

/// <summary>
/// Parity, corpus half: Resultful's 1169 rewritten claim lines (resultful.claims) bound to Resultful's real members,
/// emitted, compiled and run, and counted rung by rung, every line that stops short listed with its reason. Resultful's
/// source at the parity commit is vendored as text (Parity/Resultful, MIT) and compiled here; Resultful is never
/// changed. Its factories are registered as a consumer would: <c>Option</c> and <c>Result</c>, plus three tags. The
/// claims sit at their lines of resultful.claims, so every diagnostic and failure points there. The pinned count is
/// resultful.corpus.txt; <c>PROOFMARK_UPDATE_PARITY=1</c> rewrites it.
/// </summary>
public sealed class ParityCorpus
{
    private const string Arrow = " --> ";

    internal const string Registration = ResultfulWorkload.Registration;

    internal static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Parity");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>One run of the corpus: its members, the binder's diagnostics, each test's outcome by line, and the compiled output.</summary>
    internal sealed record CorpusRun(List<DocMember> Members, IReadOnlyList<ClaimDiagnostic> Diagnostics, Dictionary<int, Exception?> Ran, Compilation Output);

    /// <summary>
    /// Binds, compiles and runs resultful.claims against Resultful, each line first passed through
    /// <paramref name="rewrite"/> (its number and text), with <paramref name="registration"/> as the test project's source.
    /// </summary>
    internal static async Task<CorpusRun> RunCorpus(Func<int, string, string>? rewrite = null, string registration = Registration)
    {
        var (resultful, image) = Resultful();
        var members = Members(rewrite);
        var compilation = CSharpCompilation.Create(
            "Resultful.Claims",
            [CSharpSyntaxTree.ParseText(registration, Parse, "/corpus/Registration.cs", cancellationToken: Token)],
            [.. Platform(), resultful],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var bound = ClaimBinder.Bind(compilation, members, [], [], false, Token);
        var output = compilation.AddSyntaxTrees(bound.Tests.Select(t => CSharpSyntaxTree.ParseText(t.Source, Parse, t.Hint, Encoding.UTF8, Token)));
        return new CorpusRun(members, bound.Diagnostics, await Run(output, image), output);
    }

    [Fact]
    public async Task Resultfuls_claims_are_counted_bound_compiled_and_run()
    {
        var (members, diagnostics, ran, output) = await RunCorpus();
        var lines = Arrowed();
        var why = new Dictionary<int, string>();
        foreach (var diagnostic in diagnostics.Where(d => lines.ContainsKey(d.Spot.Line)))
        {
            why.TryAdd(diagnostic.Spot.Line, $"{diagnostic.Id} {diagnostic.Message}");
        }

        var legends = members.Where(m => m.Kind == DocMemberKind.Type).SelectMany(m => m.Blocks.SelectMany(b => b.Lines)).Select(l => l.Spot.Line).ToHashSet();
        // CEL's own refusals (PM02xx, the Checker's) are found in binding, as PM052x and PM053x are: the line parsed.
        static bool Binding(string id) => id.StartsWith("PM052", StringComparison.Ordinal) || id.StartsWith("PM053", StringComparison.Ordinal) || id.StartsWith("PM02", StringComparison.Ordinal);
        var parseCodes = diagnostics.Where(d => !Binding(d.Id)).Select(d => d.Spot.Line).ToHashSet();
        var unbound = diagnostics.Where(d => d.Id is not (ClaimDiagnostics.DoesNotBind or ClaimDiagnostics.UnfixedType or ClaimDiagnostics.Unpinned) && Binding(d.Id)).Select(d => d.Spot.Line).ToHashSet();
        var uncompiled = diagnostics.Where(d => d.Id is ClaimDiagnostics.DoesNotBind or ClaimDiagnostics.UnfixedType or ClaimDiagnostics.Unpinned).Select(d => d.Spot.Line).ToHashSet();
        var passing = ran.Where(r => r.Value is null).Select(r => r.Key).ToHashSet();
        foreach (var (line, thrown) in ran.Where(r => r.Value is not null))
        {
            why[line] = thrown is Proofmark.Testing.ClaimFailedException failed ? failed.Message : $"PM0501 threw outside the claim check: {thrown!.GetType().Name}: {thrown.Message}";
        }

        var parsed = lines.Count - lines.Keys.Count(parseCodes.Contains);
        var claimLines = lines.Keys.Where(l => !parseCodes.Contains(l) && !legends.Contains(l)).ToList();
        var text = new StringBuilder()
            .Append("# Resultful's rewritten claim lines bound to Resultful at 6d71010, compiled and run (ParityCorpus; do not edit).\n\n")
            .Append(Row("claim lines", lines.Count))
            .Append(Row("… parsed", parsed))
            .Append(Row("… on a type (a legend, not run)", lines.Keys.Count(l => legends.Contains(l) && !parseCodes.Contains(l))))
            .Append(Row("… bound", claimLines.Count(l => !unbound.Contains(l))))
            .Append(Row("… compiled", claimLines.Count(l => !unbound.Contains(l) && !uncompiled.Contains(l))))
            .Append(Row("… ran", ran.Count))
            .Append(Row("… passing", passing.Count));
        foreach (var group in lines.Where(l => why.ContainsKey(l.Key)).GroupBy(l => Category(why[l.Key])).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
        {
            _ = text.Append('\n').Append("## ").Append(group.Key).Append(" (").Append(group.Count()).Append(")\n");
            foreach (var (line, claim) in group)
            {
                _ = text.Append(line).Append(": ").Append(claim).Append("\n    ").Append(Shorten(why[line])).Append('\n');
            }
        }

        Assert.Equal(1169, lines.Count);
        Assert.True(passing.Count > 0, "no Resultful claim passes");
        ParityFiles.Pinned("resultful.corpus.txt", text.ToString());

        // A claim that compiles calls the member it documents, never another overload of the name, so a pass is the
        // member's; one C# binds elsewhere whatever the call writes is PM0531 (Fail<string>(…) binds
        // Fail<T>(params string[]) over the documented Fail<TError>(params TError[]), at line 514).
        Assert.Empty(Misbound(output));
    }

    /// <summary>
    /// Each generated claim whose checked call binds a member other than the one its Member trait names, as
    /// "line calls bound, not documented": the oracle that a claim runs the member it documents.
    /// </summary>
    private static List<string> Misbound(Compilation output)
    {
        var misbound = new List<string>();
        foreach (var tree in output.SyntaxTrees.Where(tree => tree.FilePath.EndsWith(".g.cs", StringComparison.Ordinal)))
        {
            var model = output.GetSemanticModel(tree);
            foreach (var test in tree.GetRoot(Token).DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var documented = test.AttributeLists.SelectMany(list => list.Attributes)
                    .Where(attribute => attribute.Name.ToString().EndsWith("Trait", StringComparison.Ordinal))
                    .Select(attribute => attribute.ArgumentList!.Arguments)
                    .Where(arguments => arguments[0].ToString() == "\"Member\"")
                    .Select(arguments => ((LiteralExpressionSyntax)arguments[1].Expression).Token.ValueText)
                    .FirstOrDefault();
                var check = test.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(call => call.Expression is MemberAccessExpressionSyntax { Expression: var on } && on.ToString() == "global::Proofmark.Testing.ClaimCheck");
                var lambda = check?.ArgumentList.Arguments.Select(argument => argument.Expression).OfType<LambdaExpressionSyntax>().FirstOrDefault();
                if (documented is null || lambda?.ExpressionBody is not { } body)
                {
                    continue;
                }

                var called = Called(model, body);
                var id = called is null ? "nothing" : DocumentationCommentId.CreateDeclarationId(called)!;
                if (id != documented && !id.StartsWith(documented + "~", StringComparison.Ordinal))
                {
                    misbound.Add($"{check!.GetLocation().GetMappedLineSpan().StartLinePosition.Line + 1} calls {id.Split('~')[0]}, not {documented}");
                }
            }
        }

        return misbound;
    }

    /// <summary>
    /// The member a claim's call binds: a conversion operator for a cast the claim's call is written as, else the
    /// method or property the call is, through casts, parentheses and await; an extension method as declared.
    /// </summary>
    private static ISymbol? Called(SemanticModel model, ExpressionSyntax body)
    {
        while (body is ParenthesizedExpressionSyntax or CastExpressionSyntax or AwaitExpressionSyntax)
        {
            if (body is CastExpressionSyntax cast && model.GetSymbolInfo(cast, Token).Symbol is IMethodSymbol { MethodKind: MethodKind.Conversion } conversion)
            {
                return conversion.OriginalDefinition;
            }

            body = body switch
            {
                ParenthesizedExpressionSyntax parenthesized => parenthesized.Expression,
                CastExpressionSyntax inner => inner.Expression,
                _ => ((AwaitExpressionSyntax)body).Expression,
            };
        }

        var symbol = model.GetSymbolInfo(body, Token).Symbol;
        return symbol is IMethodSymbol method ? (method.ReducedFrom ?? method).OriginalDefinition : symbol?.OriginalDefinition;
    }

    private static readonly CSharpParseOptions Parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    /// <summary>Resultful at the parity commit, compiled from the vendored source, as a reference and as an image.</summary>
    internal static (MetadataReference Reference, byte[] Image) Resultful()
    {
        var trees = Directory.GetFiles(Path.Combine(Folder, "Resultful"), "*.cs.txt").Order(StringComparer.Ordinal)
            .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), Parse.WithPreprocessorSymbols("NET", "NET10_0_OR_GREATER", "NETCOREAPP"), path, Encoding.UTF8, Token));
        // Resultful builds with the SDK's implicit usings.
        var usings = CSharpSyntaxTree.ParseText(
            "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; global using System.Threading; global using System.Threading.Tasks;",
            Parse,
            "/corpus/Usings.cs",
            cancellationToken: Token);
        var library = CSharpCompilation.Create("Resultful", trees.Append(usings), Platform(), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var image = new MemoryStream();
        var emitted = library.Emit(image, cancellationToken: Token);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(10)));
        return (MetadataReference.CreateFromImage(image.ToArray()), image.ToArray());
    }

    internal static ImmutableArray<MetadataReference> Platform() =>
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard.dll" or "mscorlib.dll"))
            .Select(path => MetadataReference.CreateFromFile(path)),
        MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory, "OneOf.dll")),
        MetadataReference.CreateFromFile(typeof(Xunit.FactAttribute).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Xunit.TheoryDataRow).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Proofmark.Testing.ClaimCheck).Assembly.Location),
    ];

    /// <summary>
    /// Each member of resultful.claims, its lines at their own lines of the file, read as a forwarded .claims file is,
    /// each claim line first passed through <paramref name="rewrite"/> (its number and text). The corpus transcribes
    /// Resultful's doc comments, where a note such as (plusFunc runs only when both have a value) is legal prose; a
    /// .claims file reports each as PM0530, and the corpus, which counts only claims, leaves them out.
    /// </summary>
    private static List<DocMember> Members(Func<int, string, string>? rewrite)
    {
        var path = Path.Combine(Folder, "resultful.claims");
        var text = File.ReadAllLines(path).Select((line, i) =>
            rewrite is not null && line.StartsWith("    ", StringComparison.Ordinal) ? "    " + rewrite(i + 1, line[4..]) : line);
        var read = ClaimsFile.Read(path, Microsoft.CodeAnalysis.Text.SourceText.From(string.Join("\n", text) + "\n"), Token);
        Assert.All(read.Problems, static problem => Assert.Equal(ClaimsFileProblemKind.NotAClaim, problem.Kind));
        return [.. read.Members];
    }

    /// <summary>The claim lines of resultful.claims, by line number.</summary>
    internal static Dictionary<int, string> Arrowed() =>
        File.ReadAllLines(Path.Combine(Folder, "resultful.claims"))
            .Select((text, i) => (Text: text, Line: i + 1))
            .Where(l => l.Text.StartsWith("    ", StringComparison.Ordinal) && l.Text.Contains(Arrow, StringComparison.Ordinal))
            .ToDictionary(l => l.Line, l => l.Text.Trim());

    /// <summary>Runs every generated test; each line's outcome: null when it passed, or what it threw.</summary>
    private static async Task<Dictionary<int, Exception?>> Run(Compilation output, byte[] resultful)
    {
        using var tests = new MemoryStream();
        var emitted = output.Emit(tests, cancellationToken: Token);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(10)));
        var context = new AssemblyLoadContext("corpus", isCollectible: true);
        try
        {
            _ = context.LoadFromStream(new MemoryStream(resultful));
            var assembly = context.LoadFromStream(new MemoryStream(tests.ToArray()));
            var outcomes = new Dictionary<int, Exception?>();
            foreach (var type in assembly.GetTypes().Where(t => t.Namespace == ClaimBinder.Namespace))
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    var thrown = await Record.ExceptionAsync(() => (Task)method.Invoke(Activator.CreateInstance(type), null)!);
                    outcomes[int.Parse(method.Name["Line_".Length..], System.Globalization.CultureInfo.InvariantCulture)] =
                        thrown is TargetInvocationException { InnerException: { } inner } ? inner : thrown;
                }
            }

            return outcomes;
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>A reason's category: its code and the kind of reason, with the claim, names and values left out.</summary>
    internal static string Category(string reason)
    {
        var code = reason.Split(' ')[0];
        var rest = reason[(code.Length + 1)..];
        var against = rest.IndexOf(" does not compile against ", StringComparison.Ordinal);
        var detail = code switch
        {
            "PM0524" when against >= 0 && rest.IndexOf(": ", against, StringComparison.Ordinal) is var at and >= 0 => rest[(at + 2)..],
            "PM0501" when rest.Contains("does not hold: it threw nothing", StringComparison.Ordinal) => "it threw nothing",
            "PM0501" when rest.Contains("does not hold: it threw ", StringComparison.Ordinal) => "it threw " + rest.Split(["does not hold: it threw "], StringSplitOptions.None)[1].Split(':')[0],
            "PM0501" => "it gave a different value",
            _ => rest,
        };
        var named = System.Text.RegularExpressions.Regex.Replace(detail, "'[^']*'", "'…'");
        return code + " " + (named.Length > 100 ? named[..100] + "…" : named);
    }

    private static string Shorten(string message) => message.Length > 240 ? message[..240] + "…" : message;

    private static string Row(string name, int count) => $"{name,-40}{count,6}\n";
}
