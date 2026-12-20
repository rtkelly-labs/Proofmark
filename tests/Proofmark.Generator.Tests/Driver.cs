using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.DocClaims;

namespace Proofmark.Generator.Tests;

/// <summary>Runs <see cref="ClaimGenerator"/> in-process over C# source, with step tracking on.</summary>
internal static class Driver
{
    public static readonly CSharpParseOptions Parse = CSharpParseOptions.Default.WithDocumentationMode(DocumentationMode.Diagnose);

    public static CSharpCompilation Compile(params string[] sources) => Compile(Parse, sources);

    public static CSharpCompilation Compile(CSharpParseOptions options, params string[] sources) =>
        CSharpCompilation.Create(
            "Consumer",
            sources.Select((source, i) => CSharpSyntaxTree.ParseText(source, options, path: $"/src/File{i}.cs")),
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    public static GeneratorDriver Create(CSharpParseOptions? options = null) =>
        CSharpGeneratorDriver.Create(
            [new ClaimGenerator().AsSourceGenerator()],
            parseOptions: options ?? Parse,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    /// <summary>The bound members of one run over <paramref name="sources"/>.</summary>
    public static List<DocMember> Members(params string[] sources) => Members(Parse, sources);

    /// <summary>The bound members of one run over <paramref name="sources"/>, parsed with <paramref name="options"/>.</summary>
    public static List<DocMember> Members(CSharpParseOptions options, params string[] sources) =>
        Outputs(Create(options).RunGenerators(Compile(options, sources)), TrackingNames.ClaimMembers).Select(o => (DocMember)o.Value).ToList();

    /// <summary>
    /// What one tracked step produced on the driver's last run, and why. The driver catches what the generator throws
    /// and reports it as a diagnostic with no outputs, so a throw fails here instead of passing an empty-result test.
    /// </summary>
    public static List<(object Value, IncrementalStepRunReason Reason)> Outputs(GeneratorDriver driver, string step)
    {
        var result = driver.GetRunResult().Results.Single();
        if (result.Exception is { } thrown)
        {
            throw new InvalidOperationException("The generator threw, so the run has no outputs.", thrown);
        }

        return result.TrackedSteps.TryGetValue(step, out var runs) ? [.. runs.SelectMany(r => r.Outputs)] : [];
    }
}
