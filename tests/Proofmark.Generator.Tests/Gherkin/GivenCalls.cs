using Proofmark.Testing;
using Proofmark.Testing.Gherkin;
using Xunit;

namespace Proofmark.Generator.Tests.Gherkin;

/// <summary>A <c>Given</c> prior call that does not give what it claims fails as setup, naming that <c>Given</c>.</summary>
public sealed class GivenCalls
{
    private const string Given = "createPet(NewPet(name: \"Rex\")) ──▶ Created";

    private enum Answer
    {
        Conflict,
    }

    [Fact]
    public void A_failed_setup_names_the_given_and_what_it_gave()
    {
        var failure = Assert.Throws<ClaimFailedException>(() => ScenarioVerdict.SetupGave(Given, Answer.Conflict));

        Assert.Equal("PM0701 setup failed: Given createPet(NewPet(name: \"Rex\")) ──▶ Created gave Conflict", failure.Message);
        Assert.Equal("PM0701", failure.Code);
    }

    [Fact]
    public void A_long_value_is_cut_by_claim_notation() =>
        Assert.Equal(
            "PM0701 setup failed: Given load() ──▶ Ok() gave \"" + new string('x', 60) + "\"… (100 characters)",
            Assert.Throws<ClaimFailedException>(() => ScenarioVerdict.SetupGave("load() ──▶ Ok()", new string('x', 100))).Message);

    [Fact]
    public void A_setup_that_threw_says_what_it_threw()
    {
        var thrown = new InvalidOperationException("store is closed");

        var failure = Assert.Throws<ClaimFailedException>(() => ScenarioVerdict.SetupThrew(Given, thrown));

        Assert.Equal("PM0701 setup failed: Given createPet(NewPet(name: \"Rex\")) ──▶ Created threw InvalidOperationException: store is closed", failure.Message);
        Assert.Same(thrown, failure.InnerException);
        Assert.Equal("thrown", Assert.Throws<ArgumentNullException>(() => ScenarioVerdict.SetupThrew(Given, null!)).ParamName);
    }
}
