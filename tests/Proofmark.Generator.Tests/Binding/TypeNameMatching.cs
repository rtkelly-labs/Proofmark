using Microsoft.CodeAnalysis;
using Proofmark.Claims.Headers;
using Proofmark.Generator.DocClaims;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>A type as a header's hole writes it matches a parameter's type by keyword, name, qualifier, type arguments, rank and nullability.</summary>
public sealed class TypeNameMatching
{
    [Theory]
    [InlineData("_", "Lib.Box", true)]
    [InlineData("int", "int", true)]
    [InlineData("int", "long", false)]
    [InlineData("System.Int32", "int", true)]
    [InlineData("Box", "Lib.Box", true)]
    [InlineData("Lib.Box", "Lib.Box", true)]
    [InlineData("Other.Box", "Lib.Box", false)]
    [InlineData("Root.Lib.Box", "Lib.Box", false)]
    [InlineData("A.B.Lib.Box", "Lib.Box", false)]
    [InlineData("dynamic", "dynamic", true)]
    [InlineData("Box?", "string", false)]
    [InlineData("Lib.Outer.Inner", "Lib.Outer.Inner", true)]
    [InlineData("Box", "Lib.Outer.Inner", false)]
    [InlineData("Outer.Mid.Deep", "Lib.Outer.Mid.Deep", true)]
    [InlineData("int?", "int[]", false)]
    [InlineData("int?", "T", false)]
    [InlineData("T", "T", true)]
    [InlineData("Lib.T", "T", false)]
    [InlineData("List[int]", "System.Collections.Generic.List<int>", true)]
    [InlineData("List[int]", "System.Collections.Generic.List<long>", false)]
    [InlineData("List", "System.Collections.Generic.List<int>", false)]
    [InlineData("Dictionary[string, _]", "System.Collections.Generic.Dictionary<string, int>", true)]
    [InlineData("int[]", "int[]", true)]
    [InlineData("int[,]", "int[]", false)]
    [InlineData("int[]", "int", false)]
    [InlineData("long[]", "int[]", false)]
    [InlineData("int[][]", "int[][]", true)]
    [InlineData("int?", "int?", true)]
    [InlineData("long?", "int?", false)]
    [InlineData("int?", "int", false)]
    [InlineData("string?", "string", true)]
    [InlineData("Box?", "Lib.Box", false)]
    public void A_type_name_matches_the_types_it_writes(string written, string declared, bool matches)
    {
        var compilation = DocProject.Compile([("Lib.cs", $$"""
            namespace Lib;
            public struct Box { }
            public static class Outer { public sealed class Inner { } public static class Mid { public sealed class Deep { } } }
            public static class Use { public static void M<T>({{declared}} value) { } }
            """)]);
        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error));
        var parameter = compilation.GetTypeByMetadataName("Lib.Use")!.GetMembers("M").OfType<IMethodSymbol>().Single().Parameters[0];
        var type = ClaimTypeName.Parse(written, out var error);

        Assert.Null(error);
        Assert.Equal(written, type!.ToString());
        Assert.Equal(matches, ClaimTypeNames.Matches(type, parameter.Type));
    }

    [Theory]
    [InlineData("", "a type is missing at the end")]
    [InlineData("[int]", "'[' at column 1 begins no type; write a type name or _")]
    [InlineData("Func[, int]", "',' at column 6 begins no type; write a type name or _")]
    [InlineData("System.", "a name is missing after '.' at column 7")]
    [InlineData("List[int", "']' is missing at column 9 to close the type arguments")]
    [InlineData("int)", "')' follows the type")]
    public void A_type_name_that_is_no_type_says_why(string written, string message)
    {
        Assert.Null(ClaimTypeName.Parse(written, out var error));
        Assert.Equal(message, error);
    }
}
