using Xunit;

namespace Proofmark.Cel.Tests;

public sealed class PlaceholderTests
{
    [Fact]
    public void Placeholder()
    {
        Assert.Equal("Proofmark", ProofmarkInfo.Name);
    }
}
