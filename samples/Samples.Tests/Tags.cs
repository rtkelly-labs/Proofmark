// The vocabulary the samples' claims use, registered as a consumer registers it: each class's public static members
// become names a claim can write (Pending, Pay, Gbp(1, 50), Seconds(90)). Nothing else is needed: every claim in the
// samples' doc comments becomes a test.
[assembly: Proofmark.Testing.ProofmarkFunctions(
    typeof(Samples.Tests.OrderTags),
    typeof(Money.Money),
    typeof(Samples.Tests.DurationTags),
    typeof(Samples.Tests.SequenceTags))]

namespace Samples.Tests
{
    /// <summary>An order's statuses and events, by name.</summary>
    public static class OrderTags
    {
        public static Orders.OrderStatus Pending => Orders.OrderStatus.Pending;

        public static Orders.OrderStatus Paid => Orders.OrderStatus.Paid;

        public static Orders.OrderStatus Shipped => Orders.OrderStatus.Shipped;

        public static Orders.OrderStatus Cancelled => Orders.OrderStatus.Cancelled;

        public static Orders.OrderEvent Pay => Orders.OrderEvent.Pay;

        public static Orders.OrderEvent Ship => Orders.OrderEvent.Ship;

        public static Orders.OrderEvent Cancel => Orders.OrderEvent.Cancel;
    }

    /// <summary>What parsing a duration gives, by name.</summary>
    public static class DurationTags
    {
        public static Durations.Parsed Seconds(int value) => new Durations.Parsed.Seconds(value);

        public static Durations.Parsed Failed(int column, string message) => new Durations.Parsed.Failed(column, message);
    }

    /// <summary>An empty sequence of a closed type: a bare [] never says what its items are (PM0527).</summary>
    public static class SequenceTags
    {
        public static int[] Empty => [];
    }
}
