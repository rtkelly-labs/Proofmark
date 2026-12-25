using Proofmark.Backends.Binding;
using Proofmark.Backends.Protocol;
using Proofmark.Backends.Running;
using Xunit;

namespace Proofmark.Backends.Tests;

/// <summary>Which overload a claim is about: the one its header's types name, or the one its comment stands on.</summary>
public sealed class PickedOverloads : IDisposable
{
    private readonly ClaimRunner _runner = new(() => Kit.Start());

    public void Dispose() => _runner.Dispose();

    [Theory]
    [InlineData("Lab.wide(int)", "7", "int")]
    [InlineData("Lab.wide(long)", "7", "long")]
    [InlineData("Lab.wide(int64_t)", "7", "long")]
    [InlineData("Lab.wide(std.int64_t)", "7", "long")]
    [InlineData("Lab.wide(string)", "\"a\"", "text")]
    [InlineData("Lab.wide(std.string)", "\"a\"", "text")]
    [InlineData("Lab.wide(string?)", "\"a\"", "text")]
    [InlineData("Lab.wide", "\"a\"", "text")]
    [InlineData("Lab.typed(number)", "7", "number")]
    [InlineData("Lab.typed(double)", "7", "number")]
    public void A_header_names_an_overload_by_its_languages_type_or_the_engines(string header, string input, string gives) =>
        Assert.Equal(ClaimOutcome.Passed, Assert.Single(Kit.Run(_runner, header, $"{input} -- {header.Split('.', '(')[1]}() --> \"{gives}\"")).Outcome);

    [Theory]
    [InlineData("Counter.increment(Counter)")]
    [InlineData("Counter.increment()")]
    public void A_method_is_named_with_its_object_or_without(string header) =>
        Assert.Equal(ClaimOutcome.Passed, Assert.Single(Kit.Run(_runner, header, "Counter(1) -- increment() --> 2")).Outcome);

    [Theory]
    [InlineData("Lab.wide", "7 -- wide() --> 1", "PM1006", "(7) fits more than one overload of Lab.wide: Lab.wide(x: int) -> string or Lab.wide(x: long) -> string or Lab.wide(x: std::string) -> string; name the one the block documents, such as Lab.wide(int)")]
    [InlineData("Lab.either", "1, 2 -- either() --> 1", "PM1006", "(1, 2) fits more than one overload of Lab.either: Lab.either(a: int, b: double) -> string or Lab.either(a: double, b: int) -> string; name the one the block documents, such as Lab.either(int, double)")]
    [InlineData("Kit.echo", "Lab.wide(7) -- echo() --> 1", "PM1006", "(7) fits more than one overload of Lab.wide: Lab.wide(x: int) -> string or Lab.wide(x: long) -> string or Lab.wide(x: std::string) -> string; only the member a block documents can be named with its types, so give it a value that one of them takes")]
    [InlineData("Lab.wide(short)", "7 -- wide() --> 1", "PM1005", "no overload of Lab.wide is one the header names; it has Lab.wide(x: int) -> string or Lab.wide(x: long) -> string or Lab.wide(x: std::string) -> string")]
    [InlineData("Lab.typed", "true -- typed() --> 1", "PM1005", "(true) does not fit Lab.typed(x: number) -> string or Lab.typed(x: string) -> string: 'x' is number, not true")]
    [InlineData("Lab.typed(bool)", "true -- typed() --> 1", "PM1005", "no overload of Lab.typed is one the header names; it has Lab.typed(x: number) -> string or Lab.typed(x: string) -> string")]
    public void One_that_is_not_picked_is_never_guessed(string header, string claim, string code, string message)
    {
        var result = Assert.Single(Kit.Run(_runner, header, claim));

        Assert.Equal((ClaimOutcome.Refused, code, message), (result.Outcome, result.Code, result.Message));
    }

    [Theory]
    [InlineData("Lab.wide", "7", "int", "int")]
    [InlineData("Lab.wide", "7", "long", "long")]
    [InlineData("Lab.wide", "7", "long", "final long")]
    [InlineData("Lab.wide", "7", "long", "std::int64_t value", "std::int64_t")]
    [InlineData("Lab.wide", "\"a\"", "text", "const std::string&")]
    [InlineData("Lab.wide", "\"a\"", "text", "String", "string")]
    [InlineData("Lab.typed", "7", "number", "number")]
    [InlineData("Lab.typed", "\"a\"", "text", "number|string")]
    public void A_comment_is_about_the_overload_it_stands_on(string member, string input, string gives, params string[] declared) =>
        Assert.Equal(ClaimOutcome.Passed, On(member, $"{input} -- {member.Split('.')[1]}() --> \"{gives}\"", [declared]).Outcome);

    [Fact]
    public void Its_claims_never_run_another_overload_that_takes_their_arguments()
    {
        var result = On("Lab.typed", "7 -- typed() --> \"number\"", [["string"]]);

        Assert.Equal((ClaimOutcome.Refused, "PM1005", "(7) does not fit Lab.typed(x: string) -> string: 'x' is string, not 7"), (result.Outcome, result.Code, result.Message));
    }

    [Fact]
    public void One_on_no_overload_is_refused()
    {
        const string All = "Lab.wide(x: int) -> string or Lab.wide(x: long) -> string or Lab.wide(x: std::string) -> string; write the one they call above them, such as Lab.wide(int)";

        Assert.Equal($"these claims are on wide(short), which is none of {All}", On("Lab.wide", "7 -- wide() --> 1", [["short value", "short"]]).Message);
        Assert.Equal($"these claims are on wide(), which is none of {All}", On("Lab.wide", "7 -- wide() --> 1", []).Message);
        Assert.Equal(("PM1012", $"these claims are on wide(any), which is more than one of {All}"), On("Lab.wide", "7 -- wide() --> 1", [["int", "long", "any"]]) is var result ? (result.Code, result.Message) : default);
    }

    [Theory]
    [InlineData("Lab.either", "1, 2.5 -- either() --> \"first\"")]
    [InlineData("Kit.add", "2, 3 -- add() --> 5")]
    public void Where_nothing_is_said_of_the_types_the_arguments_decide(string member, string claim) =>
        Assert.Equal(ClaimOutcome.Passed, On(member, claim, [["short"]]).Outcome);

    [Theory]
    [InlineData("std::string", "std.string", 0)]
    [InlineData("List<String>", "List[String]", 0)]
    [InlineData("Map<String, Integer>", "Map[String,Integer]", 0)]
    [InlineData("unsigned  long", "unsigned long", 0)]
    [InlineData("Literal[\"a\"]", "Literal['a']", 0)]
    [InlineData("const std::string &", "std::string", 1)]
    [InlineData("@Nullable @Size(max = 3) String", "String", 1)]
    [InlineData("&'a str", "str", 1)]
    [InlineData("int...", "int", 1)]
    [InlineData("java.util.List<java.lang.String>", "List<String>", 2)]
    [InlineData("typing.Optional[int]", "Optional[int]", 2)]
    [InlineData("'a'|'b'", "'a'|'c'", 3)]
    [InlineData("constant", "ant", 3)]
    [InlineData("unsigned long", "long", 3)]
    public void Two_spellings_of_a_type_are_the_same_from_a_level_on(string left, string right, int from) =>
        Assert.Equal(from, Enumerable.Range(0, TypeSpelling.Levels).Count(level => !TypeSpelling.Same(left, right, level)));

    [Theory]
    [InlineData(0)]
    [InlineData(1, "this", "x")]
    [InlineData(1, "self", "x")]
    [InlineData(2, "x", "this")]
    public void A_declaration_lists_all_but_the_object(int declared, params string[] names) =>
        Assert.Equal(declared, new HostSignature([.. names.Select(static name => new HostParameter(name, HostType.Dyn, false, false, false))], HostType.Dyn).Declared.Count);

    private ClaimResult On(string member, string claim, IReadOnlyList<IReadOnlyList<string>> declared) =>
        Assert.Single(_runner.Run(new ClaimsSource("a.kit", [], [new ClaimsSourceBlock(member, [new ClaimsSourceLine(1, 1, claim, false)]) { Declared = declared }]), CancellationToken.None));
}
