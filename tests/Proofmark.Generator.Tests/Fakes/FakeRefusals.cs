using Proofmark.Generator.Fakes;
using Proofmark.Generator.Model;
using Proofmark.Generator.Tests.Wiring;
using Proofmark.Generator.Wiring;
using Xunit;

namespace Proofmark.Generator.Tests.Fakes;

/// <summary>
/// A fake is generated only when every member can be answered from exact conditions; anything else is a build error
/// that says what to do instead.
/// </summary>
public sealed class FakeRefusals
{
    [Theory]
    [InlineData("int this[int index] { get; }", "PM0814 a fake for _clock can't implement IClock.this[]: it is an indexer; wire IClock instead")]
    [InlineData("event System.EventHandler Ticked;", "PM0814 a fake for _clock can't implement IClock.Ticked: it is an event; wire IClock instead")]
    [InlineData("static abstract System.DateTime Now { get; }", "PM0814 a fake for _clock can't implement IClock.Now: it is static; wire IClock instead")]
    [InlineData("ref int Ticks { get; }", "PM0814 a fake for _clock can't implement IClock.Ticks: it returns by reference; wire IClock instead")]
    [InlineData("ref readonly int Ticks { get; }", "PM0814 a fake for _clock can't implement IClock.Ticks: it returns by reference; wire IClock instead")]
    [InlineData("System.Span<int> Buffer { get; }", "PM0814 a fake for _clock can't implement IClock.Buffer: it returns a Span<int>, which a fake can't hold; wire IClock instead")]
    [InlineData("static abstract IClock Create();", "PM0814 a fake for _clock can't implement IClock.Create: it is static; wire IClock instead")]
    [InlineData("T Read<T>();", "PM0814 a fake for _clock can't implement IClock.Read: it is generic; wire IClock instead")]
    [InlineData("void Read(out int ticks);", "PM0814 a fake for _clock can't implement IClock.Read: it takes 'ticks' by reference; wire IClock instead")]
    [InlineData("ref int Ticks();", "PM0814 a fake for _clock can't implement IClock.Ticks: it returns by reference; wire IClock instead")]
    [InlineData("ref readonly int Ticks();", "PM0814 a fake for _clock can't implement IClock.Ticks: it returns by reference; wire IClock instead")]
    [InlineData("int Read(System.Span<int> buffer);", "PM0814 a fake for _clock can't implement IClock.Read: 'buffer' is a Span<int>, which a fake can't record; wire IClock instead")]
    [InlineData("unsafe int Read(int* ticks);", "PM0814 a fake for _clock can't implement IClock.Read: 'ticks' is an int*, which a fake can't record; wire IClock instead")]
    [InlineData("unsafe int Read(delegate*<int> tick);", "PM0814 a fake for _clock can't implement IClock.Read: 'tick' is a delegate*<int>, which a fake can't record; wire IClock instead")]
    [InlineData("System.ReadOnlySpan<char> Zone();", "PM0814 a fake for _clock can't implement IClock.Zone: it returns a ReadOnlySpan<char>, which a fake can't hold; wire IClock instead")]
    public void A_member_a_fake_cant_answer_stops_the_fake(string member, string message)
    {
        var shape = Shape("public interface IClock { " + member + " }");

        var output = FakeEmitter.Emit(new FakeSpec(null, "Fake", "_clock", shape, EquatableArray<FakeAnswer>.Empty));

        Assert.Null(output.Source);
        Assert.Equal([message], output.Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }

    [Fact]
    public void A_Given_cant_give_a_value_to_a_member_that_returns_nothing()
    {
        var shape = Generated.Shape<IPayments>("_payments");

        var output = Generated.Emit(shape, "_payments", Generated.Given(shape, "Refund", "true", "\"card\""), Generated.Given(shape, "Ping", "1"));

        Assert.Null(output.Source);
        Assert.Equal(
            [
                "PM0815 _payments.Refund(\"card\") returns nothing, so a Given can't give it a value",
                "PM0815 _payments.Ping() returns nothing, so a Given can't give it a value",
            ],
            output.Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }

    [Fact]
    public void The_same_call_given_twice_is_refused()
    {
        var shape = Generated.Shape<IInventory>("_inventory");

        var output = Generated.Emit(
            shape,
            "_inventory",
            Generated.Given(shape, "Stock", "0", "\"tea\""),
            Generated.Given(shape, "Stock", "1", "\"mug\""),
            Generated.Given(shape, "Stock", "5", "\"tea\""));

        Assert.Equal(
            ["PM0816 _inventory.Stock(\"tea\") is given twice, as 0 and 5; keep one"],
            output.Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }

    [Fact]
    public void Echoed_condition_text_is_bounded()
    {
        var shape = Generated.Shape<IInventory>("_inventory");
        var item = "\"" + new string('x', 70) + "\"";

        var output = Generated.Emit(shape, "_inventory", Generated.Given(shape, "Stock", "0", item), Generated.Given(shape, "Stock", "1", item));

        Assert.Equal(
            [$"PM0816 _inventory.Stock(\"{new string('x', 52)}… is given twice, as 0 and 1; keep one"],
            output.Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }

    [Fact]
    public void Reading_a_shape_stops_when_the_build_is_cancelled()
    {
        var service = Sources.Compile("public interface IClock { int Ticks(); }").GetTypeByMetadataName("IClock")!;

        _ = Assert.Throws<OperationCanceledException>(() => FakeShape.Read(service, "_clock", new CancellationToken(canceled: true)));
    }

    [Fact]
    public void The_same_interface_gives_an_equal_shape_so_the_generator_can_cache_it()
    {
        Assert.Equal(Generated.Shape<IPayments>("_payments"), Generated.Shape<IPayments>("_payments"));
        Assert.Equal(
            ["M:Proofmark.Generator.Tests.Fakes.IInventory.Stock(System.String)", "M:Proofmark.Generator.Tests.Fakes.IInventory.Reserve(System.String,System.Int32)"],
            Generated.Shape<IInventory>("_inventory").Members.Select(member => member.Key));
    }

    [Theory]
    [InlineData("System.Threading.Tasks.Task<int> Read();", "TaskOf int")]
    [InlineData("System.Threading.Tasks.ValueTask<int> Read();", "ValueTaskOf int")]
    [InlineData("System.Threading.Tasks.Task Read();", "Task void")]
    [InlineData("System.Threading.Tasks.ValueTask Read();", "ValueTask void")]
    [InlineData("Mine.Task Read();", "Value global::Mine.Task")]
    [InlineData("Mine.Task<int> Read();", "Value global::Mine.Task<int>")]
    public void Only_the_system_task_types_are_awaited(string member, string answered)
    {
        var shape = Shape("namespace Mine { public class Task { } public class Task<T> { } }\npublic interface IClock { " + member + " }");

        var read = Assert.Single(shape.Members);
        Assert.Equal(answered, $"{read.Return} {read.AnswerType}");
    }

    private static FakeShape Shape(string source) =>
        FakeShape.Read(Sources.Compile(source).GetTypeByMetadataName("IClock")!, "_clock", CancellationToken.None);
}
