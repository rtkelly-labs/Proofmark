using System.Globalization;
using System.Text.Json;

namespace Proofmark.Backends.Protocol;

/// <summary>The lines a backend and the engine exchange; a process in use, text in tests.</summary>
internal interface IBackendChannel : IDisposable
{
    /// <summary>Sends one message.</summary>
    void Send(string line);

    /// <summary>The next line the backend wrote, or null once it has stopped.</summary>
    string? Receive();

    /// <summary>Starts the clock on what is asked next: past it the backend is stopped.</summary>
    void Begin();

    /// <summary>Why the backend stopped, for a message: <c>exited with code 139</c>, <c>took more than 10 s</c>.</summary>
    string Ending();

    /// <summary>Takes what the code under test printed, which is no message.</summary>
    void Print(string text);
}

/// <summary>
/// The engine's side of the backend protocol (docs/18-backends.md). Requests nest: while a call runs, the backend may
/// call a function the claim passed, and that function may call a member, so a wait for an answer serves what arrives
/// before it. A message starts at a record separator (RFC 7464), so whatever the code under test prints on the same
/// stream is told apart from it.
/// </summary>
internal sealed class BackendConnection(IBackendChannel channel) : IDisposable
{
    /// <summary>The protocol this engine speaks.</summary>
    public const int Version = 1;

    private const char Record = '\u001e';

    private readonly Dictionary<string, FunctionValue> _functions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HostMember?> _members = new(StringComparer.Ordinal);
    private int _made;
    private Exception? _pending;

    /// <summary>The backend's language, as it names itself.</summary>
    public string Language { get; private set; } = "";

    /// <summary>Where the backend's language keeps claims in its source.</summary>
    public CommentStyle Comments { get; private set; } = CommentStyle.None;

    /// <summary>Whether the backend has stopped, so nothing more can be asked of it.</summary>
    public bool Stopped { get; private set; }

    /// <summary>Agrees the protocol; PM1001 when the backend speaks another, or none.</summary>
    public void Hello()
    {
        JsonElement answer;
        try
        {
            answer = Ask(static writer =>
            {
                writer.WriteString("op", "hello");
                writer.WriteNumber("protocol", Version);
            }, "hello");
        }
        catch (ClaimRefusedException refused)
        {
            throw new ClaimRefusedException("PM1001", $"the backend did not start: {refused.Message}");
        }

        var spoken = answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("protocol", out var protocol) && protocol.ValueKind == JsonValueKind.Number && protocol.TryGetInt32(out var number) ? number : 0;
        if (spoken != Version)
        {
            throw new ClaimRefusedException("PM1001", $"the backend speaks protocol {spoken.ToString(CultureInfo.InvariantCulture)}, not {Version.ToString(CultureInfo.InvariantCulture)}; use a backend and a proofmark of the same protocol");
        }

        Language = Text(answer, "language") ?? "";
        try
        {
            Comments = CommentStyle.Read(answer);
        }
        catch (InvalidOperationException)
        {
            throw new ClaimRefusedException("PM1001", $"the backend did not start: {Broken("'comments' has 'files', 'blocks', 'above' and 'members'", answer).Message}");
        }
    }

    /// <summary>The member a name binds to, or null when the backend has none; asked once a name.</summary>
    public HostMember? Bind(string name)
    {
        if (_members.TryGetValue(name, out var known))
        {
            return known;
        }

        var answer = Ask(writer =>
        {
            writer.WriteString("op", "bind");
            writer.WriteString("member", name);
        }, "bound");
        var overloads = answer.ValueKind == JsonValueKind.Array ? answer.EnumerateArray().Select(Signature).ToList() : throw Broken("'bound' is a list of overloads", answer);
        return _members[name] = overloads.Count == 0 ? null : new HostMember(name, overloads);
    }

    /// <summary>What a member gives for arguments in its parameters' order; <see cref="MemberThrewException"/> when it throws.</summary>
    public HostValue Call(string member, int overload, IReadOnlyList<HostValue?> arguments)
    {
        var answer = Ask(writer =>
        {
            writer.WriteString("op", "call");
            writer.WriteString("member", member);
            writer.WriteNumber("overload", overload);
            Values(writer, "arguments", arguments);
        }, "value");
        return Decode(answer);
    }

    /// <summary>An object with its fields as they are now.</summary>
    public HostValue Show(ObjectValue value) => Decode(Ask(writer =>
    {
        writer.WriteString("op", "show");
        writer.WritePropertyName("object");
        Wire.Write(writer, value);
    }, "value"));

    /// <summary>Whether the backend's language calls two values equal.</summary>
    public bool Same(HostValue left, HostValue right)
    {
        var answer = Ask(writer =>
        {
            writer.WriteString("op", "equal");
            writer.WritePropertyName("left");
            Wire.Write(writer, left);
            writer.WritePropertyName("right");
            Wire.Write(writer, right);
        }, "value");
        return answer.ValueKind == JsonValueKind.True;
    }

    /// <summary>Ends a claim: the backend forgets its objects, and the engine the functions the claim passed.</summary>
    public void Reset()
    {
        _functions.Clear();
        _pending = null;
        _ = Ask(static writer => writer.WriteString("op", "reset"), "value");
    }

    /// <summary>A function the backend can call back until the claim ends.</summary>
    public FunctionValue Function(int? arity, Func<IReadOnlyList<HostValue>, HostValue> invoke)
    {
        var id = $"f{(++_made).ToString(CultureInfo.InvariantCulture)}";
        return _functions[id] = new FunctionValue(new Closure(id, arity, invoke));
    }

    /// <inheritdoc/>
    public void Dispose() => channel.Dispose();

    /// <summary>Sends a request and gives the <paramref name="part"/> of its answer, serving the calls made meanwhile.</summary>
    private JsonElement Ask(Action<Utf8JsonWriter> request, string part)
    {
        if (Stopped)
        {
            throw new ClaimRefusedException("PM1002", $"the backend stopped: it {channel.Ending()}");
        }

        channel.Begin();
        channel.Send(Wire.Message(request));
        while (true)
        {
            var message = Next();
            if (Text(message, "op") == "invoke")
            {
                Serve(message);
            }
            else if (Text(message, "error") is { } error)
            {
                throw new ClaimRefusedException("PM1003", $"the backend failed, which is a fault in it and not in the claim: {Excerpt.Of(error)}");
            }
            else if (Text(message, "refused") is { } unfit)
            {
                throw new ClaimRefusedException("PM1009", unfit);
            }
            else if (message.TryGetProperty("threw", out var threw))
            {
                // A refusal inside a function the claim passed left the backend as an exception; it comes back as itself.
                throw Interlocked.Exchange(ref _pending, null) ?? Thrown(threw);
            }
            else if (message.TryGetProperty(part, out var answer))
            {
                return Interlocked.Exchange(ref _pending, null) is { } refused ? throw refused : answer;
            }
            else
            {
                throw Broken($"an answer has '{part}'", message);
            }
        }
    }

    /// <summary>The next message, with whatever the code under test printed before it passed on.</summary>
    private JsonElement Next()
    {
        while (channel.Receive() is { } line)
        {
            var start = line.IndexOf(Record, StringComparison.Ordinal);
            var printed = start < 0 ? line : line[..start];
            if (printed.Length > 0)
            {
                channel.Print(printed);
            }

            if (start >= 0)
            {
                return Wire.Read(line[(start + 1)..]) ?? throw new ClaimRefusedException("PM1003", $"the backend sent {Excerpt.Of(line[(start + 1)..])}, which is no message; a message is one JSON object on one line");
            }
        }

        Stopped = true;
        throw new ClaimRefusedException("PM1002", $"the backend stopped: it {channel.Ending()}");
    }

    /// <summary>Runs a function the claim passed, and answers with its value or with what it threw.</summary>
    private void Serve(JsonElement message)
    {
        string answer;
        try
        {
            var name = Text(message, "function") ?? "";
            if (!_functions.TryGetValue(name, out var function) || !message.TryGetProperty("arguments", out var arguments) || arguments.ValueKind != JsonValueKind.Array)
            {
                throw Broken("'invoke' names a function the claim passed, and its arguments", message);
            }

            var given = function.Closure.Invoke([.. arguments.EnumerateArray().Select(Decode)]);
            answer = Wire.Message(writer =>
            {
                writer.WritePropertyName("value");
                Wire.Write(writer, given);
            });
        }
        catch (MemberThrewException threw)
        {
            answer = Threw(threw.Types, threw.Message);
        }
        catch (ClaimRefusedException refused) when (!Stopped)
        {
            _pending = refused;
            answer = Threw(["proofmark.Refused"], refused.Message);
        }

        channel.Send(answer);
    }

    private static string Threw(IReadOnlyList<string> types, string text) => Wire.Message(writer =>
    {
        writer.WriteStartObject("threw");
        writer.WriteStartArray("types");
        foreach (var type in types)
        {
            writer.WriteStringValue(type);
        }

        writer.WriteEndArray();
        writer.WriteString("message", text);
        writer.WriteEndObject();
    });

    private static MemberThrewException Thrown(JsonElement threw)
    {
        var types = threw.ValueKind == JsonValueKind.Object && threw.TryGetProperty("types", out var names) && names.ValueKind == JsonValueKind.Array
            ? names.EnumerateArray().Select(static name => name.ToString()).ToList()
            : [];
        return types.Count == 0 ? throw Broken("'threw' has the thrown type's names in 'types'", threw) : new MemberThrewException(types, Text(threw, "message") ?? "");
    }

    private static HostSignature Signature(JsonElement overload)
    {
        if (overload.ValueKind != JsonValueKind.Object || !overload.TryGetProperty("parameters", out var parameters) || parameters.ValueKind != JsonValueKind.Array)
        {
            throw Broken("an overload has 'parameters'", overload);
        }

        var read = parameters.EnumerateArray().Select(parameter => new HostParameter(
            Text(parameter, "name") ?? throw Broken("a parameter has a 'name'", parameter),
            Type(parameter, "type"),
            Flag(parameter, "optional"),
            Flag(parameter, "variadic"),
            Flag(parameter, "named"))
        {
            Spelled = Spelled(parameter),
        }).ToList();
        return new HostSignature(read, Type(overload, "result")) { Implementation = Flag(overload, "implementation") };
    }

    /// <summary>A type a message states; one it leaves out is not known, so it is <c>dyn</c>.</summary>
    private static HostType Type(JsonElement json, string name) =>
        Text(json, name) is not { } text ? HostType.Dyn : HostType.Parse(text) ?? throw Broken($"'{Excerpt.Of(text)}' is no type", json);

    private static IReadOnlyList<string> Spelled(JsonElement parameter) =>
        !parameter.TryGetProperty("spelled", out var spelled) ? []
        : spelled.ValueKind == JsonValueKind.Array && spelled.EnumerateArray().All(static type => type.ValueKind == JsonValueKind.String) ? [.. spelled.EnumerateArray().Select(static type => type.GetString()!)]
        : throw Broken("'spelled' is a list of a type's spellings", parameter);

    private static bool Flag(JsonElement json, string name) => json.TryGetProperty(name, out var flag) && flag.ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;

    private static void Values(Utf8JsonWriter writer, string name, IReadOnlyList<HostValue?> values)
    {
        writer.WriteStartArray(name);
        foreach (var value in values)
        {
            Wire.Write(writer, value);
        }

        writer.WriteEndArray();
    }

    private HostValue Decode(JsonElement json)
    {
        try
        {
            return Wire.Value(json, _functions.GetValueOrDefault);
        }
        catch (FormatException wrong)
        {
            throw new ClaimRefusedException("PM1003", $"the backend sent a value it did not encode: {wrong.Message}");
        }
    }

    private static ClaimRefusedException Broken(string rule, JsonElement message) =>
        new("PM1003", $"the backend broke the protocol: {rule}, but it sent {Excerpt.Of(message.GetRawText())}");
}
