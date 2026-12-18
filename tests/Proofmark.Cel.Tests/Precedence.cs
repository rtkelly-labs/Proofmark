using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>Every operator pair nests as CEL nests it.</summary>
public sealed class Precedence
{
    [Theory]
    [InlineData("1 + 2 * 3", "(_+_ 1 (_*_ 2 3))")]
    [InlineData("1 * 2 + 3", "(_+_ (_*_ 1 2) 3)")]
    [InlineData("1 - 2 - 3", "(_-_ (_-_ 1 2) 3)")]
    [InlineData("8 / 4 / 2", "(_/_ (_/_ 8 4) 2)")]
    [InlineData("7 % 4 * 2", "(_*_ (_%_ 7 4) 2)")]
    [InlineData("(1 + 2) * 3", "(_*_ (_+_ 1 2) 3)")]
    [InlineData("a < b == c", "(_==_ (_<_ a b) c)")]
    [InlineData("a == b < c", "(_<_ (_==_ a b) c)")]
    [InlineData("a + 1 < b", "(_<_ (_+_ a 1) b)")]
    [InlineData("a in b == c", "(_==_ (@in a b) c)")]
    [InlineData("a + b in c", "(@in (_+_ a b) c)")]
    [InlineData("a && b || c", "(_||_ (_&&_ a b) c)")]
    [InlineData("a || b && c", "(_||_ a (_&&_ b c))")]
    [InlineData("a || b || c", "(_||_ (_||_ a b) c)")]
    [InlineData("a == b && c != d", "(_&&_ (_==_ a b) (_!=_ c d))")]
    [InlineData("a ? b : c ? d : e", "(_?_:_ a b (_?_:_ c d e))")]
    [InlineData("a || b ? c : d", "(_?_:_ (_||_ a b) c d)")]
    [InlineData("a ? b || c : d", "(_?_:_ a (_||_ b c) d)")]
    [InlineData("!a && b", "(_&&_ (!_ a) b)")]
    [InlineData("!!a", "(!_ (!_ a))")]
    [InlineData("-a * b", "(_*_ (-_ a) b)")]
    [InlineData("--a", "(-_ (-_ a))")]
    [InlineData("-a.b", "(-_ (. a b))")]
    [InlineData("!a.b()", "(!_ (a.b))")]
    [InlineData("-5", "-5")]
    [InlineData("-5.0", "-5.0")]
    [InlineData("--5", "(-_ -5)")]
    [InlineData("-(5)", "(-_ 5)")]
    [InlineData("-5u", "(-_ 5u)")]
    [InlineData("-5.abs()", "(-_ (5.abs))")]
    [InlineData("-9223372036854775808", "-9223372036854775808")]
    [InlineData("a[0].b", "(. (_[_] a 0) b)")]
    [InlineData("a.b[0]", "(_[_] (. a b) 0)")]
    [InlineData("1 - -1", "(_-_ 1 -1)")]
    public void Nests(string expression, string tree) => Assert.Equal(tree, Scenario.Tree(expression));
}
