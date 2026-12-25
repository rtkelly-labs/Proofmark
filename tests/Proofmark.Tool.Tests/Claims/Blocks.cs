using Proofmark.Backends.Protocol;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Running;
using Xunit;

namespace Proofmark.Tool.Tests.Claims;

/// <summary>Claims in the comments of source files and in pages: which lines are a block, what they are about, and where they came from.</summary>
public sealed class Blocks
{
    private static readonly CommentBlock[] Forms =
    [
        CommentStyle.Fence, new("@example", null, null), new("{@snippet lang=\"claims\" :", "}", null), new(null, null, "\t"), new(null, null, "   "),
    ];

    [Theory]
    [InlineData("a fence", "/// ```claims\n/// 1 -- b() --> 2\n/// ```\nfn b() {}")]
    [InlineData("a tag", "/**\n * @example adds one\n * 1 -- b() --> 2\n *\n * @returns it\n */\nfunction b() {}")]
    [InlineData("a tag to the comment's end", "/**\n * @example\n * 1 -- b() --> 2\n */\nfunction b() {}")]
    [InlineData("a tag in a comment with no stars", "/**\n  @example\n    1 -- b() --> 2\n*/\nfunction b() {}")]
    [InlineData("a tag in line comments", "# @example\n#   1 -- b() --> 2\ndef b(x) = x")]
    [InlineData("a snippet", "/**\n * {@snippet lang=\"claims\" :\n *   1 -- b() --> 2\n * }\n */\n@Pure\nstatic int b(int x) {}")]
    [InlineData("a tab", "// B adds.\n//\n//\t1 -- b() --> 2\n//\n// More.\nfunc b(x int) int {}")]
    [InlineData("a tab to the comment's end", "//\t1 -- b() --> 2\n//\nfunc b(x int) int {}")]
    [InlineData("an indent", "# Adds.\n#\n#   1 -- b() --> 2\n#\n# More.\ndef b(x) = x")]
    [InlineData("an attribute", "/// ```claims\n/// 1 -- b() --> 2\n/// ```\n#[inline]\ntemplate <class T>\nint\nb(T x) {}")]
    public void Each_form_reads_as_the_same_claims_text(string form, string source)
    {
        var block = Assert.Single(Source(source));

        var read = block.Read(Member(block, "b"));

        Assert.True(read.Text == "b\n    1 -- b() --> 2\n" || read.Text == "b\n    1 -- b() --> 2\n\n", $"{form}: {read.Text}");
        var at = read.Locate(2, 5);
        Assert.StartsWith("1 -- b()", source.Split('\n')[at.Line - 1][(at.Column - 1)..], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("@example\n * b(1) // 2")]
    [InlineData("@examples\n * 1 -- b() --> 2")]
    [InlineData("{@snippet lang=\"claims\" :x\n * 1 -- b() --> 2")]
    [InlineData("1 -- b() --> 2")]
    public void An_example_with_no_claim_and_prose_are_no_block(string text) =>
        Assert.Empty(Source($"/**\n * {text}\n */\nfunction b() {{}}"));

    [Theory]
    [InlineData("x = '''\n@example\n1 -- b() --> 2\n'''")]
    [InlineData("//\tplain code\n//\tand more\nfunc b() {}")]
    [InlineData("\t1 -- b() --> 2")]
    [InlineData("/* one */\n@example\n1 -- b() --> 2\n/* two */")]
    [InlineData("/// ```rust\n/// b();\n/// ```")]
    [InlineData("write(\"```claims\\nA.b\\n```\")")]
    public void Code_is_no_block(string source) => Assert.Empty(Source(source));

    [Fact]
    public void A_fence_after_a_tag_or_an_indent_is_read_once()
    {
        Assert.Equal("```claims", Assert.Single(Source("/**\n * @example\n * ```claims\n * 1 -- b() --> 2\n * ```\n */\nfunction b() {}")).Opening.Text);
        Assert.Equal("```claims", Assert.Single(Source("//\tuse it\n//\t```claims\n//\t1 -- b() --> 2\n//\t```\nfunc b() {}")).Opening.Text);
    }

    [Theory]
    [InlineData("a.go", "// ```claims\n// A.b\nfunc b() {}\n", "1:4 line 3 does not start as this one does, with '// '")]
    [InlineData("a.py", "    \"\"\"```claims\n    A.b\n    ```\n", "1:8 line 2 does not start as this one does, with '    \"\"\"'")]
    [InlineData("a.js", "/** ```claims\n * A.b\n * ```\n", "1:5 line 2 does not start as this one does, with '/** '")]
    [InlineData("a.md", "```claims\nA.b", "1:1 the file ends first")]
    public void A_block_that_never_closes_says_where_it_stopped(string path, string text, string why)
    {
        var unclosed = Assert.Single(path == "a.md" ? ClaimsBlocks.Page(path, text) : Source(text)).Unclosed!;

        Assert.Equal(("PM1010", $"this claims block never closes, so its claims are not run: {why[(why.IndexOf(' ', StringComparison.Ordinal) + 1)..]}; close it under its first line"), (unclosed.Code, unclosed.Message));
        Assert.StartsWith($"{unclosed.Line}:{unclosed.Column} ", why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1,\n2 -- b() --> 3", "1, 2 -- b() --> 3")]
    [InlineData("1 -- b(x =>\nx / 2) --> 3", "1 -- b(x => x / 2) --> 3")]
    [InlineData("1 --\nb() -->\n3", "1 -- b() --> 3")]
    [InlineData("1\n-- b()\n--> 3", "1 -- b() --> 3")]
    [InlineData("1 -- b() --> {\n\"a\": [\n1]}", "1 -- b() --> { \"a\": [ 1]}")]
    [InlineData("\"a \\\" (\nb\" -- b() --> 3", "\"a \\\" ( b\" -- b() --> 3")]
    [InlineData("1 -- b() --> 3    it's (one\n2 -- b() --> 4", "1 -- b() --> 3    it's (one|2 -- b() --> 4")]
    [InlineData("1 -- b( --> 3\n\n2 -- b() --> 4", "1 -- b( --> 3|2 -- b() --> 4")]
    [InlineData("(two = 2)\n# a, note,\ntwo -- b() --> 4", "(two = 2)|# a, note,|two -- b() --> 4")]
    [InlineData("1 ── b()\n──▶ 3", "1 ── b() ──▶ 3")]
    [InlineData("1 -- b() --> throws\nBad", "1 -- b() --> throws Bad")]
    [InlineData("1 -- b(f) --> f(1)\nruns\n2 -- b(f) --> f(2)\nrunsaway", "1 -- b(f) --> f(1) runs|2 -- b(f) --> f(2)|runsaway")]
    [InlineData("1 -- b(f) --> 3    (f not\ncalled)", "1 -- b(f) --> 3    (f not called)")]
    [InlineData("1 -- b(f) --> 3\n(f not called)\n(two = 2)", "1 -- b(f) --> 3    (f not called)|(two = 2)")]
    public void A_claim_goes_on_over_the_lines_a_formatter_breaks_it_into(string lines, string read)
    {
        var block = Assert.Single(Source($"/// ```claims\n{string.Concat(lines.Split('\n').Select(static line => $"/// {line}".TrimEnd() + "\n"))}/// ```\nfn b() {{}}"));

        Assert.Equal(read, string.Join('|', block.Read("b").Text.Split('\n').Skip(1).Select(static line => line.Trim()).Where(static line => line.Length > 0)));
    }

    [Fact]
    public void A_joined_line_keeps_the_place_of_each_part()
    {
        var read = Assert.Single(Source("/// ```claims\n/// 1,\n///   2 -- b() --> 3\n/// ```\nfn b() {}")).Read("b");

        Assert.Equal((2, 5), (read.Locate(2, 5).Line, read.Locate(2, 5).Column));
        Assert.Equal((3, 7), (read.Locate(2, 8).Line, read.Locate(2, 8).Column));
    }

    [Theory]
    [InlineData("A.b\n    1 -- b() --> 2", false)]
    [InlineData("# note\nusing Lib\n1 -- b() --> 2", true)]
    [InlineData("(one = 1)\none -- b() --> 2", true)]
    [InlineData("[1,\n2] -- b() --> 2", true)]
    [InlineData("# nothing", false)]
    public void A_block_names_its_member_unless_it_starts_with_a_claim(string lines, bool bare)
    {
        var block = Assert.Single(ClaimsBlocks.Page("a.md", $"```claims\n{lines}\n```\n"));

        Assert.Equal(bare, block.Bare);
        Assert.Equal(!bare, block.Read("X").Text.StartsWith(lines, StringComparison.Ordinal));
        Assert.Contains(lines.StartsWith("# note", StringComparison.Ordinal) ? "\nusing Lib\n" : "", block.Read("X").Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("class Shop {\n  /**\n   * @example\n   * 1 -- b() --> 2\n   */\n  static b(x) {}\n}", "Shop.b", "Shop.b b")]
    [InlineData("class Shop {\n  class In {\n    /**\n     * @example\n     * 1 -- b() --> 2\n     */\n    b(x) {}\n  }\n}", "Shop.In.b", "Shop.In.b In.b b")]
    [InlineData("package a.c;\n\nclass Shop {\n  /**\n   * @example\n   * 1 -- b() --> 2\n   */\n  int b(int x) {}\n}", "a.c.Shop.b", "a.c.Shop.b Shop.b")]
    [InlineData("Cart = Struct.new(:x) do\n  # @example\n  #   1 -- b() --> 2\n  def self.b(x) = x\nend", "Cart.b", "Cart.b")]
    [InlineData("/// ```claims\n/// 1 -- b() --> 2\n/// ```\npub fn Shop.b(x: i64) -> i64 {}", "Shop.b", "Shop.b b")]
    [InlineData("/// ```claims\n/// [b] -- total(b) --> 2\n/// ```\nfn total(b: B) {}", "total", "total b")]
    [InlineData("/// ```claims\n/// Size --> 2\n/// ```\nconst Size = 2;", "Size", "Size")]
    [InlineData("/// ```claims\n/// 1 -- c() --> 2\n/// ```\nfn b() {}", null, "b c")]
    [InlineData("/// ```claims\n/// 1 -- b() --> 2\n/// ```\n\nfn b() {}", null, "b")]
    [InlineData("/**\n * @example\n * 1 -- b() --> 2", null, "b")]
    [InlineData("/// ```claims\n/// A.b\n///     1 -- b() --> 2\n/// ```\nfn b() {}", null, "b")]
    public void The_claims_are_about_what_the_comment_documents(string source, string? member, string has)
    {
        var block = Assert.Single(Source(source));

        Assert.Equal(member, Only(block, new CommentStyle([], Forms, Above: false, null), has.Split(' ').Contains));
    }

    [Theory]
    [InlineData("def b(\n    x: int,\n) -> int:\n    \"\"\"Adds.\n\n    ```claims\n    1 -- b() --> 2\n    ```\n    \"\"\"", "b")]
    [InlineData("class Shop:\n    x = 1\n\n    async def b(x):\n        \"\"\"\n        ```claims\n        1 -- b() --> 2\n        ```\n        \"\"\"", "Shop.b")]
    [InlineData("\"\"\"\n```claims\n1 -- b() --> 2\n```\n\"\"\"\ndef b(x): pass", null)]
    public void A_docstring_is_under_what_it_documents(string source, string? member)
    {
        var style = new CommentStyle([".py"], [CommentStyle.Fence], Above: true, null);
        var block = Assert.Single(ClaimsBlocks.Source("a.py", source, style));

        Assert.Equal(member, Only(block, style, static name => name is "b" or "Shop.b"));
    }

    [Theory]
    [InlineData("func Total(x int) int {", "Shop.total", "Shop.total Shop.price")]
    [InlineData("func (c Cart) Total(x int) int {", "Cart.total", "Shop.total Cart.Total")]
    [InlineData("int Cart::total(int x) {", "Cart.total", "Shop.total Cart.total total")]
    [InlineData("func Total(x int) int {", "Shop.total or Cart.total", "Shop.total Cart.Total")]
    [InlineData("func Total(x int) int {", null, "Shop.price")]
    public void A_registered_member_is_found_by_its_own_name_then_its_type(string declaration, string? member, string members)
    {
        var style = new CommentStyle([], Forms, Above: false, members.Split(' '));
        var block = Assert.Single(ClaimsBlocks.Source("a.go", $"//\t1 -- total() --> 2\n{declaration}", style));

        Assert.Equal(member, Only(block, style, static _ => throw new InvalidOperationException("not asked")));
    }

    [Fact]
    public void A_registered_member_is_named_as_the_claims_spell_it()
    {
        var style = new CommentStyle([], Forms, Above: false, ["Cart.AddOne"]);
        string? Of(string claim) => Only(Assert.Single(ClaimsBlocks.Source("a.go", $"//\t{claim}\nfunc (c Cart) AddOne() {{}}", style)), style, static _ => false);

        Assert.Equal(("Cart.addOne", "Cart.AddOne"), (Of("c -- addOne() --> 2"), Of("c -- AddOne() --> addone")));
    }

    [Fact]
    public void A_registered_method_is_found_by_the_block_it_is_in()
    {
        var style = new CommentStyle([], Forms, Above: false, ["Shop.total", "Cart.total"]);
        var block = Assert.Single(ClaimsBlocks.Source("a.rs", "impl Show for Cart {\n    /// ```claims\n    /// 1 -- total() --> 2\n    /// ```\n    fn total(&self) {}\n}", style));

        Assert.Equal("Cart.total", Only(block, style, static _ => false));
    }

    [Fact]
    public void A_page_s_claims_fences_are_read_with_their_info()
    {
        var fences = ClaimsBlocks.Page("a.md", "Text\r\n\r\n```claims refuses PM0520 PM0521\r\nM:A\r\n```\r\n\r\n```csharp\r\nx\r\n```\r\n> ```claims\r\n> P:B\r\n>\r\n>     1 --> 1\r\n> ```\r\n```claims fails\r\n```\r\n");

        Assert.Equal(
            [(3, "M:A\n", "PM0520 PM0521", false), (10, "P:B\n\n    1 --> 1\n", "", false), (15, "", "", true)],
            fences.Select(static f => (f.Opening.Line, f.Read(null).Text, string.Join(' ', f.Refuses), f.Fails)));
        Assert.Equal((13, 7), (fences[1].Read(null).Locate(3, 5).Line, fences[1].Read(null).Locate(3, 5).Column));
    }

    [Theory]
    [InlineData("```claimsx\nM:A\n```\n```\nM:A\n```\n", 0)]
    [InlineData("````markdown\n```claims\nA.b\n```\n````\n", 0)]
    [InlineData("````\n```claims\nA.b\n```\n", 1)]
    public void A_page_s_other_fences_are_skipped(string page, int blocks) => Assert.Equal(blocks, ClaimsBlocks.Page("a.md", page).Count);

    [Theory]
    [InlineData("refuses")]
    [InlineData("from a.claims")]
    public void Only_a_refuses_fence_with_a_code_expects_one(string info) =>
        Assert.Empty(Assert.Single(ClaimsBlocks.Page("a.md", $"```claims {info}\n```\n")).Refuses);

    private static IReadOnlyList<ClaimsBlockText> Source(string text) => ClaimsBlocks.Source("a.x", text, new CommentStyle([".x"], Forms, Above: false, null));

    private static string? Member(ClaimsBlockText block, string member) =>
        Only(block, new CommentStyle([], Forms, Above: false, null), name => name == member);

    private static string? Only(ClaimsBlockText block, CommentStyle style, Func<string, bool> has) => string.Join(" or ", DocumentedMember.Of(block, style, has).Members) is { Length: > 0 } members ? members : null;
}
