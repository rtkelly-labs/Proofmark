using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.Binding;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Model;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Claims about a library the test project does not own, named by documentation ID: a member no referenced assembly has
/// is PM0523 at its header.
/// </summary>
public sealed class ClaimsFiles
{
    private const string Path = "/tests/claims/lib.claims";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void A_member_no_referenced_assembly_has_is_PM0523_at_its_header_when_bound_directly()
    {
        var compilation = CSharpCompilation.Create("Lib.Tests", [], DocProject.Platform.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var header = new SourceSpot(Path, 2, 1);
        var line = new DocLine("2, 3 -- Ad() --> 5", "2, 3 -- Ad() --> 5", new SourceSpot(Path, 3, 5));
        var member = new DocMember("M:Lib.Calc.Ad(System.Int32,System.Int32)", DocMemberKind.Method, "Ad", header, EquatableArray.Of(new DocBlock(null, EquatableArray.Of(line))));

        var result = ClaimBinder.Bind(compilation, [member], [], [], Token);

        Assert.Equal(
            [new ClaimDiagnostic("PM0523", "M:Lib.Calc.Ad(System.Int32,System.Int32) is not in the assemblies this project references; reference the project it is documented in", header)],
            result.Diagnostics);
        Assert.Empty(result.Tests);
    }
}
