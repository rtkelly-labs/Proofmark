using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Proofmark.KitBackend;

/// <summary>What a member threw: its type's names, then its base's.</summary>
internal sealed class ThrewException(JsonArray types, string message) : Exception(message)
{
    /// <summary>The names, its own first.</summary>
    public JsonArray Types { get; } = types;
}

/// <summary>An object a claim holds: its type and its fields.</summary>
internal sealed record Kept(string Type, SortedDictionary<string, JsonNode?> Fields);

/// <summary>
/// The conformance kit in C#, written on the protocol's JSON alone (docs/18-backends.md), so the engine is tested by
/// something that shares none of its code.
/// </summary>
internal static class Program
{
    private static readonly Dictionary<string, Kept> Held = new(StringComparer.Ordinal);
    private static int made;

    /// <summary>Each member's overloads: its parameters and result, as <c>a: int, b?: int -> int</c>, and what it gives.</summary>
    private static readonly Dictionary<string, (string Signature, Func<JsonArray, JsonNode?> Call)[]> Members = new(StringComparer.Ordinal)
    {
        ["Kit.version"] = [("-> string", static _ => "1.0")],
        ["Kit.echo"] = [("value: dyn -> dyn", static a => Copy(a[0]))],
        ["Kit.add"] = [("a: int, b: int -> int", static a => Int(Whole(a[0]) + Whole(a[1])))],
        ["Kit.scale"] = [("x: double, by?: double -> double", static a => Double(Real(a[0]) * (Absent(a[1]) ? 2 : Real(a[1]))))],
        ["Kit.join"] = [("separator: string, ...parts: string -> string", static a => string.Join(Text(a[0]), a.Skip(1).Select(Text)))],
        ["Kit.describe"] = [("value: int -> string", static _ => "int"), ("value: string -> string", static _ => "string")],
        ["Kit.divide"] = [("a: int, b: int -> int", static a => Whole(a[1]) == 0 ? throw new ThrewException(["Kit.DivideByZero", "System.Exception"], "divided by zero") : Int(Whole(a[0]) / Whole(a[1])))],
        ["Kit.split"] = [("text: string, separator?: string -> list(string)", static a => new JsonArray([.. Text(a[0]).Split(Absent(a[1]) ? "," : Text(a[1])).Select(static part => (JsonNode)part)]))],
        ["Kit.tally"] = [("words: list(string) -> map(string, int)", static a => Map(a[0]!.AsArray().GroupBy(Text).Select(static word => ((JsonNode?)word.Key, (JsonNode?)Int(word.Count())))))],
        ["Kit.apply"] = [("x: int, f: function(int) -> int -> int", static a => Invoke(a[1], a[0]))],
        ["Kit.combine"] = [("x: int, y: int, f: function(int, int) -> int -> int", static a => Invoke(a[2], a[0], a[1]))],
        ["Kit.map"] = [("items: list(int), f: function(int) -> int -> list(int)", static a => new JsonArray([.. a[0]!.AsArray().Select(item => Invoke(a[1], item))]))],
        ["Kit.each"] = [("items: list(int), visit: function(int) -> null -> null", static a =>
        {
            foreach (var item in a[0]!.AsArray())
            {
                _ = Invoke(a[1], item);
            }

            return null;
        })],
        ["Kit.orElse"] = [("value: int?, fallback: function() -> int -> int", static a => a[0] is null ? Invoke(a[1]) : Copy(a[0]))],
        ["Kit.shout"] = [("text: string -> string", static a =>
        {
            Console.Out.WriteLine(Text(a[0]));
            Console.Out.Write(Text(a[0]));
            return Text(a[0]).ToUpperInvariant();
        })],
        ["Kit.exit"] = [("code: int -> null", static a =>
        {
            Environment.Exit((int)Whole(a[0]));
            return null;
        })],
        ["Kit.sleep"] = [("milliseconds: int -> int", static a =>
        {
            Thread.Sleep((int)Whole(a[0]));
            return Copy(a[0]);
        })],
        ["Point"] = [("x: int, y: int -> Point", static a => Keep("Point", ("x", a[0]), ("y", a[1])))],
        ["Point.translate"] = [("this: Point, dx: int, dy: int -> Point", static a => Keep("Point", ("x", Int(Whole(Of(a[0])["x"]) + Whole(a[1]))), ("y", Int(Whole(Of(a[0])["y"]) + Whole(a[2])))))],
        ["Counter"] = [("count: int -> Counter", static a => Keep("Counter", ("count", a[0])))],
        ["Counter.increment"] = [("this: Counter -> int", static a => Copy(Of(a[0])["count"] = Int(Whole(Of(a[0])["count"]) + 1)))],

        // Beside the kit: what the engine's own suite needs a backend for.
        ["Lab.none"] = [("-> null", static _ => null)],
        ["Lab.opaque"] = [("-> Opaque", static _ => Keep("Opaque"))],
        ["Lab.counters"] = [("count: int -> list(Counter)", static a => new JsonArray([.. Enumerable.Range(1, (int)Whole(a[0])).Select(static n => Keep("Counter", ("count", Int(n))))]))],
        ["Lab.shelf"] = [("count: int -> map(string, Counter)", static a => Map([((JsonNode?)"first", Keep("Counter", ("count", a[0])))]))],
        ["Lab.either"] = [("a: int, b: double -> string", static _ => "first"), ("a: double, b: int -> string", static _ => "second")],
        ["Lab.wide"] = [("x: int {int} -> string", static _ => "int"), ("x: int {long|std::int64_t} -> string", static _ => "long"), ("x: string? {std::string} -> string", static _ => "text")],
        ["Lab.typed"] = [("x: double {number} -> string", static _ => "number"), ("x: string {string} -> string", static _ => "text"), ("*x: dyn {number | string} -> string", static _ => throw new InvalidOperationException("an implementation was called"))],
        ["Lab.pick"] = [("flag: bool, then: function() -> bool, else: function -> dyn", static a => Invoke(a[a[0]!.GetValue<bool>() ? 1 : 2]))],
        ["Lab.default"] = [("make: function() -> bool -> dyn", static a => Invoke(a[0])), ("make: function() -> bytes -> dyn", static a => Invoke(a[0]))],
        ["Lab.uint"] = [("make: function() -> uint -> dyn", static a => Invoke(a[0]))],
        ["Lab.double"] = [("make: function() -> double -> dyn", static a => Invoke(a[0]))],
        ["Lab.bool"] = [("make: function() -> bool -> dyn", static a => Invoke(a[0]))],
        ["Lab.string"] = [("make: function() -> string -> dyn", static a => Invoke(a[0]))],
        ["Lab.bytes"] = [("make: function() -> bytes -> dyn", static a => Invoke(a[0]))],
        ["Lab.list"] = [("make: function() -> list(int) -> dyn", static a => Invoke(a[0]))],
        ["Lab.map"] = [("make: function() -> map(string, int) -> dyn", static a => Invoke(a[0]))],
        ["Lab.point"] = [("make: function() -> Point -> dyn", static a => Invoke(a[0]))],
        ["Lab.maybe"] = [("make: function() -> int? -> dyn", static a => Invoke(a[0]))],
        ["Lab.named"] = [("a: int, key: int! -> int", static a => Int(Whole(a[0]) - Whole(a[1])))],
        ["Lab.hidden"] = [("-> null", static _ => throw new InvalidOperationException("the backend is broken"))],
        ["Lab.size"] = [("this: Opaque -> int", static _ => Int(7))],
        ["Lab.unsigned"] = [("value: uint -> uint", static a => Copy(a[0]))],
        ["Lab.real"] = [("value: double -> double", static a => Copy(a[0]))],
        ["Lab.totals"] = [("value: map(string, double) -> map(string, double)", static a => Copy(a[0]))],
        ["Lab.any"] = [("items: list, map: map -> int", static a => Int(a[0]!.AsArray().Count))],
        ["Lab.later"] = [("time: timestamp, by: duration -> timestamp", static a => Copy(a[0]))],
        ["Lab.blob"] = [("value: bytes -> bytes", static a => Copy(a[0]))],
        ["Lab.boxed"] = [("value: Point -> string", static _ => "Point"), ("value: int -> string", static _ => "int")],
        ["Counter.doubled"] = [("this: Counter -> int", static a => Int(2 * Whole(Of(a[0])["count"])))],
        ["Lab.call"] = [("value: dyn, f: function(dyn) -> dyn -> dyn", static a => Invoke(a[1], a[0]))],
        ["Opaque"] = [("seal: int -> Opaque", static _ => Keep("Opaque"))],
        ["Lab.quiet"] = [("-> null", static _ => throw new ThrewException(["Quiet"], ""))],
        ["Lab.catch"] = [("f: function() -> int -> string", static a =>
        {
            try
            {
                return Invoke(a[0])!.ToJsonString();
            }
            catch (ThrewException caught)
            {
                return caught.Types[0]!.GetValue<string>();
            }
        })],
        ["Opaque.size"] = [("this: Opaque -> int", static _ => Int(7))],
    };

    private static int Main()
    {
        while (Receive() is { } request)
        {
            Answer(request);
        }

        return 0;
    }

    private static JsonObject? Receive() => Console.In.ReadLine() is { } line ? JsonNode.Parse(line)!.AsObject() : null;

    private static void Send(JsonObject message) => Console.Out.Write($"\u001e{message.ToJsonString()}\n");

    private static void Answer(JsonObject request)
    {
        JsonObject answer;
        try
        {
            answer = Respond(request);
        }
        catch (ThrewException threw)
        {
            answer = new JsonObject { ["threw"] = new JsonObject { ["types"] = threw.Types.DeepClone(), ["message"] = threw.Message } };
        }
        catch (InvalidOperationException fault)
        {
            answer = new JsonObject { ["error"] = fault.Message };
        }

        Send(answer);
    }

    private static JsonObject Respond(JsonObject request)
    {
        switch (Text(request["op"]))
        {
            case "hello":
                return new JsonObject { ["hello"] = new JsonObject { ["protocol"] = 1, ["language"] = "Kit", ["comments"] = JsonNode.Parse("""{"files":[".kit"],"blocks":[{"open":"@example"}],"members":["Kit.add","Kit.sum","Lab.sum","Lab.wide","Lab.wide","Lab.typed","Lab.either"]}""") } };
            case "bind":
                var overloads = Members.GetValueOrDefault(Text(request["member"])) ?? [];
                return new JsonObject { ["bound"] = new JsonArray([.. overloads.Select(static overload => (JsonNode)Signature(overload.Signature))]) };
            case "call":
                return new JsonObject { ["value"] = Members[Text(request["member"])][request["overload"]!.GetValue<int>()].Call(request["arguments"]!.AsArray()) };
            case "show":
                return new JsonObject { ["value"] = Show(Text(request["object"]!["object"])) };
            case "equal":
                return new JsonObject { ["value"] = Text(request["left"]!["object"]) == Text(request["right"]!["object"]) };
            default:
                Held.Clear();
                return new JsonObject { ["value"] = null };
        }
    }

    /// <summary>A signature's JSON; a result follows the last arrow, <c>!</c> marks a parameter only a label
    /// fills, <c>{long|int64_t}</c> spells a type as its language does, and a first <c>*</c> marks an implementation.</summary>
    private static JsonObject Signature(string signature)
    {
        var arrow = signature.LastIndexOf("->", StringComparison.Ordinal);
        var parameters = new JsonArray();
        foreach (var each in Split(signature[..arrow].Trim().TrimStart('*')))
        {
            var brace = each.IndexOf('{', StringComparison.Ordinal);
            var written = brace < 0 ? each : each[..brace].Trim();
            var colon = written.IndexOf(':', StringComparison.Ordinal);
            var parameter = new JsonObject
            {
                ["name"] = written[..colon].Trim('.', '?'),
                ["type"] = written[(colon + 1)..].Trim(' ', '!'),
                ["optional"] = written[colon - 1] == '?',
                ["variadic"] = written.StartsWith("...", StringComparison.Ordinal),
                ["named"] = written[^1] == '!',
            };
            if (brace >= 0)
            {
                parameter["spelled"] = new JsonArray([.. each[(brace + 1)..^1].Split(signature[0] == '*' ? "||" : "|").Select(static type => (JsonNode)type)]);
            }

            parameters.Add((JsonNode)parameter);
        }

        return new JsonObject { ["parameters"] = parameters, ["result"] = signature[(arrow + 2)..].Trim(), ["implementation"] = signature[0] == '*' };
    }

    private static IEnumerable<string> Split(string parameters)
    {
        var (depth, start) = (0, 0);
        for (var i = 0; i < parameters.Length; i++)
        {
            depth += parameters[i] == '(' ? 1 : parameters[i] == ')' ? -1 : 0;
            if (depth == 0 && parameters[i] == ',')
            {
                yield return parameters[start..i].Trim();
                start = i + 1;
            }
        }

        if (parameters.Length > 0)
        {
            yield return parameters[start..].Trim();
        }
    }

    private static JsonNode? Invoke(JsonNode? function, params JsonNode?[] arguments)
    {
        Send(new JsonObject { ["op"] = "invoke", ["function"] = Text(function!["function"]), ["arguments"] = new JsonArray([.. arguments.Select(Copy)]) });
        while (Receive() is { } message)
        {
            if (message.ContainsKey("op"))
            {
                Answer(message);
            }
            else if (message["threw"] is { } threw)
            {
                throw new ThrewException([.. threw["types"]!.AsArray().Select(Copy)], Text(threw["message"]));
            }
            else
            {
                return Copy(message["value"]);
            }
        }

        throw new InvalidOperationException("the engine stopped while a function ran");
    }

    private static JsonObject Keep(string type, params (string Name, JsonNode? Value)[] fields)
    {
        var id = $"o{(++made).ToString(CultureInfo.InvariantCulture)}";
        Held[id] = new Kept(type, new SortedDictionary<string, JsonNode?>(fields.ToDictionary(static field => field.Name, static field => Copy(field.Value), StringComparer.Ordinal), StringComparer.Ordinal));
        return Show(id);
    }

    private static JsonObject Show(string id)
    {
        var kept = Held[id];
        var shown = new JsonObject { ["object"] = id, ["type"] = kept.Type };
        if (kept.Fields.Count > 0)
        {
            shown["view"] = Map(kept.Fields.Select(static field => ((JsonNode?)field.Key, Copy(field.Value))));
        }

        return shown;
    }

    private static SortedDictionary<string, JsonNode?> Of(JsonNode? handle) => Held[Text(handle!["object"])].Fields;

    private static JsonNode? Copy(JsonNode? node) => node is JsonObject o && o.TryGetPropertyValue("object", out var id) && !o.ContainsKey("type") ? Show(Text(id))
        : node is JsonObject map && map["map"] is { } entries ? new JsonObject { ["map"] = Copy(entries) }
        : node is JsonArray list ? new JsonArray([.. list.Select(Copy)])
        : node?.DeepClone();

    private static bool Absent(JsonNode? node) => node is JsonObject o && o.ContainsKey("absent");

    private static string Text(JsonNode? node) => node!.GetValue<string>();

    private static long Whole(JsonNode? node) => long.Parse(Text(node!["int"]), CultureInfo.InvariantCulture);

    private static double Real(JsonNode? node) => double.Parse(Text(node!["double"]), CultureInfo.InvariantCulture);

    private static JsonObject Int(long value) => new() { ["int"] = value.ToString(CultureInfo.InvariantCulture) };

    private static JsonObject Double(double value) => new() { ["double"] = value.ToString("R", CultureInfo.InvariantCulture) };

    private static JsonObject Map(IEnumerable<(JsonNode? Key, JsonNode? Value)> entries) =>
        new() { ["map"] = new JsonArray([.. entries.Select(static entry => (JsonNode)new JsonArray(entry.Key, entry.Value))]) };
}
