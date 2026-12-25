using Proofmark.Backends.Protocol;
using Proofmark.Claims.Headers;
using Proofmark.Values;
using ListValue = Proofmark.Backends.Protocol.ListValue;
using MapValue = Proofmark.Backends.Protocol.MapValue;

namespace Proofmark.Backends.Binding;

/// <summary>An argument as a claim writes it: its label, if it has one, and its value.</summary>
internal sealed record Argument(string? Name, HostValue Value);

/// <summary>The overload a call's arguments fit, and the arguments in its parameters' order; null for one left out.</summary>
internal sealed record FittedCall(int Overload, HostSignature Signature, IReadOnlyList<HostValue?> Arguments);

/// <summary>
/// Which overload a claim's arguments fit, by one rule for every language: inputs and arguments fill the parameters in
/// order, a label names its parameter, and each value must be one its parameter's type takes. An <c>int</c> fits a
/// <c>uint</c> or a <c>double</c> parameter when no overload takes the <c>int</c> itself.
/// <code>
/// Add(a: int, b: int), Add(a: string, b: string)     2, 3 ──▶ the first     "a", "b" ──▶ the second
/// Scale(x: double)                                   2    ──▶ Scale(2.0)
/// </code>
/// </summary>
internal static class ArgumentFit
{
    private const int Exact = 3;
    private const int Converted = 2;
    private const int Unknown = 1;

    /// <summary>The one of <paramref name="considered"/> that fits best; PM1005 when none does, PM1006 when several do equally.
    /// <paramref name="documented"/> is whether the claim's header names the member, so it can name the overload too.</summary>
    public static FittedCall Fit(HostMember member, IReadOnlyList<Argument> arguments, IReadOnlyList<HostSignature> considered, bool documented)
    {
        FittedCall? best = null;
        var most = -1;
        var tied = false;
        string? refusal = null;
        for (var i = 0; i < member.Overloads.Count; i++)
        {
            var signature = member.Overloads[i];
            if (!considered.Any(each => ReferenceEquals(each, signature)))
            {
                continue;
            }

            if (Place(signature, arguments, out var score, out var why) is not { } placed)
            {
                refusal ??= why;
                continue;
            }

            tied = score == most || (tied && score < most);
            if (score > most)
            {
                most = score;
                best = new FittedCall(i, signature, placed);
            }
        }

        if (tied)
        {
            throw new ClaimRefusedException("PM1006", $"{Written(arguments)} fits more than one overload of {member.Name}: {Shown(member, considered)}; {(documented
                ? $"name the one the block documents, such as {Header(member, best!.Signature)}"
                : "only the member a block documents can be named with its types, so give it a value that one of them takes")}");
        }

        return best ?? throw new ClaimRefusedException("PM1005", refusal is null
            ? $"no overload of {member.Name} is one the header names; it has {Shown(member, member.Overloads.Where(static signature => !signature.Implementation))}"
            : $"{Written(arguments)} does not fit {Shown(member, considered)}: {refusal}");
    }

    /// <summary>Overloads as a message lists them: <c>Kit.add(a: int, b: int) -> int</c>.</summary>
    public static string Shown(HostMember member, IEnumerable<HostSignature> overloads) =>
        string.Join(" or ", overloads.Select(signature => $"{member.Name}({string.Join(", ", signature.Parameters)}) -> {signature.Result}"));

    /// <summary>The header that names an overload, <c>Pad.of(long)</c>, with a hole for a type a header can't write.</summary>
    public static string Header(HostMember member, HostSignature signature) =>
        $"{member.Name}({string.Join(", ", signature.Declared.Select(static parameter => parameter.Spelled.Append(parameter.Type.ToString()).FirstOrDefault(static type => ClaimTypeName.Parse(type, out _) is not null) ?? "_"))})";

    private static string Written(IReadOnlyList<Argument> arguments) =>
        $"({string.Join(", ", arguments.Select(static argument => $"{(argument.Name is null ? "" : $"{argument.Name}: ")}{Excerpt.Of(argument.Value.Show())}"))})";

    /// <summary>The arguments in the overload's order with how well they fit, or null and why they don't.</summary>
    private static List<HostValue?>? Place(HostSignature signature, IReadOnlyList<Argument> arguments, out int score, out string? refusal)
    {
        score = 0;
        refusal = null;
        var parameters = signature.Parameters;
        var variadic = parameters.Count > 0 && parameters[^1].Variadic;
        var single = variadic ? parameters.Count - 1 : parameters.Count;
        var placed = new HostValue?[single];
        var filled = new bool[single];
        var rest = new List<HostValue?>();
        foreach (var argument in arguments.Where(static argument => argument.Name is not null))
        {
            var at = -1;
            for (var i = 0; i < single; i++)
            {
                at = parameters[i].Name == argument.Name ? i : at;
            }

            if (at < 0 || filled[at])
            {
                refusal = at < 0 ? $"it has no parameter '{argument.Name}'" : $"'{argument.Name}' is given twice";
                return null;
            }

            filled[at] = true;
            placed[at] = argument.Value;
        }

        foreach (var argument in arguments.Where(static argument => argument.Name is null))
        {
            var at = Enumerable.Range(0, single).Where(i => !filled[i] && !parameters[i].Named).Append(-1).First();
            if (at >= 0)
            {
                filled[at] = true;
                placed[at] = argument.Value;
            }
            else if (variadic)
            {
                rest.Add(argument.Value);
            }
            else
            {
                refusal = $"it takes {single}, not {arguments.Count}";
                return null;
            }
        }

        for (var i = 0; i < single; i++)
        {
            if (!filled[i] && !parameters[i].Optional)
            {
                refusal = $"'{parameters[i].Name}' is missing";
                return null;
            }
        }

        for (var i = 0; i < single + rest.Count; i++)
        {
            var parameter = parameters[Math.Min(i, parameters.Count - 1)];
            var value = i < single ? placed[i] : rest[i - single];
            if (value is null)
            {
                continue;
            }

            if (Convert(value, parameter.Type) is not { } converted)
            {
                refusal = $"'{parameter.Name}' is {parameter.Shown}, not {Excerpt.Of(value.Show())}";
                return null;
            }

            score += converted.Score;
            if (i < single)
            {
                placed[i] = converted.Value;
            }
            else
            {
                rest[i - single] = converted.Value;
            }
        }

        // Fewer defaults filled in is a closer fit, as it is in the languages with both.
        score = (score * 2) + (filled.All(static given => given) ? 1 : 0);
        return [.. placed, .. rest];
    }

    /// <summary>The value as a type holds it, and how close the two are; null when the type doesn't take it.</summary>
    public static (HostValue Value, int Score)? Convert(HostValue value, HostType type)
    {
        if (type.Name == "dyn")
        {
            return (value, Unknown);
        }

        if (value is CelValue { Value.Kind: ValueKind.Null })
        {
            return type.Nullable ? (value, Unknown) : null;
        }

        return value switch
        {
            ObjectValue o => type.IsScalar || type.Name is "list" or "map" or "function" ? null : (value, o.Type == type.Name ? Exact : Unknown),
            FunctionValue { Closure.Arity: var arity } => type.Name == "function" && (type.Open || arity is null || arity == type.Arguments.Count) ? (value, Exact) : null,
            _ => type.Name switch
            {
                "list" => Items(value) is { } items ? List(items, type) : null,
                "map" => Entries(value) is { } entries ? Map(entries, type) : null,
                _ => Scalar(value, type.Name),
            },
        };
    }

    private static (HostValue, int)? Scalar(HostValue value, string type) => (type, (value as CelValue)?.Value) switch
    {
        ("int", IntValue) or ("uint", UintValue) or ("double", DoubleValue) or ("bool", BoolValue) or ("string", StringValue)
            or ("bytes", BytesValue) or ("timestamp", TimestampValue) or ("duration", DurationValue) => (value, Exact),
        ("int", UintValue { Number: <= long.MaxValue } n) => (new CelValue(Value.Of((long)n.Number)), Converted),
        ("uint", IntValue { Number: >= 0 } n) => (new CelValue(Value.Of((ulong)n.Number)), Converted),
        ("double", IntValue n) => (new CelValue(Value.Of((double)n.Number)), Converted),
        ("double", UintValue n) => (new CelValue(Value.Of((double)n.Number)), Converted),
        _ => null,
    };

    private static (HostValue, int)? List(IReadOnlyList<HostValue> items, HostType type)
    {
        var score = Exact;
        var converted = new List<HostValue>(items.Count);
        foreach (var item in items)
        {
            if (Convert(item, type.Open ? HostType.Dyn : type.Arguments[0]) is not { } fitted)
            {
                return null;
            }

            score = Math.Min(score, fitted.Score);
            converted.Add(fitted.Value);
        }

        return (HostValue.List(converted), score);
    }

    private static (HostValue, int)? Map(IReadOnlyList<KeyValuePair<HostValue, HostValue>> entries, HostType type)
    {
        var score = Exact;
        var converted = new List<KeyValuePair<HostValue, HostValue>>(entries.Count);
        foreach (var (key, value) in entries)
        {
            if (Convert(key, type.Open ? HostType.Dyn : type.Arguments[0]) is not { } name || Convert(value, type.Open ? HostType.Dyn : type.Arguments[1]) is not { } held)
            {
                return null;
            }

            score = Math.Min(score, Math.Min(name.Score, held.Score));
            converted.Add(new(name.Value, held.Value));
        }

        return (HostValue.Map(converted), score);
    }

    /// <summary>A list's items, whichever way it is held; null for any other value.</summary>
    public static IReadOnlyList<HostValue>? Items(HostValue value) => value switch
    {
        CelValue { Value: Values.ListValue list } => [.. list.Items.Select(static item => new CelValue(item))],
        ListValue list => list.Items,
        _ => null,
    };

    /// <summary>A map's entries, whichever way it is held; null for any other value.</summary>
    public static IReadOnlyList<KeyValuePair<HostValue, HostValue>>? Entries(HostValue value) => value switch
    {
        CelValue { Value: Values.MapValue map } => [.. map.Entries.Select(static entry => new KeyValuePair<HostValue, HostValue>(new CelValue(entry.Key), new CelValue(entry.Value)))],
        MapValue map => map.Entries,
        _ => null,
    };
}
