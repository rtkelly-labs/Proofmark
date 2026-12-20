using CsCheck;
using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>Fuzzing for Source, positions and Diagnostic rendering: bounded windows, arbitrary text and host offsets.</summary>
public sealed class DiagnosticFuzz
{
    private static readonly Gen<string> Texts = Gen.Char.Array[0, 120].Select(static chars => new string(chars));

    [Fact]
    public void Random_sources_render_a_bounded_window_without_throwing()
        => Gen.Select(Texts, Gen.Int[-10, 130], Gen.Int[-10, 130], Gen.Int[-2, 5], Gen.Int[-2, 5]).Sample(
            static (text, start, end, line, column) =>
            {
                var source = new Source(text, line, column);
                var diagnostic = new Diagnostic("PM0101", "m", source, new Span(start, end));
                var lines = diagnostic.Render().Split('\n');
                Assert.Equal(3, lines.Length);
                Assert.InRange(lines[1].Length, 0, Diagnostic.EchoLimit);
                Assert.Equal(source.Locate(start), diagnostic.Position);
            },
            iter: 2000);

    [Fact]
    public void A_line_with_trailing_carriage_returns_is_trimmed_like_the_unbounded_line()
        => Assert.Equal(
            "error PM0101 at 1:2\na\n ^ m",
            new Diagnostic("PM0101", "m", new Source("a\r\r\nb"), new Span(1, 1)).Render());
}
