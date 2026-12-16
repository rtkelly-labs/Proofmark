#:package Microsoft.CodeAnalysis.CSharp@4.14.0
#:package OneOf@3.0.271
#:property PublishAot=false

// Writes the raw Resultful parity snapshot: every line of every claim block in Resultful's XML docs at a pinned commit,
// keyed by the documented member's doc ID, as written. Resultful is read with `git show`; nothing in it is checked out
// or changed. The doc IDs come from Roslyn, as the compiler writes them in Resultful.xml.
//
//   dotnet run eng/parity/snapshot.cs -- <path to the Resultful repo> [commit]
//
// The parity suite (tests/Proofmark.Generator.Tests/Parity) applies the agreed rewrite to this file and pins the result
// in resultful.claims; PROOFMARK_UPDATE_PARITY=1 rewrites that file.
using System.Diagnostics;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

var repo = args.Length > 0 ? args[0] : throw new ArgumentException("usage: snapshot.cs <Resultful repo> [commit]");
const string Arrow = "──▶";
var commit = args.Length > 1 ? args[1] : "6d71010";
var output = Path.Combine(AppContext.GetData("EntryPointFileDirectoryPath") as string ?? ".", "../../tests/Proofmark.Generator.Tests/Parity");

string Git(params string[] arguments)
{
    var start = new ProcessStartInfo("git") { WorkingDirectory = repo, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
    foreach (var argument in arguments)
    {
        start.ArgumentList.Add(argument);
    }

    using var git = Process.Start(start)!;
    var text = git.StandardOutput.ReadToEnd();
    git.WaitForExit();
    return git.ExitCode == 0 ? text : throw new InvalidOperationException($"git {string.Join(" ", arguments)} failed");
}

var files = Git("ls-tree", "-r", "--name-only", commit, "src/Resultful").Split('\n').Where(f => f.EndsWith(".cs", StringComparison.Ordinal));
var parse = CSharpParseOptions.Default.WithDocumentationMode(DocumentationMode.Diagnose).WithPreprocessorSymbols("NETSTANDARD2_0");
var trees = files.Select(f => CSharpSyntaxTree.ParseText(Git("show", $"{commit}:{f}"), parse, path: f)).ToList();
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Append(typeof(OneOf.OneOf<,>).Assembly.Location)
    .Select(p => MetadataReference.CreateFromFile(p));
var compilation = CSharpCompilation.Create("Resultful", trees, references, new(OutputKind.DynamicallyLinkedLibrary));

var members = new List<(string DocId, List<string> Lines)>();

// A member that returns nothing (void, Task, ValueTask): the emulator read `await f(..)` on it as `f(..) runs`.
static bool ReturnsNothing(ISymbol symbol) => symbol is IMethodSymbol { ReturnsVoid: true }
    || symbol is IMethodSymbol { ReturnType: INamedTypeSymbol { Name: "Task" or "ValueTask", IsGenericType: false, ContainingNamespace: { } ns } } && ns.ToDisplayString() == "System.Threading.Tasks";

foreach (var tree in trees)
{
    var model = compilation.GetSemanticModel(tree);
    foreach (var node in tree.GetRoot().DescendantNodes().Where(n => n is Microsoft.CodeAnalysis.CSharp.Syntax.MemberDeclarationSyntax))
    {
        if (model.GetDeclaredSymbol(node) is not { } symbol || symbol.GetDocumentationCommentXml() is not { Length: > 0 } xml)
        {
            continue;
        }

        var lines = XElement.Parse(xml).Descendants("code")
            .Where(code => (string?)code.Attribute("lang") is null)
            .SelectMany(code => code.Value.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
            .ToList();
        if (lines.Any(l => l.Contains(Arrow, StringComparison.Ordinal)))
        {
            members.Add((symbol.GetDocumentationCommentId()! + (ReturnsNothing(symbol) ? " (returns nothing)" : ""), lines));
        }
    }
}

var claims = members.Sum(m => m.Lines.Count(l => l.Contains(Arrow, StringComparison.Ordinal)));
var text = new System.Text.StringBuilder()
    .Append($"# Resultful's claim blocks at {commit}, as written: a doc ID (marked when the member returns nothing), then its\n# block lines indented by four spaces.\n")
    .Append("# Written by eng/parity/snapshot.cs; do not edit.\n");
foreach (var (docId, lines) in members.OrderBy(m => m.DocId, StringComparer.Ordinal))
{
    text.Append(docId).Append('\n');
    foreach (var line in lines)
    {
        text.Append("    ").Append(line).Append('\n');
    }
}

var file = Path.GetFullPath(Path.Combine(output, "resultful.raw.claims"));
File.WriteAllText(file, text.ToString());
Console.Error.WriteLine($"{members.Count} members, {claims} claim lines, written to {file}");
return 0;
