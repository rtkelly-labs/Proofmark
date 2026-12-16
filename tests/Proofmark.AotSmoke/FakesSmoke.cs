using Proofmark.Testing;
using Proofmark.Testing.Fakes;

namespace Proofmark.AotSmoke;

/// <summary>
/// A fake shaped as the generator writes one, used through Proofmark.Testing with NativeAOT: an answered call, an
/// uncovered call (PM0801), a not-called check (PM0804) and verification.
/// </summary>
internal static class FakesSmoke
{
    public static string? Run()
    {
        IInventory inventory = new InventoryFake();
        var calls = ((InventoryFake)inventory).Calls;
        if (inventory.Stock("tea") != 0)
        {
            return "Stock(\"tea\") did not answer 0";
        }

        var uncovered = Fails(() => inventory.Stock("mug"));
        if (uncovered != "PM0801 _inventory.Stock(\"mug\") has no Given; the conditions cover Stock(\"tea\")")
        {
            return "Unexpected uncovered-call message: " + uncovered;
        }

        var notCalled = Fails(() => calls.NotCalled("Stock"));
        if (notCalled != "PM0804 _inventory.Stock was called twice, with (\"tea\") and (\"mug\"); the scenario says it was not called")
        {
            return "Unexpected not-called message: " + notCalled;
        }

        var verified = Fails(calls.Verify);
        return verified == uncovered ? null : "Verify did not report the uncovered call: " + verified;
    }

    private static string? Fails(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (ClaimFailedException failure)
        {
            return failure.Message;
        }
    }

    private static string? Fails(Func<int> call) => Fails(() => { _ = call(); });

    internal interface IInventory
    {
        int Stock(string item);
    }

    private sealed class InventoryFake : IInventory
    {
        public FakeRecord Calls { get; } = new FakeRecord("_inventory", new FakeCondition("Stock", "Stock(\"tea\")"));

        int IInventory.Stock(string item)
        {
            var call = Calls.Record("Stock", [item]);
            if (EqualityComparer<string>.Default.Equals(item, "tea"))
            {
                return 0;
            }

            throw Calls.Uncovered(call);
        }
    }
}
