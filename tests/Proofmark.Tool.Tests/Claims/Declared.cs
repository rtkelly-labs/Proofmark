using Proofmark.Tool.Running;
using Xunit;

namespace Proofmark.Tool.Tests.Claims;

/// <summary>The parameter types a declaration lists, in each language's way of writing one.</summary>
public sealed class Declared
{
    [Theory]
    // Java and C++: the type, then the name, which C++ may leave out.
    [InlineData("static String of(long x) {", "long x/long")]
    [InlineData("static String of(final long x, String... rest)", "final long x/final long; String... rest/String...")]
    [InlineData("static String of(Map<String, List<Integer>> x)", "Map<String, List<Integer>> x/Map<String, List<Integer>>")]
    [InlineData("int of(const std::string& text, int by = f(1, 2));", "const std::string& text/const std::string&; int by/int")]
    [InlineData("int of(unsigned long);", "unsigned long")]
    [InlineData("int of(unsigned long size)", "unsigned long size/unsigned long")]
    [InlineData("int of(std::int64_t)", "std::int64_t")]
    [InlineData("int of(const char*)", "const char*")]
    [InlineData("int of(void)", "")]
    [InlineData("int of()", "")]
    [InlineData("int of(Shop this, int x)", "int x/int")]
    // TypeScript and Python: the name, then the type.
    [InlineData("function of<T extends string>(x: T, f?: (a: number) => string): string;", "T; (a: number) => string")]
    [InlineData("function of(this: Shop, x = \"a, b\", y: 'c)' | \"\\\"\")", "/x; 'c)' | \"\\\"\"")]
    [InlineData("def of(self, x: int = 3, *rest: str, key: dict[str, int], **more) -> str:", "int; str; dict[str, int]")]
    [InlineData("def of(cls, a, /, b, *, c: \"Cart\")", "/a; /b; \"Cart\"")]
    public void The_types_are_each_way_a_parameter_may_be_read(string declaration, string types) =>
        Assert.Equal(types, string.Join("; ", DeclaredTypes.After(declaration, declaration.IndexOf("of", StringComparison.Ordinal) + 2)!.Select(static ways => string.Join('/', ways))));

    [Theory]
    [InlineData("class of {")]
    [InlineData("of")]
    [InlineData("const of = 3")]
    public void What_lists_no_parameters_has_none(string declaration) =>
        Assert.Null(DeclaredTypes.After(declaration, declaration.IndexOf("of", StringComparison.Ordinal) + 2));
}
