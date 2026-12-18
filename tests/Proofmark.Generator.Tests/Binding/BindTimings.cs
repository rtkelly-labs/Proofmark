using System.Text.RegularExpressions;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Under ProofmarkTimings=true each claim reports how long it took to bind, and each member how long its claims took,
/// as info PM0539 at the claim's line and the member's, in a fixed form a profiler reads. Without it nothing is reported.
/// </summary>
public sealed partial class BindTimings
{
    private const string Library = """
        namespace Lib;

        public static class Calc
        {
            /// <summary>Add.</summary>
            /// <code>
            /// 1, 2 -- Add() --> 3
            /// 2, 2 -- Add() --> 4
            /// </code>
            public static int Add(int x, int y) => x + y;
        }
        """;

    [Theory]
    [InlineData("true")]
    [InlineData("True")]
    public void Each_claim_and_member_reports_how_long_it_took_to_bind(string value)
    {
        var generated = DocProject.Of(Library).With("ProofmarkTimings", value).Generate();

        Assert.Equal(
            [
                "PM0539 /lib/Lib.cs(7,9): bound in N µs (measured when last bound)",
                "PM0539 /lib/Lib.cs(8,9): bound in N µs (measured when last bound)",
                "PM0539 /lib/Lib.cs(10,5): claims bound in N µs (measured when last bound)",
            ],
            generated.Diagnostics.Select(diagnostic => Number().Replace(diagnostic, "in N µs")));
        Assert.All(generated.Run.Diagnostics, diagnostic => Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Info, diagnostic.Severity));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public void Without_ProofmarkTimings_nothing_is_reported(string? value)
    {
        var project = DocProject.Of(Library);
        var generated = (value is null ? project : project.With("ProofmarkTimings", value)).Generate();

        Assert.Empty(generated.Diagnostics);
    }

    [GeneratedRegex(@"in \d+ µs")]
    private static partial Regex Number();
}
