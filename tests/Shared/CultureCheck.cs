using System.Globalization;
using Xunit;

namespace Proofmark.TestSupport;

/// <summary>
/// The culture reruns (eng/build.cs, target Cultures) run each suite again under xUnit's --culture and name the culture in
/// PROOFMARK_TEST_CULTURE. This checks that the culture really took effect, so a run labelled tr-TR can't silently use
/// the machine's own culture. Linked into every suite by tests/Directory.Build.props.
/// </summary>
public sealed class CultureCheck
{
    [Fact]
    public void The_run_uses_the_culture_it_asked_for()
    {
        var requested = Environment.GetEnvironmentVariable("PROOFMARK_TEST_CULTURE");
        if (string.IsNullOrEmpty(requested))
        {
            return; // the machine's own culture: nothing was asked for
        }

        var expected = requested == "invariant" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(requested);
        Assert.Equal(expected.Name, CultureInfo.CurrentCulture.Name);
        Assert.Equal(expected.Name, CultureInfo.CurrentUICulture.Name);
        if (requested == "tr-TR")
        {
            Assert.Equal("İ", "i".ToUpper(CultureInfo.CurrentCulture)); // ICU data is present, so tr-TR is the real culture
        }

        if (requested == "de-DE")
        {
            Assert.Equal("1,5", 1.5.ToString(CultureInfo.CurrentCulture)); // a comma decimal separator
        }
    }
}
