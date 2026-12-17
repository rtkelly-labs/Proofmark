using System.Collections;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Google.Protobuf.WellKnownTypes;

namespace Spike;

/// <summary>One feature, tried through descriptors only: whether it worked, and what it showed.</summary>
public sealed record Probe(string Feature, bool Ok, string Detail);

/// <summary>Descriptor-driven probes: nothing here names a generated message type.</summary>
public static class Probes
{
    private const string Proto3 = "cel.expr.conformance.proto3.TestAllTypes";
    private const string Proto2 = "cel.expr.conformance.proto2.TestAllTypes";

    public static IReadOnlyList<Probe> Run()
    {
        var probes = new List<Probe>();
        void Try(string feature, Func<string> body)
        {
            try
            {
                probes.Add(new Probe(feature, true, body()));
            }
            catch (Exception e)
            {
                probes.Add(new Probe(feature, false, $"{e.GetType().Name}: {e.Message}"));
            }
        }

        Try("test types generated", () => Catalog.HasTestTypes ? "proto2 and proto3 TestAllTypes found by name" : throw new InvalidOperationException("Generated/ is empty"));
        Try("enumerate fields", () => string.Join("; ", new[] { Proto3, Proto2 }.Select(Describe)));
        Try("get/has/set/clear (proto3 scalar)", () => Scalar(Proto3, "single_int32", 7));
        Try("get/has/set/clear (proto2 scalar)", () => Scalar(Proto2, "single_int32", 7));
        Try("repeated field", Repeated);
        Try("map field", MapField);
        Try("oneof", Oneof);
        Try("Any pack/unpack via TypeRegistry", AnyRoundTrip);
        Try("wrappers", Wrappers);
        Try("Struct/Value/ListValue JSON", Json);
        Try("message JSON with Any (TypeRegistry)", MessageJson);
        Try("enums by name and number", Enums);
        Try("proto2 extensions", Extensions);
        Try("proto2 presence and defaults", Proto2Presence);
        Try("proto3 presence", Proto3Presence);
        return probes;
    }

    private static MessageDescriptor Type(string name) => Catalog.Find(name) ?? throw new InvalidOperationException($"no descriptor for {name}");

    private static FieldDescriptor Field(MessageDescriptor type, string name) =>
        type.FindFieldByName(name) ?? throw new InvalidOperationException($"{type.FullName} has no field {name}");

    private static string Describe(string name)
    {
        var type = Type(name);
        var fields = type.Fields.InDeclarationOrder();
        return $"{type.FullName}: {fields.Count} fields ({fields.Count(f => f.IsMap)} map, {fields.Count(f => f.IsRepeated && !f.IsMap)} repeated, "
            + $"{fields.Count(f => f.FieldType == FieldType.Message && !f.IsRepeated)} message, {fields.Count(f => f.FieldType == FieldType.Enum)} enum), "
            + $"{type.Oneofs.Count} oneofs, {type.NestedTypes.Count} nested types";
    }

    private static string Scalar(string typeName, string fieldName, object value)
    {
        var type = Type(typeName);
        var field = Field(type, fieldName);
        var message = Catalog.New(type);
        var accessor = field.Accessor;
        string State() => $"has={(field.HasPresence ? accessor.HasValue(message).ToString() : "n/a")} get={accessor.GetValue(message)}";
        var before = State();
        accessor.SetValue(message, value);
        var set = State();
        accessor.Clear(message);
        return $"presence={field.HasPresence}; unset {before}; set {set}; cleared {State()}";
    }

    private static string Repeated()
    {
        var type = Type(Proto3);
        var message = Catalog.New(type);
        var list = (IList)Field(type, "repeated_int32").Accessor.GetValue(message);
        list.Add(1);
        list.Add(2);
        var nested = (IList)Field(type, "repeated_nested_message").Accessor.GetValue(message);
        var element = Catalog.New(Field(type, "repeated_nested_message").MessageType);
        Field(element.Descriptor, "bb").Accessor.SetValue(element, 5);
        nested.Add(element);
        var bytes = message.ToByteArray();
        var back = type.Parser.ParseFrom(bytes);
        return $"repeated_int32 count={((IList)Field(type, "repeated_int32").Accessor.GetValue(back)).Count}; "
            + $"repeated_nested_message[0].bb={Field(element.Descriptor, "bb").Accessor.GetValue((IMessage)((IList)Field(type, "repeated_nested_message").Accessor.GetValue(back))[0]!)}; "
            + $"round trip equal={back.Equals(message)}";
    }

    private static string MapField()
    {
        var type = Type(Proto3);
        var message = Catalog.New(type);
        var field = Field(type, "map_string_string");
        var map = (IDictionary)field.Accessor.GetValue(message);
        map.Add("one", "uno");
        var key = field.MessageType.FindFieldByNumber(1);
        var value = field.MessageType.FindFieldByNumber(2);
        var back = type.Parser.ParseFrom(message.ToByteArray());
        return $"entry types {key.FieldType}->{value.FieldType}; map[one]={((IDictionary)field.Accessor.GetValue(back))["one"]}";
    }

    private static string Oneof()
    {
        var type = Type(Proto3);
        var oneof = type.Oneofs.Single(o => o.Name == "nested_type");
        var message = Catalog.New(type);
        var before = oneof.Accessor.GetCaseFieldDescriptor(message)?.Name ?? "none";
        var field = Field(type, "single_nested_enum");
        field.Accessor.SetValue(message, Enum(field.EnumType, 2));
        var after = oneof.Accessor.GetCaseFieldDescriptor(message)?.Name;
        oneof.Accessor.Clear(message);
        return $"fields [{string.Join(", ", oneof.Fields.Select(f => f.Name))}]; case unset={before}, set={after}, cleared={oneof.Accessor.GetCaseFieldDescriptor(message)?.Name ?? "none"}";
    }

    private static string AnyRoundTrip()
    {
        var type = Type(Proto3);
        var message = Catalog.New(type);
        Field(type, "single_string").Accessor.SetValue(message, "packed");
        var any = Any.Pack(message);
        var back = any.Unpack(Catalog.Registry);
        var wrapper = Any.Pack(new Int32Value { Value = 1 }).Unpack(Catalog.Registry);
        return $"type_url={any.TypeUrl}; unpacked {back.Descriptor.FullName} equal={back.Equals(message)}; Int32Value -> {wrapper.Descriptor.FullName}";
    }

    private static string Wrappers()
    {
        var type = Type(Proto3);
        var message = Catalog.New(type);
        var field = Field(type, "single_int32_wrapper");
        var unset = field.Accessor.GetValue(message);
        field.Accessor.SetValue(message, 5);
        var set = field.Accessor.GetValue(message);
        field.Accessor.SetValue(message, null);
        var cleared = field.Accessor.GetValue(message);
        return $"field type {field.MessageType.FullName}, presence={field.HasPresence}; unset={unset ?? "null"}, set={set} ({set?.GetType().Name}), set null={cleared ?? "null"}";
    }

    private static string Json()
    {
        const string json = "{ \"a\": 1, \"b\": [true, null, \"x\"], \"c\": { \"d\": 2.5 } }";
        var parsed = JsonParser.Default.Parse(json, Struct.Descriptor);
        var value = JsonParser.Default.Parse("[1, \"two\"]", Google.Protobuf.WellKnownTypes.Value.Descriptor);
        var list = JsonParser.Default.Parse("[null, false]", ListValue.Descriptor);
        return $"Struct -> {JsonFormatter.Default.Format(parsed)}; Value -> {JsonFormatter.Default.Format(value)}; ListValue -> {JsonFormatter.Default.Format(list)}";
    }

    private static string MessageJson()
    {
        var type = Type(Proto3);
        var message = Catalog.New(type);
        Field(type, "single_any").Accessor.SetValue(message, Any.Pack(new Int64Value { Value = 9 }));
        Field(type, "single_int64").Accessor.SetValue(message, 9223372036854775807L);
        Field(type, "standalone_enum").Accessor.SetValue(message, Enum(Field(type, "standalone_enum").EnumType, 1));
        var formatter = new JsonFormatter(JsonFormatter.Settings.Default.WithTypeRegistry(Catalog.Registry));
        var json = formatter.Format(message);
        var back = new JsonParser(JsonParser.Settings.Default.WithTypeRegistry(Catalog.Registry)).Parse(json, type);
        return $"{json}; parsed back equal={back.Equals(message)}";
    }

    private static string Enums()
    {
        var type = Type(Proto3);
        var field = Field(type, "standalone_enum");
        var bar = field.EnumType.FindValueByName("BAR");
        var two = field.EnumType.FindValueByNumber(2);
        var message = Catalog.New(type);
        field.Accessor.SetValue(message, Enum(field.EnumType, bar.Number));
        var read = Convert.ToInt32(field.Accessor.GetValue(message), System.Globalization.CultureInfo.InvariantCulture);
        field.Accessor.SetValue(message, Enum(field.EnumType, 99));
        var open = Convert.ToInt32(field.Accessor.GetValue(message), System.Globalization.CultureInfo.InvariantCulture);
        return $"BAR={bar.Number}, 2={two.Name}; set by number read {read}; unknown 99 kept as {open} (open enum); CLR type {field.EnumType.ClrType?.Name}";
    }

    private static string Extensions()
    {
        var type = Type(Proto2);
        var file = Catalog.Files.Single(f => f.Name.EndsWith("test_all_types_extensions.proto", StringComparison.Ordinal));
        var extensions = Catalog.AllExtensions(file).ToList();
        var int32 = extensions.Single(e => e.FullName == "cel.expr.conformance.proto2.int32_ext");
        var nested = extensions.Single(e => e.FullName == "cel.expr.conformance.proto2.nested_ext");
        var message = Catalog.New(type);
        var before = int32.Accessor.HasValue(message);
        int32.Accessor.SetValue(message, 42);
        var inner = Catalog.New(type);
        Field(type, "single_string").Accessor.SetValue(inner, "inner");
        nested.Accessor.SetValue(message, inner);
        var back = type.Parser.WithExtensionRegistry(Catalog.Extensions).ParseFrom(message.ToByteArray());
        return $"{extensions.Count} extensions [{string.Join(", ", extensions.Select(e => e.Name))}]; int32_ext unset has={before}, "
            + $"after round trip has={int32.Accessor.HasValue(back)} get={int32.Accessor.GetValue(back)}; nested_ext.single_string={Field(type, "single_string").Accessor.GetValue((IMessage)nested.Accessor.GetValue(back))}";
    }

    private static string Proto2Presence()
    {
        var type = Type(Proto2);
        var message = Catalog.New(type);
        var fields = new[] { "single_int32", "single_string", "single_bool", "single_nested_message", "single_int32_wrapper" }.Select(n => Field(type, n));
        return string.Join("; ", fields.Select(f =>
            $"{f.Name} presence={f.HasPresence} has={f.Accessor.HasValue(message)} default={f.Accessor.GetValue(message) ?? "null"} declared default={f.ToProto().DefaultValue}"));
    }

    private static string Proto3Presence()
    {
        var type = Type(Proto3);
        var message = Catalog.New(type);
        var fields = new[] { "single_int32", "single_string", "single_nested_message", "single_int32_wrapper", "standalone_enum", "repeated_int32", "map_string_string" }.Select(n => Field(type, n));
        return string.Join("; ", fields.Select(f =>
        {
            string has;
            try
            {
                has = f.Accessor.HasValue(message).ToString();
            }
            catch (InvalidOperationException e)
            {
                has = $"throws ({e.Message})";
            }

            return $"{f.Name} presence={f.HasPresence} has={has} default={Show(f.Accessor.GetValue(message))}";
        }));
    }

    private static string Show(object? value) => value switch
    {
        null => "null",
        string s => $"\"{s}\"",
        ICollection c => $"{c.GetType().Name}[{c.Count}]",
        _ => value.ToString() ?? "?",
    };

    /// <summary>An enum value of a generated enum, known only by its descriptor.</summary>
    public static object Enum(EnumDescriptor type, int number) => System.Enum.ToObject(type.ClrType, number);
}
