using Proofmark.Generator.Tests.Binding;
using Proofmark.Generator.Tests.Dogfood;
using Xunit;

namespace Proofmark.Generator.Tests.Docs;

/// <summary>
/// The generated tests that docs/15-generator.md shows: the generator's output for <c>examples/generator/Calc.cs.txt</c>
/// is exactly <c>Calc_Add_Claims.g.cs.txt</c>, so the page's excerpt of it is what the generator writes.
/// </summary>
public sealed class GeneratedTests
{
    private static string Example(string name) =>
        File.ReadAllText(Path.Combine(OwnDocs.Root, "tests/Proofmark.Generator.Tests/Docs/examples/generator", name)).ReplaceLineEndings("\n");

    [Fact]
    public void The_page_s_library_generates_the_page_s_tests()
    {
        var generated = DocProject.Of(Example("Calc.cs.txt")).Generate();

        var (name, text) = Assert.Single(generated.Sources);
        Assert.Equal("Proofmark.Claims.Calc_Add_Claims.g.cs", name);
        Assert.Equal(Example("Calc_Add_Claims.g.cs.txt"), text.ReplaceLineEndings("\n"));
    }
}
