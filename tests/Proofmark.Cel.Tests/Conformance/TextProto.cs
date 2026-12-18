using System.Globalization;
using System.Text;

namespace Proofmark.Cel.Tests.Conformance;

/// <summary>
/// A protobuf text-format message, read without a schema: each field is a scalar (its raw token), a string (its
/// decoded bytes), or a nested message. Enough for the conformance test files; nothing more.
/// </summary>
internal sealed class TextMessage
{
    public List<(string Name, object Value)> Fields { get; } = [];

    public IEnumerable<T> All<T>(string name) => Fields.Where(f => f.Name == name).Select(static f => f.Value).OfType<T>();

    public T? One<T>(string name)
        where T : class
        => All<T>(name).FirstOrDefault();

    public string? Text(string name) => One<byte[]>(name) is { } bytes ? Encoding.UTF8.GetString(bytes) : One<string>(name);

    public bool Has(string name) => Fields.Any(f => f.Name == name);

    public static TextMessage Parse(string text)
    {
        var reader = new Reader(text);
        var message = reader.Fields('\0');
        return message;
    }

    private sealed class Reader(string text)
    {
        private int _at;

        public TextMessage Fields(char close)
        {
            var message = new TextMessage();
            while (true)
            {
                Skip();
                if (_at >= text.Length || text[_at] == close)
                {
                    _at++;
                    return message;
                }

                var name = Word();
                Skip();
                if (text[_at] == ':')
                {
                    _at++;
                    Skip();
                }

                message.Fields.Add((name, Value()));
                Skip();
                if (_at < text.Length && text[_at] is ',' or ';')
                {
                    _at++;
                }
            }
        }

        private object Value()
        {
            switch (text[_at])
            {
                case '{':
                    _at++;
                    return Fields('}');
                case '<':
                    _at++;
                    return Fields('>');
                case '"' or '\'':
                    var bytes = new List<byte>();
                    while (_at < text.Length && text[_at] is '"' or '\'')
                    {
                        Append(bytes, Quoted());
                        Skip();
                    }

                    return bytes.ToArray();
                default:
                    return Word();
            }
        }

        private List<byte> Quoted()
        {
            var quote = text[_at++];
            var bytes = new List<byte>();
            while (text[_at] != quote)
            {
                var c = text[_at++];
                if (c != '\\')
                {
                    var length = char.IsHighSurrogate(c) ? 2 : 1;
                    Append(bytes, Encoding.UTF8.GetBytes(text.Substring(_at - 1, length)));
                    _at += length - 1;
                    continue;
                }

                var e = text[_at++];
                switch (e)
                {
                    case 'n': bytes.Add((byte)'\n'); break;
                    case 't': bytes.Add((byte)'\t'); break;
                    case 'r': bytes.Add((byte)'\r'); break;
                    case 'a': bytes.Add(7); break;
                    case 'b': bytes.Add(8); break;
                    case 'f': bytes.Add(12); break;
                    case 'v': bytes.Add(11); break;
                    case 'x' or 'X':
                        bytes.Add((byte)Number(16, 2));
                        break;
                    case 'u':
                        Append(bytes, Encoding.UTF8.GetBytes(char.ConvertFromUtf32(Number(16, 4))));
                        break;
                    case 'U':
                        Append(bytes, Encoding.UTF8.GetBytes(char.ConvertFromUtf32(Number(16, 8))));
                        break;
                    case >= '0' and <= '7':
                        _at--;
                        bytes.Add((byte)Number(8, 3));
                        break;
                    default:
                        bytes.Add((byte)e);
                        break;
                }
            }

            _at++;
            return bytes;
        }

        private static void Append(List<byte> bytes, IEnumerable<byte> more)
        {
            foreach (var b in more)
            {
                bytes.Add(b);
            }
        }

        private int Number(int radix, int most)
        {
            var start = _at;
            while (_at - start < most && _at < text.Length && Uri.IsHexDigit(text[_at]) && (radix == 16 || text[_at] is >= '0' and <= '7'))
            {
                _at++;
            }

            return Convert.ToInt32(text.Substring(start, _at - start), radix);
        }

        private string Word()
        {
            var start = _at;
            if (text[_at] == '[')
            {
                while (text[_at++] != ']')
                {
                }

                return text.Substring(start, _at - start);
            }

            while (_at < text.Length && (char.IsLetterOrDigit(text[_at]) || text[_at] is '_' or '-' or '+' or '.'))
            {
                _at++;
            }

            return _at > start ? text.Substring(start, _at - start) : throw new FormatException($"unexpected '{text[_at]}' at {_at}: {text.Substring(_at, Math.Min(40, text.Length - _at))}");
        }

        private void Skip()
        {
            while (_at < text.Length)
            {
                if (char.IsWhiteSpace(text[_at]))
                {
                    _at++;
                }
                else if (text[_at] == '#')
                {
                    while (_at < text.Length && text[_at] != '\n')
                    {
                        _at++;
                    }
                }
                else
                {
                    return;
                }
            }
        }
    }
}

/// <summary>Turns conformance values and types into Proofmark's, or says it can't (a case outside the subset).</summary>
internal static class Proto
{
    public static Values.Value? Value(TextMessage message)
    {
        var (name, value) = message.Fields.Single();
        return (name, value) switch
        {
            ("int64_value", string n) => Values.Value.Of(long.Parse(n, CultureInfo.InvariantCulture)),
            ("uint64_value", string n) => Values.Value.Of(ulong.Parse(n, CultureInfo.InvariantCulture)),
            ("double_value", string n) => Values.Value.Of(Double(n)),
            ("string_value", byte[] b) => Values.Value.Of(Encoding.UTF8.GetString(b)),
            ("bytes_value", byte[] b) => Values.Value.OfBytes(b),
            ("bool_value", string b) => Values.Value.Of(b == "true"),
            ("null_value", _) => Values.Value.Null,
            ("list_value", TextMessage l) => List(l),
            ("map_value", TextMessage m) => Map(m),
            ("type_value", byte[] t) => Values.Value.Type(Encoding.UTF8.GetString(t)),
            ("object_value", TextMessage o) => Object(o),
            _ => null,
        };
    }

    public static Expressions.ExprType? Type(TextMessage message)
    {
        var (name, value) = message.Fields.Single();
        return (name, value) switch
        {
            ("primitive", "BOOL") => Expressions.ExprType.Bool,
            ("primitive", "INT64") => Expressions.ExprType.Int,
            ("primitive", "UINT64") => Expressions.ExprType.Uint,
            ("primitive", "DOUBLE") => Expressions.ExprType.Double,
            ("primitive", "STRING") => Expressions.ExprType.String,
            ("primitive", "BYTES") => Expressions.ExprType.Bytes,
            ("dyn", _) => Expressions.ExprType.Dyn,
            ("null", _) => Expressions.ExprType.Null,
            ("list_type", TextMessage l) => Type(l.One<TextMessage>("elem_type")!) is { } e ? Expressions.ExprType.ListOf(e) : null,
            ("map_type", TextMessage m) => Type(m.One<TextMessage>("key_type")!) is { } k && Type(m.One<TextMessage>("value_type")!) is { } v
                ? Expressions.ExprType.MapOf(k, v)
                : null,
            ("type", TextMessage t) => Type(t) is { } d ? Expressions.ExprType.TypeOf(d) : null,
            ("message_type", byte[] m) => Encoding.UTF8.GetString(m) switch
            {
                "google.protobuf.Timestamp" => Expressions.ExprType.Timestamp,
                "google.protobuf.Duration" => Expressions.ExprType.Duration,
                _ => null,
            },
            ("abstract_type", TextMessage a) when a.Text("name") == "optional_type" && a.All<TextMessage>("parameter_types").ToList() is [var p]
                => Type(p) is { } o ? Expressions.ExprType.OptionalOf(o) : null,
            ("well_known", "TIMESTAMP") => Expressions.ExprType.Timestamp,
            ("well_known", "DURATION") => Expressions.ExprType.Duration,
            _ => null,
        };
    }

    // A timestamp or a duration, as google.protobuf messages; any other message is outside the subset.
    private static Values.Value? Object(TextMessage any)
    {
        var (type, value) = any.Fields.Single();
        if (value is not TextMessage time)
        {
            return null;
        }

        var seconds = time.One<string>("seconds") is { } s ? long.Parse(s, CultureInfo.InvariantCulture) : 0;
        var nanos = time.One<string>("nanos") is { } n ? int.Parse(n, CultureInfo.InvariantCulture) : 0;
        return type switch
        {
            "[type.googleapis.com/google.protobuf.Timestamp]" => Values.Value.Timestamp(seconds, nanos),
            "[type.googleapis.com/google.protobuf.Duration]" => Values.Value.Duration(seconds, nanos),
            _ => null,
        };
    }

    private static Values.Value? List(TextMessage list)
    {
        var items = list.All<TextMessage>("values").Select(Value).ToList();
        return items.Any(static i => i is null) ? null : Values.Value.List(items!);
    }

    private static Values.Value? Map(TextMessage map)
    {
        var entries = map.All<TextMessage>("entries").Select(static e => (Key: Value(e.One<TextMessage>("key")!), Value: Value(e.One<TextMessage>("value")!))).ToList();
        return entries.Any(static e => e.Key is null || e.Value is null)
            ? null
            : Values.Value.Map(entries.Select(static e => new KeyValuePair<Values.Value, Values.Value>(e.Key!, e.Value!)));
    }

    private static double Double(string text) => text.ToUpperInvariant() switch
    {
        "INF" or "INFINITY" => double.PositiveInfinity,
        "-INF" or "-INFINITY" => double.NegativeInfinity,
        "NAN" => double.NaN,
        _ => double.Parse(text, CultureInfo.InvariantCulture),
    };
}
