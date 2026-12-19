using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Tests.Binding;
using Xunit;
namespace Proofmark.Oracle.Tests;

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
            Assert.Contains($"\"{suite}\" -- Verify() --> true", claims, StringComparison.Ordinal);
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
