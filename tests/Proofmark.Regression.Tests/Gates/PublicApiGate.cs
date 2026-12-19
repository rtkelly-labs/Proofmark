using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Proofmark.Regression.Tests.Gates;

/// <summary>
/// Every public member of every src assembly is bound by some call site in a test suite, after Resultful's
/// PublicApiCoverageTests. The surface is read from the built assemblies and cross-checked, member by member name,
/// against each project's PublicAPI.Shipped.txt and PublicAPI.Unshipped.txt. Each suite's sources are compiled under
/// the suite's own assembly name, so InternalsVisibleTo applies and they bind as they do in the build; only symbols the
/// compiler bound count, so the gate proves a member is called somewhere, not that the call runs. Members the compiler
/// writes for a record (Equals, GetHashCode, ToString, Deconstruct, the clone method, == and !=) are left out: they
/// carry [CompilerGenerated], and the records' value equality is pinned where it matters (ValueEquality, SourceMaps).
/// </summary>
public sealed partial class PublicApiGate
{
    private static readonly string[] Assemblies = ["Proofmark.Cel", "Proofmark.Claims", "Proofmark.Hosting", "Proofmark.Testing", "Proofmark.Generator"];

    // In reference order so the scan can reuse each suite's compilation in the suites that reference it.
    private static readonly string[] Suites = ["Proofmark.Cel.Tests", "Proofmark.Claims.Tests", "Proofmark.Generator.Tests", "Proofmark.Hosting.Tests", "Proofmark.Regression.Tests"];

    private static readonly Lazy<IReadOnlyList<MetadataReference>> References = new(LoadReferences);

    [Fact]
    public void The_surface_read_from_the_assemblies_is_the_one_the_PublicAPI_files_list()
    {
        var compilation = Compile("Proofmark.Regression.Tests.Surface", []);
        foreach (var assembly in Assemblies)
        {
            var fromFiles = PublicApiNames(assembly);
            var fromAssembly = Surface(compilation, assembly, includeGenerated: true).Select(static s => Name(s)).ToHashSet(StringComparer.Ordinal);

            var differences = fromFiles.Except(fromAssembly).Select(static n => "only in the files: " + n).Concat(fromAssembly.Except(fromFiles).Select(static n => "only in the assembly: " + n)).Order(StringComparer.Ordinal).ToList();
            Assert.True(differences.Count == 0, string.Join("\n", differences));
        }
    }

    /// <summary>
    /// A ratchet: the members no test binds yet are listed in the snapshot, so a new unbound member fails here and binding
    /// one shrinks the list. ClaimGenerator.Initialize and IHost.Read are called by Roslyn and by HostCatalog, not by tests.
    /// </summary>
    [Fact]
    public Task Every_public_member_is_bound_by_a_test_or_listed_as_not_yet()
    {
        var surface = Surface(Compile("Proofmark.Regression.Tests.Surface", []), includeGenerated: false);
        var bound = new HashSet<string>(StringComparer.Ordinal);
        var failures = new List<string>();
        var compiled = new Dictionary<string, CSharpCompilation>(StringComparer.Ordinal);
        foreach (var suite in Suites)
        {
            try
            {
                bound.UnionWith(BoundBy(suite, compiled));
            }
            catch (Xunit.Sdk.XunitException e)
            {
                failures.Add(e.Message);
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));

        var unbound = surface.Select(static s => s.GetDocumentationCommentId()!).Where(id => !bound.Contains(id)).Order(StringComparer.Ordinal);
        return Verify(string.Join("\n", unbound)).UseDirectory("Snapshots").UseFileName("unbound-public-members");
    }

    /// <summary>
    /// A member counts as the compiler binds it: number.Kind and number.Equals bind IntValue's overrides, not Value's
    /// abstract members, and shape.Variable binds the interface member, not Shape's. Namespaces and types don't count.
    /// </summary>
    [Fact]
    public void A_member_counts_as_the_compiler_binds_it()
    {
        const string probe = """
            using Proofmark.Expressions;
            using Proofmark.Values;

            internal static class Probe
            {
                internal static object Run(IntValue number, IShape shape) => (number.Kind, number.Equals(Value.Null), shape.Variable("x"));
            }
            """;
        List<SyntaxTree> trees = [CSharpSyntaxTree.ParseText(probe, Options, cancellationToken: TestContext.Current.CancellationToken)];
        var bound = BoundBy(Compile("Proofmark.Regression.Tests", trees), trees);

        Assert.Equal(
            ["M:Proofmark.Expressions.IShape.Variable(System.String)", "M:Proofmark.Values.IntValue.Equals(Proofmark.Values.Value)",
             "P:Proofmark.Values.IntValue.Kind", "P:Proofmark.Values.Value.Null"],
            bound.Order(StringComparer.Ordinal));
    }

    /// <summary>The documentation IDs of the src members one suite's sources bind.</summary>
    private static HashSet<string> BoundBy(string suite, Dictionary<string, CSharpCompilation> compiled)
    {
        var project = XDocument.Load(Path.Combine(Repo.Root, "tests", suite, suite + ".csproj"));
        List<SyntaxTree> trees = [.. SuiteFiles(suite).Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), Options, path: f, cancellationToken: TestContext.Current.CancellationToken))];
        var compilation = Compile(suite, trees);

        // Mirror the SDK's assembly grants and aliased project references for the shared test oracle.
        foreach (var friend in project.Descendants("InternalsVisibleTo"))
        {
            var attribute = $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{friend.Attribute("Include")!.Value}\")]";
            compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(attribute, Options, cancellationToken: TestContext.Current.CancellationToken));
        }

        foreach (var reference in project.Descendants("ProjectReference"))
        {
            if (reference.Attribute("Aliases") is { } alias)
            {
                var name = Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value);
                compilation = compilation.AddReferences(compiled[name].ToMetadataReference(aliases: [alias.Value]));
            }
        }

        compiled.Add(suite, compilation);
        return BoundBy(compilation, trees);
    }

    /// <summary>The documentation IDs of the src members some sources bind, compiled under a suite's assembly name.</summary>
    private static HashSet<string> BoundBy(CSharpCompilation compilation, List<SyntaxTree> trees)
    {
        var errors = compilation.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(static d => d.Severity == DiagnosticSeverity.Error && !Tolerated(d))
            .Select(static d => d.ToString())
            .ToList();
        Assert.True(errors.Count == 0, $"{compilation.AssemblyName} doesn't compile for the scan:\n" + string.Join("\n", errors));

        var ours = compilation.References
            .Select(compilation.GetAssemblyOrModuleSymbol)
            .OfType<IAssemblySymbol>()
            .Where(static a => Assemblies.Contains(a.Name, StringComparer.Ordinal))
            .ToHashSet<IAssemblySymbol>(SymbolEqualityComparer.Default);
        var bound = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tree in trees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes())
            {
                var symbol = model.GetSymbolInfo(node, TestContext.Current.CancellationToken).Symbol;
                Record(symbol);
                if (node is ExpressionSyntax expression)
                {
                    Record(model.GetConversion(expression, TestContext.Current.CancellationToken).MethodSymbol);
                }
            }
        }

        return bound;

        void Record(ISymbol? symbol)
        {
            if (symbol is IMethodSymbol { AssociatedSymbol: IPropertySymbol or IEventSymbol } accessor)
            {
                symbol = accessor.AssociatedSymbol;
            }

            symbol = symbol is IMethodSymbol method ? (method.ReducedFrom ?? method).OriginalDefinition : symbol?.OriginalDefinition;
            if (symbol is null)
            {
                return;
            }

            Add(symbol);
        }

        void Add(ISymbol symbol)
        {
            if (symbol is IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol && symbol.ContainingAssembly is { } assembly && ours.Contains(assembly) && symbol.GetDocumentationCommentId() is { } id)
            {
                _ = bound.Add(id);
            }
        }
    }

    /// <summary>
    /// The errors the scan expects, and nothing else: [GeneratedRegex] partials need the regex generator, which the scan
    /// doesn't run; and CsCheck 5's .Array and .List are C# 14 extension members, which the Roslyn this repo pins (4.14 in
    /// paket.lock, the generator's floor) can't bind, with the argument errors that follow from them (CS1503, and CS8821 for a
    /// static lambda the failed overload resolution misreads). A member bound only inside such an expression shows as unbound,
    /// the safe side.
    /// </summary>
    private static bool Tolerated(Diagnostic d) =>
        d.Id == "CS8795"
        || (d.Id == "CS1061" && CsCheckMember().IsMatch(d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)))
        || (d.Id == "CS1503" && d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Contains("?)", StringComparison.Ordinal))
        || (d.Id == "CS8821" && OnCsCheckLine(d));

    private static bool OnCsCheckLine(Diagnostic d)
    {
        var line = d.Location.SourceTree!.GetText().Lines[d.Location.GetLineSpan().StartLinePosition.Line].ToString();
        return line.Contains(".Array[", StringComparison.Ordinal) || line.Contains(".List[", StringComparison.Ordinal);
    }

    /// <summary>The public members of the src assemblies: methods, constructors, operators, properties, fields, events.</summary>
    private static List<ISymbol> Surface(CSharpCompilation compilation, bool includeGenerated) =>
        [.. Assemblies.SelectMany(a => Surface(compilation, a, includeGenerated))];

    private static IEnumerable<ISymbol> Surface(CSharpCompilation compilation, string assembly, bool includeGenerated)
    {
        var symbol = compilation.References.Select(compilation.GetAssemblyOrModuleSymbol).OfType<IAssemblySymbol>().Single(a => a.Name == assembly);
        return Types(symbol.GlobalNamespace)
            .SelectMany(static t => t.GetMembers())
            .Where(static m => m.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)
            .Where(static m => m is not INamedTypeSymbol && m is not IMethodSymbol { AssociatedSymbol: not null })
            .Where(static m => m is not IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType.IsValueType: true, Parameters.Length: 0 } ctor
                || !Unlisted(ctor))
            .Where(m => includeGenerated || !m.GetAttributes().Any(static a => a.AttributeClass?.Name == "CompilerGeneratedAttribute"));
    }

    /// <summary>
    /// A value type's parameterless constructor, which the PublicAPI files list only for a struct with no other public
    /// constructor (as <c>Token.Token() -> void</c>); never for an enum.
    /// </summary>
    private static bool Unlisted(IMethodSymbol ctor) =>
        ctor.ContainingType.TypeKind == TypeKind.Enum
        || ctor.ContainingType.InstanceConstructors.Any(static c => c.Parameters.Length > 0 && c.DeclaredAccessibility == Accessibility.Public);

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceOrTypeSymbol container) =>
        container.GetMembers().SelectMany(static m => m switch
        {
            INamespaceSymbol ns => Types(ns),
            INamedTypeSymbol { DeclaredAccessibility: Accessibility.Public } type => Types(type).Prepend(type),
            _ => [],
        });

    /// <summary>A member as <c>Owner.Name</c>, the granularity both the files and the assemblies agree on.</summary>
    private static string Name(ISymbol symbol)
    {
        var owner = Generic().Replace(symbol.ContainingType.ToDisplayString(), "");
        var name = symbol switch
        {
            IMethodSymbol { MethodKind: MethodKind.Constructor } => ".ctor",
            IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } => "operator",
            IPropertySymbol { IsIndexer: true } => "this[]",
            _ => symbol.Name.Replace("<Clone>$", "Clone$", StringComparison.Ordinal),
        };
        return owner + "." + name;
    }

    /// <summary>Each member line of a project's PublicAPI files as <c>Owner.Name</c>; type lines are left out.</summary>
    private static HashSet<string> PublicApiNames(string assembly)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in new[] { "PublicAPI.Shipped.txt", "PublicAPI.Unshipped.txt" })
        {
            foreach (var raw in File.ReadAllLines(Path.Combine(Repo.Root, "src", assembly, file)))
            {
                var line = Modifiers().Replace(raw.Trim(), "");
                if (line.Length == 0 || line[0] == '#' || line.StartsWith("*REMOVED*", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!line.Contains(" -> ", StringComparison.Ordinal))
                {
                    continue; // a type
                }

                var lhs = line[..line.LastIndexOf(" -> ", StringComparison.Ordinal)];

                lhs = Accessor().Replace(lhs.Contains('(', StringComparison.Ordinal) ? lhs : Value().Replace(lhs, ""), "").Replace("<Clone>$", "Clone$", StringComparison.Ordinal);
                var op = lhs.IndexOf(".operator ", StringComparison.Ordinal) is var o and >= 0 ? o
                    : lhs.IndexOf(".implicit operator ", StringComparison.Ordinal) is var i and >= 0 ? i
                    : lhs.IndexOf(".explicit operator ", StringComparison.Ordinal);
                if (op >= 0)
                {
                    _ = names.Add(Generic().Replace(lhs[..op], "") + ".operator");
                    continue;
                }

                var head = lhs.IndexOf(".this[", StringComparison.Ordinal) is var x and >= 0 ? lhs[..x] + ".this[]" : Parameters().Replace(lhs, "");
                head = Generic().Replace(head, "");
                var dot = head.AsSpan().LastIndexOf('.');
                var (ownerName, member) = (head[..dot], head[(dot + 1)..]);
                _ = names.Add(ownerName + "." + (member == ownerName[(ownerName.AsSpan().LastIndexOf('.') + 1)..] ? ".ctor" : member));
            }
        }

        return names;
    }

    /// <summary>A suite's own sources, the tests/Shared files every suite links, and any file its project links in.</summary>
    private static IEnumerable<string> SuiteFiles(string suite)
    {
        var directory = Path.Combine(Repo.Root, "tests", suite);
        var project = File.ReadAllText(Path.Combine(directory, suite + ".csproj"));
        return Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(static f => !Repo.IsBuildOutput(f) && !f.Contains($"{Path.DirectorySeparatorChar}Cases{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Concat(Directory.GetFiles(Path.Combine(Repo.Root, "tests", "Shared"), "*.cs"))
            .Concat(LinkedFile().Matches(project).Select(m => Path.GetFullPath(Path.Combine(directory, m.Groups[1].Value))));
    }

    private static readonly CSharpParseOptions Options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private static CSharpCompilation Compile(string name, List<SyntaxTree> trees) =>
        CSharpCompilation.Create(
            name,
            trees.Append(CSharpSyntaxTree.ParseText(
                "global using global::System;\nglobal using global::System.Collections.Generic;\nglobal using global::System.IO;\n" +
                "global using global::System.Linq;\nglobal using global::System.Net.Http;\nglobal using global::System.Threading;\n" +
                "global using global::System.Threading.Tasks;\nglobal using global::Xunit;\nglobal using global::VerifyTests;\nglobal using global::VerifyXunit;\n",
                Options,
                path: "ImplicitUsings.g.cs")),
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    /// <summary>The framework, then every assembly beside this suite (the src assemblies, xUnit, CsCheck, Verify, Roslyn, and TextMateSharp for
    /// Generator.Tests' docs highlighting).</summary>
    private static List<MetadataReference> LoadReferences()
    {
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            _ = paths.TryAdd(Path.GetFileName(path), path);
        }

        foreach (var path in Directory.GetFiles(AppContext.BaseDirectory, "*.dll"))
        {
            _ = paths.TryAdd(Path.GetFileName(path), path);
        }

        return [.. paths.Values.Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p))];
    }

    [GeneratedRegex(@"^(?:~|static |override |const |abstract |virtual |readonly |sealed |new )+")]
    private static partial Regex Modifiers();

    [GeneratedRegex(@" = [^ ]+$")]
    private static partial Regex Value();

    [GeneratedRegex(@"\.(?:get|set|init|add|remove)$")]
    private static partial Regex Accessor();

    [GeneratedRegex(@"\(.*\)$")]
    private static partial Regex Parameters();

    [GeneratedRegex(@"<[^<>]*(?:<[^<>]*>[^<>]*)*>")]
    private static partial Regex Generic();

    [GeneratedRegex(@"^'Gen(?:<|[A-Z])\w*.*' does not contain a definition for '(?:Array|List)'")]
    private static partial Regex CsCheckMember();

    [GeneratedRegex("<Compile Include=\"([^\"]+)\"")]
    private static partial Regex LinkedFile();
}
