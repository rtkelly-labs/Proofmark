using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Proofmark.Values;

namespace Proofmark.Backends.Protocol;

/// <summary>
/// The JSON a value crosses as (docs/18-backends.md). A string, a truth, <c>null</c> and a list are JSON's own; any other
/// value is an object with one tag, and a number is text, so no language's JSON reader rounds it.
/// <code>
/// 5 ──▶ {"int":"5"}     5u ──▶ {"uint":"5"}     1.5 ──▶ {"double":"1.5"}     b"hi" ──▶ {"bytes":"aGk="}
/// {"a": 1} ──▶ {"map":[["a",{"int":"1"}]]}      x => x + 1 ──▶ {"function":"f1","arity":1}
/// a cart ──▶ {"object":"o1","type":"shop.Cart","view":{"map":[["total",{"int":"3"}]]}}
/// </code>
/// </summary>
internal static class Wire
{
    /// <summary>The deepest a message nests, the value model's own bound and the message around it.</summary>
    private const int MaxDepth = 512;

    private static readonly JsonWriterOptions Writing = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = MaxDepth };

    /// <summary>A message with one property per part, on one line.</summary>
    public static string Message(Action<Utf8JsonWriter> parts)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, Writing))
        {
            writer.WriteStartObject();
            parts(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Reads a message; null when it is no JSON object.</summary>
    public static JsonElement? Read(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = MaxDepth });
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Writes a value; null is an optional argument left out.</summary>
    public static void Write(Utf8JsonWriter writer, HostValue? value)
    {
        switch (value)
        {
            case null:
                writer.WriteStartObject();
                writer.WriteBoolean("absent", true);
                writer.WriteEndObject();
                break;
            case CelValue cel:
                Write(writer, cel.Value);
                break;
            case ListValue list:
                List(writer, list.Items);
                break;
            case MapValue map:
                Map(writer, map.Entries);
                break;
            case ObjectValue o:
                Tag(writer, "object", o.Id);
                break;
            default:
                var closure = ((FunctionValue)value).Closure;
                writer.WriteStartObject();
                writer.WriteString("function", closure.Id);
                if (closure.Arity is { } arity)
                {
                    writer.WriteNumber("arity", arity);
                }

                writer.WriteEndObject();
                break;
        }
    }

    private static void Write(Utf8JsonWriter writer, Value value)
    {
        switch (value)
        {
            case BoolValue truth:
                writer.WriteBooleanValue(truth.Truth);
                break;
            case StringValue text:
                writer.WriteStringValue(text.Text);
                break;
            case IntValue number:
                Tag(writer, "int", number.Number.ToString(CultureInfo.InvariantCulture));
                break;
            case UintValue number:
                Tag(writer, "uint", number.Number.ToString(CultureInfo.InvariantCulture));
                break;
            case DoubleValue number:
                Tag(writer, "double", number.Number.ToString("R", CultureInfo.InvariantCulture));
                break;
            case BytesValue bytes:
                Tag(writer, "bytes", Convert.ToBase64String([.. bytes.Bytes]));
                break;
            case Values.ListValue list:
                List(writer, [.. list.Items.Select(static item => new CelValue(item))]);
                break;
            case Values.MapValue map:
                Map(writer, [.. map.Entries.Select(static entry => new KeyValuePair<HostValue, HostValue>(new CelValue(entry.Key), new CelValue(entry.Value)))]);
                break;
            case TimestampValue:
                Tag(writer, "timestamp", ((StringValue)ValueOperations.ToText(value)).Text);
                break;
            case DurationValue:
                Tag(writer, "duration", ((StringValue)ValueOperations.ToText(value)).Text);
                break;
            case { Kind: ValueKind.Null }:
                writer.WriteNullValue();
                break;
            default:
                throw new ClaimRefusedException("PM1009", $"{Excerpt.Of(value.ToString()!)} has no value in another language; pass a number, text, a list, a map, a time or an object");
        }
    }

    private static void Tag(Utf8JsonWriter writer, string tag, string text)
    {
        writer.WriteStartObject();
        writer.WriteString(tag, text);
        writer.WriteEndObject();
    }

    private static void List(Utf8JsonWriter writer, IReadOnlyList<HostValue> items)
    {
        writer.WriteStartArray();
        foreach (var item in items)
        {
            Write(writer, item);
        }

        writer.WriteEndArray();
    }

    private static void Map(Utf8JsonWriter writer, IReadOnlyList<KeyValuePair<HostValue, HostValue>> entries)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("map");
        foreach (var (key, value) in entries)
        {
            writer.WriteStartArray();
            Write(writer, key);
            Write(writer, value);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>The value <paramref name="json"/> encodes; <see cref="FormatException"/> says what is wrong when it encodes none.</summary>
    /// <param name="json">The JSON.</param>
    /// <param name="function">The function a handle names, which only the engine made.</param>
    public static HostValue Value(JsonElement json, Func<string, HostValue?> function)
    {
        switch (json.ValueKind)
        {
            case JsonValueKind.Null:
                return CelValue.Null;
            case JsonValueKind.True:
            case JsonValueKind.False:
                return new CelValue(Values.Value.Of(json.GetBoolean()));
            case JsonValueKind.String:
                return new CelValue(Values.Value.Of(json.GetString()));
            case JsonValueKind.Array:
                return HostValue.List([.. json.EnumerateArray().Select(item => Value(item, function))]);
            case JsonValueKind.Object when json.EnumerateObject().FirstOrDefault() is { Value.ValueKind: not JsonValueKind.Undefined } tag:
                return Tagged(json, tag.Name, tag.Value, function);
            default:
                throw new FormatException($"{Excerpt.Of(json.GetRawText())} encodes no value; a number is {{\"int\":\"5\"}} or {{\"double\":\"1.5\"}}");
        }
    }

    private static HostValue Tagged(JsonElement json, string tag, JsonElement body, Func<string, HostValue?> function)
    {
        var text = body.ValueKind == JsonValueKind.String ? body.GetString()! : null;
        switch (tag)
        {
            case "int" when long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number):
                return new CelValue(Values.Value.Of(number));
            case "uint" when ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number):
                return new CelValue(Values.Value.Of(number));
            case "double" when Double(text) is { } number:
                return new CelValue(Values.Value.Of(number));
            case "bytes" when text is not null && Bytes(text) is { } bytes:
                return new CelValue(Values.Value.OfBytes(bytes));
            case "timestamp" when text is not null && ValueOperations.ToTimestamp(Values.Value.Of(text)) is TimestampValue time:
                return new CelValue(time);
            case "duration" when text is not null && ValueOperations.ToDuration(Values.Value.Of(text)) is DurationValue time:
                return new CelValue(time);
            case "map" when body.ValueKind == JsonValueKind.Array && body.EnumerateArray().All(static entry => entry.ValueKind == JsonValueKind.Array && entry.GetArrayLength() == 2):
                var map = HostValue.Map([.. body.EnumerateArray().Select(entry => new KeyValuePair<HostValue, HostValue>(Value(entry[0], function), Value(entry[1], function)))]);
                return map is CelValue { Value: ErrorValue error } ? throw new FormatException(error.Message) : map;
            case "function" when text is not null && function(text) is { } known:
                return known;
            case "object" when text is not null && json.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String:
                return new ObjectValue(text, type.GetString()!, json.TryGetProperty("view", out var view) ? Value(view, function) : null);
            default:
                throw new FormatException($"{Excerpt.Of(json.GetRawText())} encodes no value; its tag is int, uint, double, bytes, map, timestamp, duration, object or function, and a number is text");
        }
    }

    /// <summary>A double, which languages spell apart only at the infinities and NaN.</summary>
    private static double? Double(string? text) => text switch
    {
        "NaN" => double.NaN,
        "Infinity" => double.PositiveInfinity,
        "-Infinity" => double.NegativeInfinity,
        _ => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null,
    };

    private static byte[]? Bytes(string text)
    {
        var bytes = new byte[text.Length];
        return Convert.TryFromBase64String(text, bytes, out var written) ? bytes[..written] : null;
    }
}
