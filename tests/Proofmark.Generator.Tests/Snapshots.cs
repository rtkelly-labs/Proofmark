using Proofmark.Testing;
using Proofmark.Testing.Fakes;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>The runtime helpers snapshot the collections callers give them.</summary>
public sealed class Snapshots
{
    [Fact]
    public void A_call_log_copies_arguments_and_exposes_read_only_snapshots()
    {
        var log = new CallLog();
        object?[] arguments = [1];
        var call = log.Record("f", arguments);
        arguments[0] = 2;

        Assert.Equal([1], call.Arguments);
        Assert.True(call.Arguments is ICollection<object?> { IsReadOnly: true });
        Assert.True(log.Calls is ICollection<RecordedCall> { IsReadOnly: true });
        Assert.True(log.CallsTo("f") is ICollection<RecordedCall> { IsReadOnly: true });
    }

    [Fact]
    public void A_fake_record_copies_conditions_and_call_arguments()
    {
        var conditions = new[] { new FakeCondition("Stock", "Stock(\"tea\")") };
        var fake = new FakeRecord("_inventory", conditions);
        conditions[0] = new FakeCondition("Other", "Other()");
        object?[] arguments = ["mug"];
        var call = fake.Record("Stock", arguments);
        arguments[0] = "tea";

        Assert.Equal(["mug"], call.Arguments);
        Assert.Equal("Stock", Assert.Single(fake.Conditions).Member);
        Assert.True(call.Arguments is ICollection<object?> { IsReadOnly: true });
        Assert.True(fake.Conditions is ICollection<FakeCondition> { IsReadOnly: true });
    }

    [Fact]
    public void Registered_function_types_are_copied()
    {
        var types = new[] { typeof(CallLog) };
        var attribute = new ProofmarkFunctionsAttribute(types);
        types[0] = typeof(string);

        Assert.Equal([typeof(CallLog)], attribute.Types);
        Assert.True(attribute.Types is ICollection<Type> { IsReadOnly: true });
    }
}
