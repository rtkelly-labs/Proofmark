using System.Collections;
using System.Globalization;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Wkt = Google.Protobuf.WellKnownTypes;
using Proofmark.Values;
using CelValue = Proofmark.Values.Value;
using ProtoValue = Google.Protobuf.WellKnownTypes.Value;
using ProtoListValue = Google.Protobuf.WellKnownTypes.ListValue;

namespace Spike;

/// <summary>
/// How a message becomes a Proofmark value. Proofmark.Cel has no object value, so a message has to become a map,
/// and a map can't both answer <c>has()</c> by presence and read an unset field as its default.
/// </summary>
public enum Representation
{
    /// <summary>Every field, unset ones as their defaults: default reads work, <c>has()</c> is always true.</summary>
    AllFields,

    /// <summary>Only the fields that are set: <c>has()</c> works, reading an unset field is "no such key".</summary>
    PresentOnly,
}

/// <summary>A throwaway, descriptor-driven adapter between protobuf messages and Proofmark values.</summary>
public static class Adapter
{
    private const int MaxDefaultDepth = 2;

    public static CelValue ToValue(IMessage message, Representation representation, int depth = 0)
    {
        switch (message.Descriptor.FullName)
        {
            case "google.protobuf.Any":
                return ToValue(((Wkt.Any)message).Unpack(Catalog.Registry) ?? throw new InvalidOperationException("unknown Any type"), representation, depth);
            case "google.protobuf.Struct":
            case "google.protobuf.Value":
            case "google.protobuf.ListValue":
                return FromJson(message);
            case "google.protobuf.Timestamp":
                var t = (Wkt.Timestamp)message;
                return t.Nanos is < 0 or > 999_999_999 || t.Seconds is < -62135596800 or > 253402300799
                    ? CelValue.Error("PM0301", "the timestamp is out of range")
                    : CelValue.Timestamp(t.Seconds, t.Nanos);
            case "google.protobuf.Duration":
                var d = (Wkt.Duration)message;
                return d.Nanos is < -999_999_999 or > 999_999_999 || (d.Seconds > 0 && d.Nanos < 0) || (d.Seconds < 0 && d.Nanos > 0)
                    || d.Seconds is < -315576000000 or > 315576000000
                    ? CelValue.Error("PM0301", "the duration is out of range")
                    : CelValue.Duration(d.Seconds, d.Nanos);
            case var name when IsWrapper(name):
                var field = message.Descriptor.FindFieldByName("value");
                return Scalar(field, field.Accessor.GetValue(message));
        }

        var entries = new List<KeyValuePair<CelValue, CelValue>>();
        foreach (var field in message.Descriptor.Fields.InDeclarationOrder())
        {
            if (representation == Representation.PresentOnly && !IsSet(field, message))
            {
                continue;
            }

            if (representation == Representation.AllFields && depth >= MaxDefaultDepth && field.FieldType == FieldType.Message && !IsSet(field, message))
            {
                continue;
            }

            entries.Add(new(CelValue.Of(field.Name), FieldValue(field, field.Accessor.GetValue(message), representation, depth)));
        }

        return CelValue.Map(entries);
    }

    /// <summary>What <c>has()</c> needs: presence where the field tracks it, otherwise "not the default".</summary>
    public static bool IsSet(FieldDescriptor field, IMessage message)
    {
        var raw = field.Accessor.GetValue(message);
        if (field.IsRepeated)
        {
            return ((ICollection)raw).Count > 0;
        }

        if (field.HasPresence)
        {
            return field.Accessor.HasValue(message);
        }

        return raw switch
        {
            null => false,
            string s => s.Length > 0,
            ByteString b => b.Length > 0,
            bool b => b,
            _ when field.FieldType == FieldType.Enum => Convert.ToInt32(raw, CultureInfo.InvariantCulture) != 0,
            IConvertible c => c.ToDouble(CultureInfo.InvariantCulture) != 0,
            _ => true,
        };
    }

    private static CelValue FieldValue(FieldDescriptor field, object? raw, Representation representation, int depth)
    {
        if (field.IsMap)
        {
            var key = field.MessageType.FindFieldByNumber(1);
            var value = field.MessageType.FindFieldByNumber(2);
            var entries = new List<KeyValuePair<CelValue, CelValue>>();
            foreach (DictionaryEntry entry in (IDictionary)raw!)
            {
                entries.Add(new(Single(key, entry.Key, representation, depth), Single(value, entry.Value, representation, depth)));
            }

            return CelValue.Map(entries);
        }

        if (field.IsRepeated)
        {
            return CelValue.List(((IList)raw!).Cast<object?>().Select(item => Single(field, item, representation, depth)).ToList());
        }

        return Single(field, raw, representation, depth);
    }

    private static CelValue Single(FieldDescriptor field, object? raw, Representation representation, int depth)
    {
        if (field.FieldType != FieldType.Message)
        {
            return Scalar(field, raw);
        }

        // C# surfaces a wrapper field as a nullable scalar: unset is null, which is exactly CEL's reading.
        if (IsWrapper(field.MessageType.FullName))
        {
            return raw is null ? CelValue.Null : Scalar(field.MessageType.FindFieldByName("value"), raw);
        }

        if (raw is IMessage message)
        {
            return ToValue(message, representation, depth + 1);
        }

        // An unset message field reads as its type's default, except the JSON value and Any, which read as null.
        return field.MessageType.FullName switch
        {
            "google.protobuf.Value" or "google.protobuf.Any" => CelValue.Null,
            _ => ToValue(Catalog.New(field.MessageType), representation, depth + 1),
        };
    }

    private static CelValue Scalar(FieldDescriptor field, object? raw) => field.FieldType switch
    {
        FieldType.Int32 or FieldType.SInt32 or FieldType.SFixed32 => CelValue.Of((long)(int)raw!),
        FieldType.Int64 or FieldType.SInt64 or FieldType.SFixed64 => CelValue.Of((long)raw!),
        FieldType.UInt32 or FieldType.Fixed32 => CelValue.Of((ulong)(uint)raw!),
        FieldType.UInt64 or FieldType.Fixed64 => CelValue.Of((ulong)raw!),
        FieldType.Float => CelValue.Of((double)(float)raw!),
        FieldType.Double => CelValue.Of((double)raw!),
        FieldType.Bool => CelValue.Of((bool)raw!),
        FieldType.String => CelValue.Of((string)raw!),
        FieldType.Bytes => CelValue.OfBytes(((ByteString)raw!).ToByteArray()),
        FieldType.Enum => CelValue.Of((long)Convert.ToInt32(raw, CultureInfo.InvariantCulture)),
        _ => throw new NotSupportedException(field.FieldType.ToString()),
    };

    private static CelValue FromJson(IMessage message) => message switch
    {
        Wkt.Struct s => CelValue.Map(s.Fields.Select(f => new KeyValuePair<CelValue, CelValue>(CelValue.Of(f.Key), FromJson(f.Value)))),
        ProtoListValue l => CelValue.List(l.Values.Select(FromJson).ToList()),
        ProtoValue v => v.KindCase switch
        {
            ProtoValue.KindOneofCase.NumberValue => CelValue.Of(v.NumberValue),
            ProtoValue.KindOneofCase.StringValue => CelValue.Of(v.StringValue),
            ProtoValue.KindOneofCase.BoolValue => CelValue.Of(v.BoolValue),
            ProtoValue.KindOneofCase.StructValue => FromJson(v.StructValue),
            ProtoValue.KindOneofCase.ListValue => FromJson(v.ListValue),
            _ => CelValue.Null,
        },
        _ => throw new NotSupportedException(message.Descriptor.FullName),
    };

    public static bool IsWrapper(string fullName) => fullName is "google.protobuf.BoolValue" or "google.protobuf.Int32Value"
        or "google.protobuf.Int64Value" or "google.protobuf.UInt32Value" or "google.protobuf.UInt64Value"
        or "google.protobuf.FloatValue" or "google.protobuf.DoubleValue" or "google.protobuf.StringValue" or "google.protobuf.BytesValue";

    // ---- Proofmark values into fields: what a NewObject(type, fields) seam would do ----

    /// <summary>Sets a field from a Proofmark value (or a literal message), following CEL's conversions.</summary>
    public static void Set(IMessage message, FieldDescriptor field, CelValue value, IMessage? literal)
    {
        if (value.Kind == ValueKind.Null && literal is null && !field.IsRepeated && field.FieldType == FieldType.Message)
        {
            if (field.MessageType.FullName == "google.protobuf.Value")
            {
                field.Accessor.SetValue(message, new ProtoValue { NullValue = Wkt.NullValue.NullValue });
            }
            else
            {
                field.Accessor.Clear(message);
            }

            return;
        }

        if (field.IsMap)
        {
            var map = (IDictionary)field.Accessor.GetValue(message);
            var key = field.MessageType.FindFieldByNumber(1);
            var element = field.MessageType.FindFieldByNumber(2);
            foreach (var entry in ((MapValue)value).Entries)
            {
                if (Element(element, entry.Value, null) is { } item)
                {
                    map[Element(key, entry.Key, null)!] = item;
                }
            }

            return;
        }

        if (field.IsRepeated)
        {
            var list = (IList)field.Accessor.GetValue(message);
            foreach (var item in ((Proofmark.Values.ListValue)value).Items)
            {
                if (Element(field, item, null) is { } element)
                {
                    list.Add(element);
                }
            }

            return;
        }

        field.Accessor.SetValue(message, Element(field, value, literal) ?? throw new InvalidOperationException($"{field.Name} can't be null"));
    }

    /// <summary>One element in a field's CLR shape; null means "pruned" (a null wrapper, timestamp or duration).</summary>
    private static object? Element(FieldDescriptor field, CelValue value, IMessage? literal)
    {
        if (value is ErrorValue error)
        {
            throw new InvalidOperationException(error.Message);
        }

        if (field.FieldType != FieldType.Message)
        {
            return ScalarIn(field, value);
        }

        var type = field.MessageType.FullName;
        if (value.Kind == ValueKind.Null && literal is null)
        {
            return type switch
            {
                "google.protobuf.Value" => new ProtoValue { NullValue = Wkt.NullValue.NullValue },
                "google.protobuf.Any" => Wkt.Any.Pack(new ProtoValue { NullValue = Wkt.NullValue.NullValue }),
                _ => null,
            };
        }

        if (IsWrapper(type))
        {
            return ScalarIn(field.MessageType.FindFieldByName("value"), literal is null ? value : ToValue(literal, Representation.AllFields));
        }

        return type switch
        {
            "google.protobuf.Any" => Wkt.Any.Pack(literal ?? Message(value)),
            "google.protobuf.Value" => literal is null ? Json(value) : JsonParser.Default.Parse<ProtoValue>(JsonFormatter.Default.Format(literal)),
            "google.protobuf.Struct" => ((ProtoValue)Json(value)).StructValue ?? throw new InvalidOperationException("not a map"),
            "google.protobuf.ListValue" => ((ProtoValue)Json(value)).ListValue ?? throw new InvalidOperationException("not a list"),
            "google.protobuf.Timestamp" or "google.protobuf.Duration" => literal ?? Message(value),
            _ when literal?.Descriptor == field.MessageType => literal,
            _ => throw new InvalidOperationException($"{field.Name} wants a {type}"),
        };
    }

    private static object ScalarIn(FieldDescriptor field, CelValue value) => (field.FieldType, value) switch
    {
        (FieldType.Int32 or FieldType.SInt32 or FieldType.SFixed32, IntValue i) => checked((int)i.Number),
        (FieldType.Int64 or FieldType.SInt64 or FieldType.SFixed64, IntValue i) => i.Number,
        (FieldType.UInt32 or FieldType.Fixed32, UintValue u) => checked((uint)u.Number),
        (FieldType.UInt64 or FieldType.Fixed64, UintValue u) => u.Number,
        (FieldType.Float, DoubleValue d) => (float)d.Number,
        (FieldType.Double, DoubleValue d) => d.Number,
        (FieldType.Bool, BoolValue b) => b.Truth,
        (FieldType.String, StringValue s) => s.Text,
        (FieldType.Bytes, BytesValue b) => ByteString.CopyFrom(b.Bytes.ToArray()),
        (FieldType.Enum, IntValue i) => Probes.Enum(field.EnumType, checked((int)i.Number)),
        _ => throw new InvalidOperationException($"{field.Name} ({field.FieldType}) can't hold {value}"),
    };

    /// <summary>A Proofmark value as the message CEL packs it into for an Any.</summary>
    private static IMessage Message(CelValue value) => value switch
    {
        IntValue i => new Wkt.Int64Value { Value = i.Number },
        UintValue u => new Wkt.UInt64Value { Value = u.Number },
        DoubleValue d => new Wkt.DoubleValue { Value = d.Number },
        BoolValue b => new Wkt.BoolValue { Value = b.Truth },
        StringValue s => new Wkt.StringValue { Value = s.Text },
        BytesValue b => new Wkt.BytesValue { Value = ByteString.CopyFrom(b.Bytes.ToArray()) },
        TimestampValue t => new Wkt.Timestamp { Seconds = t.Seconds, Nanos = t.Nanos },
        DurationValue d => new Wkt.Duration { Seconds = d.Seconds, Nanos = d.Nanos },
        Proofmark.Values.ListValue => ((ProtoValue)Json(value)).ListValue,
        MapValue => ((ProtoValue)Json(value)).StructValue,
        _ => new ProtoValue { NullValue = Wkt.NullValue.NullValue },
    };

    /// <summary>A Proofmark value as a JSON <c>google.protobuf.Value</c>, following CEL's JSON conversion.</summary>
    private static IMessage Json(CelValue value) => value switch
    {
        { Kind: ValueKind.Null } => new ProtoValue { NullValue = Wkt.NullValue.NullValue },
        BoolValue b => new ProtoValue { BoolValue = b.Truth },
        IntValue i => Math.Abs((double)i.Number) <= 9007199254740991 ? new ProtoValue { NumberValue = i.Number } : new ProtoValue { StringValue = i.Number.ToString(CultureInfo.InvariantCulture) },
        UintValue u => u.Number <= 9007199254740991 ? new ProtoValue { NumberValue = u.Number } : new ProtoValue { StringValue = u.Number.ToString(CultureInfo.InvariantCulture) },
        DoubleValue d => new ProtoValue { NumberValue = d.Number },
        StringValue s => new ProtoValue { StringValue = s.Text },
        BytesValue b => new ProtoValue { StringValue = Convert.ToBase64String(b.Bytes.ToArray()) },
        TimestampValue or DurationValue => JsonParser.Default.Parse<ProtoValue>(JsonFormatter.Default.Format(Message(value))),
        Proofmark.Values.ListValue l => new ProtoValue { ListValue = new ProtoListValue { Values = { l.Items.Select(i => (ProtoValue)Json(i)) } } },
        MapValue m => new ProtoValue { StructValue = new Wkt.Struct { Fields = { m.Entries.ToDictionary(e => ((StringValue)e.Key).Text, e => (ProtoValue)Json(e.Value)) } } },
        _ => throw new InvalidOperationException($"{value} has no JSON form"),
    };
}
