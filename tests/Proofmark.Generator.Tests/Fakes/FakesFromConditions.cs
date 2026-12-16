using System.Globalization;
using Proofmark.Generator.Fakes;
using Proofmark.Generator.Model;
using Proofmark.Generator.Tests.Wiring;
using Proofmark.Generator.Wiring;
using Proofmark.Testing;
using Proofmark.Testing.Fakes;
using Xunit;

namespace Proofmark.Generator.Tests.Fakes;

/// <summary>
/// A fake answers only the calls an exact <c>Given</c> covers; any other call fails, naming the nearest conditions.
/// </summary>
public sealed class FakesFromConditions
{
    private static readonly FakeCondition StockTea = new("Stock", "Stock(\"tea\")");
    private static readonly FakeShape Inventory = Generated.Shape<IInventory>("_inventory");
    private static readonly FakeShape Payments = Generated.Shape<IPayments>("_payments");
    private static readonly FakeShape Clock = Generated.Shape<IClock>("_clock");

    [Fact]
    public void A_Given_makes_the_fake_answer_its_call()
    {
        var inventory = Generated.Make<IInventory>(Generated.Emit(Inventory, "_inventory", Generated.Given(Inventory, "Stock", "0", "\"tea\"")));

        Assert.Equal(0, inventory.Stock("tea"));
        Assert.Equal("Stock(\"tea\")", Assert.Single(Generated.Calls(inventory).Calls).ToString());
    }

    [Fact]
    public void A_call_no_Given_covers_fails_naming_the_nearest_condition()
    {
        var inventory = Generated.Make<IInventory>(Generated.Emit(Inventory, "_inventory", Generated.Given(Inventory, "Stock", "0", "\"tea\"")));

        var stock = Assert.Throws<ClaimFailedException>(() => inventory.Stock("mug"));
        var reserve = Assert.Throws<ClaimFailedException>(() => inventory.Reserve("tea", 1));

        Assert.Equal("PM0801 _inventory.Stock(\"mug\") has no Given; the conditions cover Stock(\"tea\")", stock.Message);
        Assert.Equal(
            "PM0801 _inventory.Reserve(\"tea\", 1) has no Given; no condition names Reserve, and the conditions cover Stock(\"tea\")",
            reserve.Message);
    }

    [Fact]
    public void Every_argument_must_match()
    {
        var inventory = Generated.Make<IInventory>(Generated.Emit(
            Inventory,
            "_inventory",
            Generated.Given(Inventory, "Reserve", "true", "\"tea\"", "2"),
            Generated.Given(Inventory, "Reserve", "false", "\"tea\"", "3")));

        Assert.True(inventory.Reserve("tea", 2));
        Assert.False(inventory.Reserve("tea", 3));
        _ = Assert.Throws<ClaimFailedException>(() => inventory.Reserve("mug", 2));
    }

    [Fact]
    public async Task Tasks_and_value_tasks_give_their_value_and_calls_that_return_nothing_are_recorded()
    {
        var payments = Generated.Make<IPayments>(Generated.Emit(
            Payments,
            "_payments",
            Generated.Given(Payments, "Charge", "\"ok\"", "\"card\"", "120m"),
            Generated.Given(Payments, "Balance", "5", "\"card\"")));

        Assert.Equal("ok", await payments.Charge("card", 120m));
        Assert.Equal(5, await payments.Balance("card"));
        await payments.Notify("card");
        await payments.Ping();
        payments.Refund("card");

        Assert.Equal(
            ["Charge(\"card\", 120)", "Balance(\"card\")", "Notify(\"card\")", "Ping()", "Refund(\"card\")"],
            Generated.Calls(payments).Calls.Select(call => call.ToString()));
    }

    [Fact]
    public void A_property_is_faked_as_a_call_without_arguments()
    {
        // Given _clock.Now == t
        var clock = Generated.Make<IClock>(Generated.Emit(Clock, "_clock", Generated.Given(Clock, "Now", "new global::System.DateTime(2026, 12, 16)")));

        Assert.Equal(new DateTime(2026, 12, 16), clock.Now);
        Assert.Equal(
            "PM0801 _clock.Zone has no Given; no condition names Zone, and the conditions cover Now",
            Assert.Throws<ClaimFailedException>(() => clock.Zone).Message);
        Assert.Equal(["Now", "Zone"], Generated.Calls(clock).Calls.Select(call => call.ToString()));
    }

    [Fact]
    public void Setting_a_property_is_a_recorded_call()
    {
        var clock = Generated.Make<IClock>(Generated.Emit(Clock, "_clock"));

        clock.Zone = "UTC";

        var set = Assert.Single(Generated.Calls(clock).Calls);
        Assert.Equal(("Zone = \"UTC\"", "Zone"), (set.ToString(), set.Member));
        Assert.Equal(["UTC"], set.Arguments);
        Assert.Equal(
            ["Now: Get", "Zone: Get", "set_Zone: Set", "Label: Get", "set_Label: Init"],
            Clock.Members.Select(member => $"{member.Name}: {member.Accessor}"));
    }

    [Fact]
    public void A_property_with_only_a_setter_is_faked()
    {
        const string Dial = "public interface IDial { int Level { set; } }";
        var shape = FakeShape.Read(Sources.Compile(Dial).GetTypeByMetadataName("IDial")!, "_dial", TestContext.Current.CancellationToken);
        var output = FakeEmitter.Emit(new FakeSpec(null, "Fake", "_dial", shape, EquatableArray<FakeAnswer>.Empty));

        Assert.Empty(Sources.Compile([Dial, output.Source!]).GetDiagnostics(TestContext.Current.CancellationToken));
        Assert.Contains(
            "int global::IDial.Level\n    {\n        set\n        {\n            this.Calls.RecordSet(\"Level\", value);",
            output.Source!.Replace("\r\n", "\n", StringComparison.Ordinal),
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_faked_property_reads_as_plain_code()
    {
        var output = FakeEmitter.Emit(new FakeSpec(
            null,
            "Clock",
            "_clock",
            Clock,
            EquatableArray.From([Generated.Given(Clock, "Now", "default")])));

        Assert.Equal(
            """
            // <auto-generated/>
            #nullable enable

            internal sealed class Clock : global::Proofmark.Generator.Tests.Fakes.IClock
            {
                public global::Proofmark.Testing.Fakes.FakeRecord Calls { get; } = new global::Proofmark.Testing.Fakes.FakeRecord("_clock", new global::Proofmark.Testing.Fakes.FakeCondition("Now", "Now"));

                global::System.DateTime global::Proofmark.Generator.Tests.Fakes.IClock.Now
                {
                    get
                    {
                        _ = this.Calls.RecordGet("Now");
                        return default;
                    }
                }

                string global::Proofmark.Generator.Tests.Fakes.IClock.Zone
                {
                    get
                    {
                        var call = this.Calls.RecordGet("Zone");
                        throw this.Calls.Uncovered(call);
                    }

                    set
                    {
                        this.Calls.RecordSet("Zone", value);
                    }
                }

                string global::Proofmark.Generator.Tests.Fakes.IClock.Label
                {
                    get
                    {
                        var call = this.Calls.RecordGet("Label");
                        throw this.Calls.Uncovered(call);
                    }

                    init
                    {
                        this.Calls.RecordSet("Label", value);
                    }
                }
            }

            """,
            output.Source,
            ignoreLineEndingDifferences: true);
        _ = Generated.Make<IClock>(output);
    }

    [Fact]
    public void Inherited_members_are_faked_and_members_with_a_body_are_left_alone()
    {
        var shape = Generated.Shape<IAudit>("_audit");
        var audit = Generated.Make<IAudit>(Generated.Emit(shape, "_audit", Generated.Given(shape, "Last", "null"), Generated.Given(shape, "Count", "3")));

        Assert.Null(audit.Last());
        Assert.Equal(3, audit.Count());
        Assert.Equal("a default member is not faked", audit.Describe());
        Assert.Equal(["Last", "Log", "Count"], shape.Members.Select(member => member.Name));
    }

    [Fact]
    public void A_method_without_parameters_and_without_a_Given_fails_every_call()
    {
        var shape = Generated.Shape<IAudit>("_audit");
        var audit = Generated.Make<IAudit>(Generated.Emit(shape, "_audit", Generated.Given(shape, "Last", "\"x\"")));

        var failure = Assert.Throws<ClaimFailedException>(() => audit.Count());

        Assert.Equal("PM0801 _audit.Count() has no Given; no condition names Count, and the conditions cover Last()", failure.Message);
    }

    [Fact]
    public void Parameter_names_never_clash_with_generated_code()
    {
        // A keyword or 'call' as a parameter name is legal C#; the analyzers only refuse it in this assembly.
        const string Odd = "public interface IOdd { int Pick(int call, int call_, string @event); }";
        var shape = FakeShape.Read(Sources.Compile(Odd).GetTypeByMetadataName("IOdd")!, "_odd", TestContext.Current.CancellationToken);
        var output = Generated.Emit(shape, "_odd", Generated.Given(shape, "Pick", "7", "1", "2", "\"e\""));

        var compiled = Sources.Compile([Odd, output.Source!]);

        Assert.Empty(compiled.GetDiagnostics(TestContext.Current.CancellationToken));
        Assert.Contains("var call__ = this.Calls.Record(\"Pick\", new object?[] { call, call_, @event });", output.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void The_generated_fake_reads_as_plain_code()
    {
        var output = FakeEmitter.Emit(new FakeSpec(
            null,
            "PlaceOrderInventory",
            "_inventory",
            Inventory,
            EquatableArray.From([Generated.Given(Inventory, "Stock", "0", "\"tea\"")])));

        Assert.Equal(
            """
            // <auto-generated/>
            #nullable enable

            internal sealed class PlaceOrderInventory : global::Proofmark.Generator.Tests.Fakes.IInventory
            {
                public global::Proofmark.Testing.Fakes.FakeRecord Calls { get; } = new global::Proofmark.Testing.Fakes.FakeRecord("_inventory", new global::Proofmark.Testing.Fakes.FakeCondition("Stock", "Stock(\"tea\")"));

                int global::Proofmark.Generator.Tests.Fakes.IInventory.Stock(string item)
                {
                    var call = this.Calls.Record("Stock", new object?[] { item });
                    if (global::System.Collections.Generic.EqualityComparer<string>.Default.Equals(item, "tea"))
                    {
                        return 0;
                    }

                    throw this.Calls.Uncovered(call);
                }

                bool global::Proofmark.Generator.Tests.Fakes.IInventory.Reserve(string item, int count)
                {
                    var call = this.Calls.Record("Reserve", new object?[] { item, count });
                    throw this.Calls.Uncovered(call);
                }
            }

            """,
            output.Source,
            ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void An_uncovered_call_names_the_conditions_for_its_member()
    {
        var inventory = new FakeRecord("_inventory", StockTea, new FakeCondition("Reserve", "Reserve(\"tea\", 1)"));

        var failure = inventory.Uncovered(inventory.Record("Stock", "mug"));

        Assert.Equal("PM0801 _inventory.Stock(\"mug\") has no Given; the conditions cover Stock(\"tea\")", failure.Message);
    }

    [Fact]
    public void An_uncovered_member_names_every_condition()
    {
        var inventory = new FakeRecord("_inventory", StockTea, new FakeCondition("Stock", "Stock(\"milk\")"));

        var failure = inventory.Uncovered(inventory.Record("Reserve", "tea", 2));

        Assert.Equal(
            "PM0801 _inventory.Reserve(\"tea\", 2) has no Given; no condition names Reserve, and the conditions cover "
            + "Stock(\"tea\") and Stock(\"milk\")",
            failure.Message);
    }

    [Fact]
    public void A_fake_no_Given_names_says_so()
    {
        var payments = new FakeRecord("_payments");

        var failure = payments.Uncovered(payments.Record("Charge", "card", 120));

        Assert.Equal("PM0801 _payments.Charge(\"card\", 120) has no Given, and no Given names _payments", failure.Message);
    }

    [Fact]
    public void At_most_ten_conditions_are_named()
    {
        var conditions = Enumerable.Range(1, 13)
            .Select(item => new FakeCondition("Stock", $"Stock({item.ToString(CultureInfo.InvariantCulture)})"))
            .ToArray();
        var inventory = new FakeRecord("_inventory", conditions);

        var failure = inventory.Uncovered(inventory.Record("Stock", 99));

        Assert.Equal(
            "PM0801 _inventory.Stock(99) has no Given; the conditions cover Stock(1), Stock(2), Stock(3), Stock(4), "
            + "Stock(5), Stock(6), Stock(7), Stock(8), Stock(9), Stock(10) and 3 more",
            failure.Message);
    }

    [Fact]
    public void Echoed_conditions_are_bounded()
    {
        var long_ = "Stock(\"" + new string('x', 70) + "\")";
        var inventory = new FakeRecord("_inventory", new FakeCondition("Stock", long_));

        var failure = inventory.Uncovered(inventory.Record("Stock", "mug"));

        Assert.Equal($"PM0801 _inventory.Stock(\"mug\") has no Given; the conditions cover Stock(\"{new string('x', 52)}…", failure.Message);
    }

    [Fact]
    public void A_condition_of_sixty_characters_is_echoed_whole()
    {
        var sixty = "Stock(\"" + new string('x', 51) + "\")";
        var inventory = new FakeRecord("_inventory", new FakeCondition("Stock", sixty));

        var failure = inventory.Uncovered(inventory.Record("Stock", "mug"));

        Assert.Equal($"PM0801 _inventory.Stock(\"mug\") has no Given; the conditions cover {sixty}", failure.Message);
        Assert.Equal("call", Assert.Throws<ArgumentNullException>(() => inventory.Uncovered(null!)).ParamName);
    }

    [Fact]
    public void An_uncovered_call_fails_verification_even_when_the_code_under_test_swallows_it()
    {
        var inventory = new FakeRecord("_inventory", StockTea);
        _ = inventory.Uncovered(inventory.Record("Stock", "mug"));
        _ = inventory.Uncovered(inventory.Record("Stock", "cup"));

        var failure = Assert.Throws<ClaimFailedException>(inventory.Verify);

        Assert.Equal("PM0801 _inventory.Stock(\"mug\") has no Given; the conditions cover Stock(\"tea\")", failure.Message);
    }

    [Fact]
    public async Task Calls_from_many_tasks_at_once_are_all_recorded_and_verified()
    {
        const int Tasks = 8;
        const int Each = 5000;
        var inventory = new FakeRecord("_inventory", StockTea);
        await Parallel.ForEachAsync(
            Enumerable.Range(0, Tasks),
            new ParallelOptions { MaxDegreeOfParallelism = Tasks, CancellationToken = TestContext.Current.CancellationToken },
            async (_, _) =>
            {
                await Task.Yield();
                for (var call = 0; call < Each; call++)
                {
                    _ = inventory.Uncovered(inventory.Record("Stock", "mug"));
                    if (call % 500 == 0)
                    {
                        inventory.NotCalled("Reserve");
                        Assert.NotEmpty(inventory.Calls);
                    }
                }
            });

        Assert.Equal(Tasks * Each, inventory.Calls.Count);
        Assert.Equal(
            "PM0801 _inventory.Stock(\"mug\") has no Given; the conditions cover Stock(\"tea\")",
            Assert.Throws<ClaimFailedException>(inventory.Verify).Message);
        Assert.Equal(
            "PM0502 _inventory.Stock was called 40000 times, with " + string.Join(", ", Enumerable.Repeat("(\"mug\")", 10))
            + " and 39990 more; the claim says it was not called",
            Assert.Throws<ClaimFailedException>(() => inventory.NotCalled("Stock")).Message);
    }

    [Fact]
    public void Verification_holds_when_every_call_was_covered()
    {
        var inventory = new FakeRecord("_inventory", StockTea);
        _ = inventory.Record("Stock", "tea");

        inventory.Verify();

        var call = Assert.Single(inventory.Calls);
        Assert.Equal("Stock", call.Member);
        Assert.Equal(["tea"], call.Arguments);
        Assert.Equal("Stock", Assert.Single(inventory.Conditions).Member);
        Assert.Equal("_inventory", inventory.Name);
    }

    [Theory]
    [InlineData(null, "null")]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    [InlineData(1.5, "1.5")]
    [InlineData("a\"b\\c\nd", "\"a\\\"b\\\\c\\nd\"")]
    [InlineData('x', "'x'")]
    public void Arguments_show_in_house_notation(object? value, string shown) =>
        Assert.Equal($"Pick({shown})", new FakeRecord("_x").Record("Pick", value).ToString());

    [Fact]
    public void Any_other_value_shows_as_its_text() =>
        Assert.Equal("Pick(card 4242)", new FakeRecord("_x").Record("Pick", new Card()).ToString());

    [Fact]
    public void A_value_with_no_text_shows_as_nothing() =>
        Assert.Equal("Pick()", new FakeRecord("_x").Record("Pick", new Silent()).ToString());

    private sealed class Card
    {
        public override string ToString() => "card 4242";
    }

    private sealed class Silent
    {
        public override string? ToString() => null;
    }
}
