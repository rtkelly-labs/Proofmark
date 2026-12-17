using System.Text.RegularExpressions;
using Proofmark.Generator.Tests.Dogfood;
using Xunit;

namespace Proofmark.Generator.Tests.Parity;

/// <summary>
/// docs/getting-started.md shows Resultful's registration as the example of tags and projections: it is the parity
/// registration, which the parity suite compiles and runs Resultful's claims with, so the page can't drift from code that works.
/// </summary>
public sealed partial class GettingStarted
{
    [Fact]
    public void The_page_s_registration_is_the_one_the_parity_suite_runs()
    {
        var page = File.ReadAllText(Path.Combine(OwnDocs.Root, "docs", "getting-started.md")).Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.Equal(ResultfulWorkload.Registration.Replace("\r\n", "\n", StringComparison.Ordinal), Block().Match(page).Groups[1].Value);
    }

    [GeneratedRegex(@"GettingStarted\.cs checks it\. -->\n```csharp\n(.*?)\n```", RegexOptions.Singleline)]
    private static partial Regex Block();
}
