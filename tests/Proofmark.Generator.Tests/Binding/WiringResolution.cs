using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Expressions;
using Proofmark.Generator.Binding;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Model;
using Proofmark.Generator.Wiring;
using Proofmark.Scenarios;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A claim's unwired collaborators are faked from the wiring class's own parameter types, never from their text, so
/// a generic or nested interface is found (<see cref="WiredClaims"/>). A wiring class the test project doesn't hold
/// is PM0817 at the claim, not a crash.
/// </summary>
public sealed class WiringResolution
{
    [Fact]
    public void A_collaborator_whose_wiring_class_the_test_project_lacks_is_PM0817()
    {
        var compilation = CSharpCompilation.Create("Empty");
        var claim = ClaimParser.ParseBlock("_desk.Greet() --> 1", new Position(1, 1), TestContext.Current.CancellationToken).Claims[0];
        var wiring = new WiringModel(
            "DeskWiring",
            "global::Shop.Tests.DeskWiring",
            EquatableArray.From([new WiringMethod("Desk", "_desk", "global::Shop.IDesk", "IDesk", false, EquatableArray.From([new WiringParameter("_clock", "global::Shop.IClock", "IClock")]), null)]),
            EquatableArray<WiringDiagnostic>.Empty);
        var target = new DocTarget("global::Shop.IDesk", "Greet", DocMemberKind.Method, false, false, [], "Shop", "M:Shop.IDesk.Greet", "IDesk.Greet()");
        var diagnostics = new List<ClaimDiagnostic>();

        var setup = ClaimWiring.Compose(
            claim,
            ClaimWiring.Names(claim),
            wiring,
            compilation,
            new ClaimLowering(ClaimScope.Of(compilation), target, new Dictionary<string, ClaimText>()),
            new SourceSpot("/lib/Lib.cs", 7, 9),
            0,
            diagnostics,
            TestContext.Current.CancellationToken);

        Assert.Null(setup);
        Assert.Equal(
            [("PM0817", "DeskWiring takes _clock as Shop.IClock, which this test project can't find; build the wiring class in it")],
            diagnostics.Select(d => (d.Id, d.Message)));
        Assert.Equal("A collaborator's interface can't be found", ClaimDiagnostics.Descriptor("PM0817").Title.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
