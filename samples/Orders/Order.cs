namespace Orders;

/// <summary>Where an order is in its life.</summary>
public enum OrderStatus
{
    /// <summary>Placed, not yet paid.</summary>
    Pending,

    /// <summary>Paid, not yet shipped.</summary>
    Paid,

    /// <summary>On its way; it can no longer be cancelled.</summary>
    Shipped,

    /// <summary>Cancelled before it shipped.</summary>
    Cancelled,
}

/// <summary>What can happen to an order.</summary>
public enum OrderEvent
{
    /// <summary>The customer pays.</summary>
    Pay,

    /// <summary>The warehouse ships it.</summary>
    Ship,

    /// <summary>The customer or the shop cancels it.</summary>
    Cancel,
}

/// <summary>An order's lifecycle: pending, then paid, then shipped; it can be cancelled until it ships.</summary>
public static class OrderFlow
{
    /// <summary>Moves an order on by one event, or refuses an event its status doesn't allow.</summary>
    /// <code>
    /// Pending -- Apply(Pay) --> Paid
    /// Paid -- Apply(Ship) --> Shipped
    /// Pending -- Apply(Cancel) --> Cancelled
    /// Paid -- Apply(Cancel) --> Cancelled
    /// Pending -- Apply(Ship) --> throws InvalidOperationException    an unpaid order never ships
    /// Shipped -- Apply(Cancel) --> throws InvalidOperationException    too late to cancel
    /// Cancelled -- Apply(Pay) --> throws InvalidOperationException
    /// </code>
    public static OrderStatus Apply(this OrderStatus status, OrderEvent next) => (status, next) switch
    {
        (OrderStatus.Pending, OrderEvent.Pay) => OrderStatus.Paid,
        (OrderStatus.Paid, OrderEvent.Ship) => OrderStatus.Shipped,
        (OrderStatus.Pending or OrderStatus.Paid, OrderEvent.Cancel) => OrderStatus.Cancelled,
        _ => throw new InvalidOperationException($"a {status} order can't take {next}"),
    };

    /// <summary>Replays an order's events from the start: every order begins pending.</summary>
    /// <code>
    /// [] -- Replay() --> Pending
    /// [Pay, Ship] -- Replay() --> Shipped
    /// [Pay, Cancel] -- Replay() --> Cancelled
    /// [Ship] -- Replay() --> throws InvalidOperationException
    /// </code>
    public static OrderStatus Replay(params OrderEvent[] events) => events.Aggregate(OrderStatus.Pending, Apply);

    /// <summary>Whether an order in this status can still be cancelled.</summary>
    /// <code>
    /// Pending -- CanCancel() --> true
    /// Paid -- CanCancel() --> true
    /// Shipped -- CanCancel() --> false
    /// Cancelled -- CanCancel() --> false
    /// </code>
    public static bool CanCancel(this OrderStatus status) => status is OrderStatus.Pending or OrderStatus.Paid;

    /// <summary>Applies an event and tells the customer the new status; a refused event tells no one.</summary>
    /// <code>
    /// Pending -- Notify(Pay, tell) --> tell(Paid) runs
    /// Paid -- Notify(Ship, tell) --> Shipped
    /// Pending -- Notify(Ship, tell) --> throws InvalidOperationException    (tell not called)
    /// </code>
    public static OrderStatus Notify(this OrderStatus status, OrderEvent next, Action<OrderStatus> tell)
    {
        var moved = status.Apply(next);
        tell(moved);
        return moved;
    }
}
