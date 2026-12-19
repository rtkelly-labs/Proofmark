using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests.Model;

/// <summary>
/// Records only Proofmark's parsers build have internal constructors; the claim model, which a host or plugin builds,
/// keeps public ones (Decision Log, 2026-12-16).
/// </summary>
public sealed class PublicSurface
{
    [Fact]
    public void What_only_a_parser_builds_has_no_public_constructor_and_what_a_host_builds_does()
    {
        static int Public(Type type) => type.GetConstructors().Count(static c => c.GetParameters().Length > 0);
        Type[] parsed =
        [
            typeof(GherkinParseResult), typeof(ScenarioParseResult), typeof(ClaimLineResult), typeof(ClaimBlockResult), typeof(ClaimProse),
            typeof(GherkinDocument), typeof(Comment), typeof(Feature), typeof(Rule), typeof(Background), typeof(Scenario),
            typeof(Examples), typeof(Step), typeof(DataTable), typeof(TableRow), typeof(TableCell), typeof(DocString),
        ];
        Type[] built =
        [
            typeof(Claim), typeof(ClaimOrigin), typeof(ClaimText), typeof(ClaimWhen), typeof(ClaimInput), typeof(ClaimExamples),
            typeof(GivenCondition), typeof(GivenPriorCall), typeof(ThenValue), typeof(ThenThrows), typeof(ThenRuns),
            typeof(NotCalledNote), typeof(ProseNote), typeof(ClaimDefinition), typeof(Tag),
        ];

        Assert.All(parsed, static t => Assert.Equal(0, Public(t)));
        Assert.All(built, static t => Assert.NotEqual(0, Public(t)));
    }
}
