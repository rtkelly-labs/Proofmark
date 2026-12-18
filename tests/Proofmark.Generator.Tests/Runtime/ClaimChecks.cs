using Proofmark.Testing;
using Xunit;

namespace Proofmark.Generator.Tests.Runtime;

/// <summary>
/// What a generated test calls (<see cref="ClaimCheck"/>) and the CEL functions a lowered claim uses (<see cref="Cel"/>):
/// a value, a task or a value task is awaited and compared under the equality contract; a throw where a value was
/// claimed, a value where a throw was claimed, and the wrong exception each fail with PM0501, asserted whole.
/// </summary>
public sealed class ClaimChecks
{
    private const string Claim = "2, 3 ── Add() ──▶ 5";

    private static async Task<string> Fails(Func<Task> check) =>
        (await Assert.ThrowsAsync<ClaimFailedException>(check)).Message;

    [Fact]
    public async Task A_value_a_task_and_a_value_task_that_hold_pass()
    {
        await ClaimCheck.Of(() => 5L).Gives(Claim, () => 5);
        await ClaimCheck.GivesEqual(Claim, () => 5, () => new List<long> { 5 }.Single());
        await ClaimCheck.GivesEqual(Claim, () => Task.FromResult(5), () => 5.0);
        await ClaimCheck.GivesEqual(Claim, () => new ValueTask<int>(5), () => 5.0);
        await ClaimCheck.GivesEqual(Claim, () => 5, () => 5L);
        await ClaimCheck.Of(() => Task.FromResult(5L)).Gives(Claim, () => 5);
        await ClaimCheck.Of(() => new ValueTask<int>(5)).Gives(Claim, () => 5);
    }

    [Fact]
    public async Task A_value_C_sharp_converts_to_the_calls_type_is_compared_as_that_type()
    {
        await ClaimCheck.Of(() => new Maybe(null)).Gives(Claim, () => default(Nothing));
        await ClaimCheck.Of(() => Task.FromResult(new Maybe(null))).Gives(Claim, () => default(Nothing));

        Assert.Equal("PM0501 2, 3 ── Add() ──▶ 5 does not hold: it gave Maybe { Value = 1 }", await Fails(() => ClaimCheck.Of(() => new Maybe(1)).Gives(Claim, () => default(Nothing))));
    }

    /// <summary>
    /// A known gap, pinned: C# converts a claim's long to a call's double implicitly, and rounds it, so a value the
    /// equality contract tells apart (<see cref="ClaimEquality"/> compares numbers by value) passes as the call's type.
    /// </summary>
    [Fact]
    public async Task A_claims_long_given_a_calls_double_is_rounded_by_CSharp()
    {
        Assert.False(ClaimEquality.Equal(9007199254740993L, 9007199254740992.0));
        await ClaimCheck.Of(() => 9007199254740992.0).Gives(Claim, () => 9007199254740993L);
    }

    /// <summary>A claim on a conversion operator gives its operand and value one type, so C# applies the operator.</summary>
    [Fact]
    public async Task A_claim_on_a_conversion_converts_its_operand()
    {
        await ClaimCheck.Converts(Claim, () => default(Nothing), () => new Maybe(null));
        Assert.Equal("PM0501 2, 3 ── Add() ──▶ 5 does not hold: it gave Maybe { Value =  }", await Fails(() => ClaimCheck.Converts(Claim, () => default(Nothing), () => new Maybe(1))));
    }

    /// <summary>
    /// The call's type is fixed by the call alone: a call's result is never converted to the claim's type, so a call
    /// that gives the tag does not satisfy a claim of the value it converts to (<c>Of(() =&gt; None).Gives(…, () =&gt;
    /// Some(1))</c> does not compile, and the binder checks it as any two values), and a long is never rounded to a
    /// claim's double.
    /// </summary>
    [Fact]
    public async Task A_calls_result_is_never_converted_to_the_claims_type()
    {
        Assert.False(ClaimEquality.Equal(default(Nothing), new Maybe(null)));
        Assert.Equal("PM0501 2, 3 ── Add() ──▶ 5 does not hold: it gave Nothing { }", await Fails(() => ClaimCheck.GivesEqual(Claim, () => default(Nothing), () => new Maybe(null))));
        Assert.Equal("PM0501 2, 3 ── Add() ──▶ 5 does not hold: it gave 9007199254740993", await Fails(() => ClaimCheck.GivesEqual(Claim, () => 9007199254740993L, () => 9007199254740992.0)));
    }

    [Fact]
    public async Task A_value_that_does_not_hold_says_what_it_gave()
    {
        Assert.Equal("PM0501 2, 3 ── Add() ──▶ 5 does not hold: it gave 6", await Fails(() => ClaimCheck.Of(() => 6).Gives(Claim, () => 5)));
        Assert.Equal("PM0501 2, 3 ── Add() ──▶ 5 does not hold: it gave 6", await Fails(() => ClaimCheck.Of(() => Task.FromResult(6)).Gives(Claim, () => 5)));
        Assert.Equal("PM0501 2, 3 ── Add() ──▶ 5 does not hold: it gave 6", await Fails(() => ClaimCheck.Of(() => new ValueTask<int>(6)).Gives(Claim, () => 5)));
    }

    [Fact]
    public async Task A_call_that_throws_where_a_value_is_claimed_says_what_it_threw()
    {
        const string threw = "PM0501 2, 3 ── Add() ──▶ 5 does not hold: it threw InvalidOperationException: sold out";
        Func<int> soldOut = () => throw new InvalidOperationException("sold out");
        Assert.Equal(threw, await Fails(() => ClaimCheck.Of(soldOut).Gives(Claim, () => 5)));
        Assert.Equal(threw, await Fails(() => ClaimCheck.Of(() => Task.FromException<int>(new InvalidOperationException("sold out"))).Gives(Claim, () => 5)));
        Assert.Equal(threw, await Fails(() => ClaimCheck.Of(() => ValueTask.FromException<int>(new InvalidOperationException("sold out"))).Gives(Claim, () => 5)));
    }

    [Fact]
    public async Task A_claim_that_a_stand_in_runs_passes_when_a_call_had_its_arguments_awaited_or_not()
    {
        const string claim = "Ok(1) -- Switch(onOk) --> onOk(1) runs";
        var calls = new CallLog();
        await ClaimCheck.Runs(claim, calls, "onOk", [1], () => calls.Record("onOk", [1]));
        async Task Later()
        {
            await Task.Yield();
            _ = calls.Record("onOk", [1]);
        }

        await ClaimCheck.Runs(claim, calls, "onOk", [1], Later);
        await ClaimCheck.Runs(claim, calls, "onOk", [1], () => new ValueTask(Later()));
        await ClaimCheck.Runs(claim, calls, "onOk", [1], () => { _ = calls.Record("onOk", [1]); });

        var other = new CallLog();
        Assert.Equal(
            $"PM0501 {claim} does not hold: onOk was called once, with (2)",
            await Fails(() => ClaimCheck.Runs(claim, other, "onOk", [1], () => other.Record("onOk", [2]))));
        Assert.Equal(
            $"PM0501 {claim} does not hold: onOk was not called",
            await Fails(() => ClaimCheck.Runs(claim, new CallLog(), "onOk", [1], () => 0)));
        Assert.Equal(
            $"PM0501 {claim} does not hold: it threw InvalidOperationException: sold out",
            await Fails(() => ClaimCheck.Runs(claim, new CallLog(), "onOk", [1], () => Task.FromException(new InvalidOperationException("sold out")))));
        var inner = new ClaimFailedException("PM0502", "f was called once, with (1); the claim says it was not called");
        Assert.Same(inner, await Assert.ThrowsAsync<ClaimFailedException>(() => ClaimCheck.Runs(claim, new CallLog(), "onOk", [1], () => throw inner)));
    }

    [Fact]
    public async Task A_failure_inside_the_call_is_not_wrapped()
    {
        var inner = new ClaimFailedException("PM0502", "f was called once, with (1); the claim says it was not called");

        Func<int> failing = () => throw inner;
        Assert.Same(inner, await Assert.ThrowsAsync<ClaimFailedException>(() => ClaimCheck.Of(failing).Gives(Claim, () => 5)));
        Assert.Same(inner, await Assert.ThrowsAsync<ClaimFailedException>(() => ClaimCheck.Of(() => Task.FromException<int>(inner)).Gives(Claim, () => 5)));
    }

    [Fact]
    public async Task A_claimed_throw_passes_for_the_exception_or_a_subtype_whether_or_not_awaited()
    {
        await ClaimCheck.Throws(Claim, typeof(ArgumentException), () => throw new ArgumentNullException("a"));
        await ClaimCheck.Throws(Claim, typeof(InvalidOperationException), () => Task.FromException(new InvalidOperationException()));
        await ClaimCheck.Throws(Claim, typeof(InvalidOperationException), () => ValueTask.FromException(new InvalidOperationException()));
        await ClaimCheck.Throws<int>(Claim, typeof(InvalidOperationException), () => throw new InvalidOperationException());
    }

    [Fact]
    public async Task A_claimed_throw_that_does_not_happen_or_is_another_exception_fails()
    {
        Assert.Equal("PM0501 2, 3 ── Add() ──▶ 5 does not hold: it threw nothing", await Fails(() => ClaimCheck.Throws(Claim, typeof(InvalidOperationException), () => 5)));
        Assert.Equal("PM0501 2, 3 ── Add() ──▶ 5 does not hold: it threw nothing", await Fails(() => ClaimCheck.Throws(Claim, typeof(InvalidOperationException), () => Task.CompletedTask)));
        Assert.Equal("PM0501 2, 3 ── Add() ──▶ 5 does not hold: it threw nothing", await Fails(() => ClaimCheck.Throws(Claim, typeof(InvalidOperationException), () => ValueTask.CompletedTask)));
        Assert.Equal("PM0501 2, 3 ── Add() ──▶ 5 does not hold: it threw nothing", await Fails(() => ClaimCheck.Throws(Claim, typeof(InvalidOperationException), () => { })));
        Assert.Equal(
            "PM0501 2, 3 ── Add() ──▶ 5 does not hold: it threw FormatException: bad",
            await Fails(() => ClaimCheck.Throws(Claim, typeof(InvalidOperationException), () => throw new FormatException("bad"))));
    }

    [Fact]
    public async Task A_dispatched_receiver_passes_when_of_the_declaring_type_or_null_and_fails_past_a_claimed_throw()
    {
        Assert.Equal("text", ClaimCheck.Dispatches("text", static r => r is string, "String", "Trim"));
        Assert.Null(ClaimCheck.Dispatches((object?)null, static r => r is string, "String", "Trim"));
        Assert.Equal(
            "PM0531 ran Int32.Trim, not String.Trim: the receiver was a Int32",
            Assert.Throws<ClaimFailedException>(() => ClaimCheck.Dispatches((object)5, static r => r is string, "String", "Trim")).Message);
        Assert.Equal(
            "PM0531 ran Int32.Trim, not String.Trim: the receiver was a Int32",
            await Fails(() => ClaimCheck.Throws(Claim, typeof(Exception), () => ClaimCheck.Dispatches((object)5, static r => r is string, "String", "Trim"))));
        Assert.Equal("runs", Assert.Throws<ArgumentNullException>(() => ClaimCheck.Dispatches(5, null!, "String", "Trim")).ParamName);
    }

    [Fact]
    public void A_pattern_matches_its_tagged_tuple_or_with_only_holes_its_result_type()
    {
        var any = ClaimPattern.Any;
        Assert.True(ClaimEquality.Equal(any, null));
        Assert.True(ClaimEquality.Equal(ClaimPattern.Tag("Ok", null, any), ("Ok", 1)));
        Assert.True(ClaimEquality.Equal(ClaimPattern.Tag("Ok", null, 1L), ("Ok", 1)));
        Assert.False(ClaimEquality.Equal(ClaimPattern.Tag("Ok", null, 2L), ("Ok", 1)));
        Assert.False(ClaimEquality.Equal(ClaimPattern.Tag("Ok", null, any), ("Fail", 1)));
        Assert.False(ClaimEquality.Equal(ClaimPattern.Tag("Ok", null, any), ("Ok", 1, 2)));
        Assert.False(ClaimEquality.Equal(ClaimPattern.Tag("Ok", null, any), (1, 2)));
        Assert.True(ClaimEquality.Equal(ClaimPattern.Tag("Ok", static a => a is int, any), 5));
        Assert.False(ClaimEquality.Equal(ClaimPattern.Tag("Ok", static a => a is int, any), "5"));
        Assert.False(ClaimEquality.Equal(ClaimPattern.Tag("Ok", static a => a is int, 5L), 5));
        Assert.False(ClaimEquality.Equal(ClaimPattern.Tag("Ok", null, any), 5));
        List<object> pattern = [any, 2L];
        List<int> items = [1, 2];
        Assert.True(ClaimEquality.Equal(pattern, items));
        Assert.Equal("name", Assert.Throws<ArgumentNullException>(() => ClaimPattern.Tag(null!, null, any)).ParamName);
        Assert.Equal("arguments", Assert.Throws<ArgumentNullException>(() => ClaimPattern.Tag("Ok", null, null!)).ParamName);
    }

    [Fact]
    public async Task A_call_completes_whatever_it_gives_or_fails_with_what_it_threw()
    {
        await ClaimCheck.Completes(Claim, () => 5);
        await ClaimCheck.Completes(Claim, () => Task.CompletedTask);
        await ClaimCheck.Completes(Claim, () => ValueTask.CompletedTask);
        await ClaimCheck.Completes(Claim, () => { });
        Assert.Equal(
            "PM0501 2, 3 ── Add() ──▶ 5 does not hold: it threw FormatException: bad",
            await Fails(() => ClaimCheck.Completes<int>(Claim, () => throw new FormatException("bad"))));
        Assert.Equal(
            "PM0531 ran Int32.Trim, not String.Trim: the receiver was a Int32",
            await Fails(() => ClaimCheck.Completes(Claim, () => ClaimCheck.Dispatches((object)5, static r => r is string, "String", "Trim"))));
    }

    [Fact]
    public async Task Null_arguments_are_refused()
    {
        Assert.Equal("actual", Assert.Throws<ArgumentNullException>(() => ClaimCheck.Of((Func<int>)null!)).ParamName);
        Assert.Equal("actual", Assert.Throws<ArgumentNullException>(() => ClaimCheck.Of((Func<Task<int>>)null!)).ParamName);
        Assert.Equal("actual", Assert.Throws<ArgumentNullException>(() => ClaimCheck.Of((Func<ValueTask<int>>)null!)).ParamName);
        Assert.Equal("expected", (await Assert.ThrowsAsync<ArgumentNullException>(() => ClaimCheck.Of(() => 5).Gives(Claim, null!))).ParamName);
        Assert.Equal("actual", (await Assert.ThrowsAsync<ArgumentNullException>(() => ClaimCheck.GivesEqual(Claim, (Func<int>)null!, () => 5))).ParamName);
        Assert.Equal("actual", (await Assert.ThrowsAsync<ArgumentNullException>(() => ClaimCheck.GivesEqual(Claim, (Func<Task<int>>)null!, () => 5))).ParamName);
        Assert.Equal("actual", (await Assert.ThrowsAsync<ArgumentNullException>(() => ClaimCheck.GivesEqual(Claim, (Func<ValueTask<int>>)null!, () => 5))).ParamName);
        Assert.Equal("expected", (await Assert.ThrowsAsync<ArgumentNullException>(() => ClaimCheck.GivesEqual(Claim, () => 5, (Func<int>)null!))).ParamName);
        Assert.Equal("exception", (await Assert.ThrowsAsync<ArgumentNullException>(() => ClaimCheck.Throws(Claim, null!, () => 5))).ParamName);
        Assert.Equal("actual", (await Assert.ThrowsAsync<ArgumentNullException>(() => ClaimCheck.Completes<int>(Claim, null!))).ParamName);
        Assert.Equal("actual", (await Assert.ThrowsAsync<ArgumentNullException>(() => ClaimCheck.Completes(Claim, (Action)null!))).ParamName);
        Assert.Equal("actual", (await Assert.ThrowsAsync<ArgumentNullException>(() => ClaimCheck.Throws<int>(Claim, typeof(Exception), null!))).ParamName);
        Assert.Equal("actual", (await Assert.ThrowsAsync<ArgumentNullException>(() => ClaimCheck.Throws(Claim, typeof(Exception), (Action)null!))).ParamName);
    }

    [Fact]
    public void Registration_names_its_classes() =>
        Assert.Equal([typeof(Cel), typeof(ClaimCheck)], new ProofmarkFunctionsAttribute(typeof(Cel), typeof(ClaimCheck)).Types);

    [Fact]
    public void An_import_names_its_namespaces() =>
        Assert.Equal(["NodaTime", "NodaTime.Text"], new ProofmarkNamespaceAttribute("NodaTime", "NodaTime.Text").Namespaces);

    [Fact]
    public void Cel_logic_decides_when_either_side_does_even_if_the_other_fails()
    {
        static bool Fails() => throw new DivideByZeroException();
        static bool Unrun() => throw new InvalidOperationException("the deciding side ran the other");

        Assert.False(Cel.And(Fails, static () => false));
        Assert.False(Cel.And(static () => false, Unrun));
        Assert.True(Cel.And(static () => true, static () => true));
        Assert.False(Cel.And(static () => true, static () => false));
        _ = Assert.Throws<DivideByZeroException>(() => Cel.And(Fails, static () => true));
        _ = Assert.Throws<DivideByZeroException>(() => Cel.And(static () => true, Fails));
        Assert.True(Cel.Or(Fails, static () => true));
        Assert.True(Cel.Or(static () => true, Unrun));
        Assert.False(Cel.Or(static () => false, static () => false));
        _ = Assert.Throws<DivideByZeroException>(() => Cel.Or(Fails, static () => false));
        Assert.Equal("left", Assert.Throws<ArgumentNullException>(() => Cel.And(null!, Fails)).ParamName);
        Assert.Equal("right", Assert.Throws<ArgumentNullException>(() => Cel.Or(Fails, null!)).ParamName);
    }

    [Fact]
    public void Cel_logic_does_not_absorb_a_claim_that_failed()
    {
        var failed = new ClaimFailedException("PM0502", "f was called once, with (1); the claim says it was not called");

        Assert.Same(failed, Assert.Throws<ClaimFailedException>(() => Cel.And(() => throw failed, static () => false)));
    }

    [Fact]
    public void Cel_size_counts_code_points_and_items()
    {
        Assert.Equal(3, Cel.Size("a😀b"));
        Assert.Equal(2, Cel.Size("a\uD800"));
        Assert.Equal(2, Cel.Size("\uD800a"));
        Assert.Equal(0, Cel.Size(""));
        Assert.Equal(2, Cel.Size(new List<int> { 1, 2 }));
        Assert.Equal(3, Cel.Size(Enumerable.Range(0, 3)));
        Assert.Equal("text", Assert.Throws<ArgumentNullException>(() => Cel.Size((string)null!)).ParamName);
        Assert.Equal("items", Assert.Throws<ArgumentNullException>(() => Cel.Size((System.Collections.IEnumerable)null!)).ParamName);
    }

    [Fact]
    public void Cel_string_functions_are_ordinal()
    {
        Assert.True(Cel.Contains("sold out", "d o"));
        Assert.False(Cel.Contains("sold out", "D O"));
        Assert.True(Cel.StartsWith("sold out", "sold"));
        Assert.False(Cel.StartsWith("sold out", "Sold"));
        Assert.True(Cel.EndsWith("sold out", "out"));
        Assert.False(Cel.EndsWith("sold out", "OUT"));
        Assert.Equal("text", Assert.Throws<ArgumentNullException>(() => Cel.Contains(null!, "a")).ParamName);
        Assert.Equal("text", Assert.Throws<ArgumentNullException>(() => Cel.StartsWith(null!, "a")).ParamName);
        Assert.Equal("text", Assert.Throws<ArgumentNullException>(() => Cel.EndsWith(null!, "a")).ParamName);
    }

    [Fact]
    public void Cel_arithmetic_is_checked_as_CELs_is()
    {
        Assert.Equal((5L, 1L, 6L, 3L, 1L, -2L), (Cel.Add(2L, 3L), Cel.Subtract(3L, 2L), Cel.Multiply(2L, 3L), Cel.Divide(7L, 2L), Cel.Remainder(7L, 2L), Cel.Negate(2L)));
        Assert.Equal((5UL, 1UL, 6UL, 3UL, 1UL), (Cel.Add(2UL, 3UL), Cel.Subtract(3UL, 2UL), Cel.Multiply(2UL, 3UL), Cel.Divide(7UL, 2UL), Cel.Remainder(7UL, 2UL)));
        Assert.Equal((2.5, 0.5, 3.0, 0.75, -1.5), (Cel.Add(1.0, 1.5), Cel.Subtract(1.0, 0.5), Cel.Multiply(2.0, 1.5), Cel.Divide(1.5, 2.0), Cel.Negate(1.5)));
        _ = Assert.Throws<OverflowException>(() => Cel.Add(long.MaxValue, 1L));
        _ = Assert.Throws<OverflowException>(() => Cel.Negate(long.MinValue));
        _ = Assert.Throws<OverflowException>(() => Cel.Subtract(0UL, 1UL));
        _ = Assert.Throws<DivideByZeroException>(() => Cel.Divide(1L, 0L));
        _ = Assert.Throws<DivideByZeroException>(() => Cel.Remainder(1UL, 0UL));
        Assert.Equal(double.PositiveInfinity, Cel.Divide(1.0, 0.0));
    }

    [Fact]
    public void Cel_orders_strings_ordinally_and_joins_strings_and_lists()
    {
        Assert.True(Cel.Compare("Z", "a") < 0);
        Assert.True(Cel.Compare("b", "ab") > 0);
        Assert.Equal(0, Cel.Compare("tea", "tea"));
        Assert.Equal("ab", Cel.Concat("a", "b"));
        Assert.Equal([1, 2, 3], Cel.Concat([1], [2, 3]));
        Assert.Equal("left", Assert.Throws<ArgumentNullException>(() => Cel.Concat<int>(null!, [])).ParamName);
        Assert.Equal("right", Assert.Throws<ArgumentNullException>(() => Cel.Concat<int>([], null!)).ParamName);
    }

    [Fact]
    public void Cel_in_and_maps()
    {
        Assert.True(Cel.In(2L, new List<long> { 1, 2 }));
        Assert.False(Cel.In(3L, new List<long> { 1, 2 }));
        Assert.True(Cel.In("a", Cel.Map(("a", 1))));
        Assert.False(Cel.In("b", Cel.Map(("a", 1))));
        Assert.Equal("items", Assert.Throws<ArgumentNullException>(() => Cel.In(1, (IEnumerable<int>)null!)).ParamName);
        Assert.Equal("map", Assert.Throws<ArgumentNullException>(() => Cel.In("a", (IReadOnlyDictionary<string, int>)null!)).ParamName);
        Assert.Equal("entries", Assert.Throws<ArgumentNullException>(() => Cel.Map<string, int>(null!)).ParamName);
        _ = Assert.Throws<ArgumentException>(() => Cel.Map(("a", 1), ("a", 2)));
    }

    /// <summary>A tag, as Resultful's <c>None</c> is, that converts to the type a call gives.</summary>
    private readonly record struct Nothing;

    /// <summary>A value with no value, as Resultful's <c>Option&lt;int&gt;</c> is.</summary>
    private readonly record struct Maybe(int? Value)
    {
        public static implicit operator Maybe(Nothing nothing) => new(null);
    }
}
