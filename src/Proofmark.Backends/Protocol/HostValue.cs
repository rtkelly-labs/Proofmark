using Proofmark.Values;

namespace Proofmark.Backends.Protocol;

/// <summary>
/// A value as claims hold it while a backend runs them: a CEL value, or one only the backend's language can hold, which
/// stays there and crosses as a handle.
/// </summary>
internal abstract record HostValue
{
    /// <summary>A list, which is plain CEL when every item is.</summary>
    public static HostValue List(IReadOnlyList<HostValue> items) =>
        items.All(static item => item is CelValue)
            ? new CelValue(Value.List(items.Select(static item => ((CelValue)item).Value)))
            : new ListValue(items);

    /// <summary>A map, which is plain CEL when every key and value is.</summary>
    public static HostValue Map(IReadOnlyList<KeyValuePair<HostValue, HostValue>> entries) =>
        entries.All(static entry => entry is { Key: CelValue, Value: CelValue })
            ? new CelValue(Value.Map(entries.Select(static entry => new KeyValuePair<Value, Value>(((CelValue)entry.Key).Value, ((CelValue)entry.Value).Value))))
            : new MapValue(entries);

    /// <summary>
    /// The value as CEL sees it, which is what an outcome's operators and macros read: an object is the fields its
    /// backend shows, and one that shows none, or a function, is an error value.
    /// </summary>
    public Value ToCel() => this switch
    {
        CelValue cel => cel.Value,
        ListValue list => Value.List(list.Items.Select(static item => item.ToCel())),
        MapValue map => Value.Map(map.Entries.Select(static entry => new KeyValuePair<Value, Value>(entry.Key.ToCel(), entry.Value.ToCel()))),
        ObjectValue { View: { } view } => view.ToCel(),
        ObjectValue o => Value.Error("PM1009", $"{o.Type} shows no fields, so CEL can't read it; call one of its members"),
        _ => Value.Error("PM1009", "a function is no CEL value"),
    };

    /// <summary>The value as a message shows it: <c>[1, 2]</c>, <c>Counter {"count": 3}</c>, <c>a function</c>.</summary>
    public string Show() => this switch
    {
        CelValue cel => cel.Value.ToString()!,
        ListValue list => $"[{string.Join(", ", list.Items.Select(static item => item.Show()))}]",
        MapValue map => $"{{{string.Join(", ", map.Entries.Select(static entry => $"{entry.Key.Show()}: {entry.Value.Show()}"))}}}",
        ObjectValue o => o.View is null ? o.Type : $"{o.Type} {o.View.Show()}",
        _ => "a function",
    };
}

/// <summary>A CEL value, which crosses whole.</summary>
internal sealed record CelValue(Value Value) : HostValue
{
    /// <summary>CEL's <c>null</c>.</summary>
    public static CelValue Null { get; } = new(Value.Null);
}

/// <summary>A list holding something that is no CEL value.</summary>
internal sealed record ListValue(IReadOnlyList<HostValue> Items) : HostValue;

/// <summary>A map holding something that is no CEL value.</summary>
internal sealed record MapValue(IReadOnlyList<KeyValuePair<HostValue, HostValue>> Entries) : HostValue;

/// <summary>An object that stays in the backend.</summary>
/// <param name="Id">The backend's handle for it, good until the claim ends.</param>
/// <param name="Type">Its type's name, as the backend binds it: <c>shop.Cart</c>.</param>
/// <param name="View">Its fields, for CEL and messages; null when the backend shows none.</param>
internal sealed record ObjectValue(string Id, string Type, HostValue? View) : HostValue;

/// <summary>A function the claim passes: a lambda or a stand-in, which the backend calls back.</summary>
internal sealed record FunctionValue(Closure Closure) : HostValue;

/// <summary>What a passed function is: its handle, how many arguments it takes, and what it gives for them.</summary>
/// <param name="Id">The handle the backend calls it by.</param>
/// <param name="Arity">How many arguments it takes; null for a stand-in whose parameter type names none.</param>
/// <param name="Invoke">What it gives for its arguments.</param>
internal sealed record Closure(string Id, int? Arity, Func<IReadOnlyList<HostValue>, HostValue> Invoke);
