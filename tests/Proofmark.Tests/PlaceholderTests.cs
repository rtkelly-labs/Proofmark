using Xunit;

namespace Proofmark.Tests;

public sealed class PlaceholderTests
{
    [Fact]
    public void Placeholder()
    {
        Assert.Equal("Proofmark", ProofmarkInfo.Name);
    }
}
