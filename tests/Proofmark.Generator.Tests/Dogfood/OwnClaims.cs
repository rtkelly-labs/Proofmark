using Xunit;

namespace Proofmark.Generator.Tests.Dogfood;

/// <summary>Proofmark.Cel's doc claims bind, compile and pass (Spec/Sweep/Dogfooding, L1).</summary>
public sealed class OwnClaims
{
    [Fact]
    public async Task Proofmark_Cel_s_doc_claims_bind_compile_and_pass()
    {
        var generated = OwnDocs.Generate(OwnDocs.CelSources());

        Assert.Equal([], generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.All(outcomes, o => Assert.True(o.Value is null, $"{o.Key}: {o.Value?.Message}"));
        Assert.Equal(
            ["Parser_Parse_Claims 3", "ValueOperations_Add_Claims 4", "ValueOperations_Subtract_Claims 1"],
            outcomes.Keys.GroupBy(static k => k[..k.IndexOf('.', StringComparison.Ordinal)]).Select(static g => $"{g.Key} {g.Count()}").Order(StringComparer.Ordinal));
    }
}
