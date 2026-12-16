using Proofmark.Testing.Gherkin;
using Xunit;

namespace Proofmark.Generator.Tests.Gherkin;

/// <summary>A <c>Given</c> prior call that does not give what it claims fails as setup, naming that <c>Given</c>.</summary>
public sealed class GivenCalls
{
    [Fact]
    public void A_failed_setup_names_the_given_and_what_it_gave() =>
        Assert.Equal(
            "PM0701 setup failed: Given createPet(NewPet(name: \"Rex\")) ──▶ Created gave Conflict",
            GherkinMessages.SetupFailed("createPet(NewPet(name: \"Rex\")) ──▶ Created", "Conflict"));

    [Fact]
    public void A_long_value_is_cut_at_sixty_characters() =>
        Assert.Equal(
            "PM0701 setup failed: Given load() ──▶ Ok() gave Err(\"" + new string('x', 55) + "…",
            GherkinMessages.SetupFailed("load() ──▶ Ok()", "Err(\"" + new string('x', 100) + "\")"));
}
