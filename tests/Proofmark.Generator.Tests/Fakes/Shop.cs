namespace Proofmark.Generator.Tests.Fakes;

// The interfaces the generated fakes implement. They live in the test assembly, so a fake compiled in memory can be
// called through them directly.

public interface IInventory
{
    int Stock(string item);

    bool Reserve(string item, int count);
}

public interface IPayments
{
    Task<string> Charge(string card, decimal amount);

    ValueTask<int> Balance(string card);

    Task Notify(string card);

    ValueTask Ping();

    void Refund(string card);
}

public interface IAuditLog
{
    int Count();
}

public interface IAudit : IAuditLog
{
    string? Last();

    void Log(string entry);

    string Describe() => "a default member is not faked";

    static string Kind() => "a static member is not faked";
}

public interface IClock
{
    DateTime Now { get; }

    string Zone { get; set; }

    string Label { get; init; }
}
