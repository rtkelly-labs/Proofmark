using System.Text;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Cel.Tests.Oracle;

internal static class Shapes
{
    public static readonly ExprType[] TargetPool =
    [
        ExprType.Int, ExprType.Uint, ExprType.Double, ExprType.String, ExprType.Bytes, ExprType.Bool,
        ExprType.Null, ExprType.Timestamp, ExprType.Duration, ExprType.Dyn,
        ExprType.ListOf(ExprType.Int), ExprType.ListOf(ExprType.String), ExprType.ListOf(ExprType.Bool),
        ExprType.ListOf(ExprType.Double), ExprType.ListOf(ExprType.OptionalOf(ExprType.Int)),
        ExprType.ListOf(ExprType.ListOf(ExprType.Int)), ExprType.ListOf(ExprType.MapOf(ExprType.String, ExprType.Int)),
        ExprType.MapOf(ExprType.String, ExprType.Int), ExprType.MapOf(ExprType.Int, ExprType.String),
        ExprType.MapOf(ExprType.Bool, ExprType.Double), ExprType.MapOf(ExprType.String, ExprType.ListOf(ExprType.Int)),
        ExprType.MapOf(ExprType.String, ExprType.OptionalOf(ExprType.Int)),
        ExprType.OptionalOf(ExprType.Int), ExprType.OptionalOf(ExprType.String),
        ExprType.OptionalOf(ExprType.Bool), ExprType.OptionalOf(ExprType.ListOf(ExprType.Int)),
        ExprType.TypeOf(ExprType.Int), ExprType.TypeOf(ExprType.String), ExprType.TypeOf(ExprType.ListOf(ExprType.Int)),
    ];

    private static readonly FunctionOverload[] Custom =
    [
        new("score", null, [ExprType.Int], ExprType.Int),
        new("isPositive", null, [ExprType.Int], ExprType.Bool),
        new("combine", null, [ExprType.String, ExprType.String], ExprType.String),
        new("clamp", null, [ExprType.Int, ExprType.Int], ExprType.Int),
        new("makeMap", null, [ExprType.String, ExprType.Int], ExprType.MapOf(ExprType.String, ExprType.Int)),
        new("listOfInt", null, [ExprType.Int], ExprType.ListOf(ExprType.Int)),
    ];

    public sealed record Synthesized(int Id, string Name, Shape Shape, IReadOnlyList<FunctionOverload> Functions, Dictionary<string, Value> Bindings);

    public static List<Synthesized> Build(int seed = 11)
    {
        var result = new List<Synthesized>();
        // Shape 0: rich full builtin shape, no custom functions.
        result.Add(Make(0, "rich-builtins", seed + 1, full: true, custom: false));
        // Shape 1: sparser subset, no optional variables declared (forced optionals via literals/calls), no custom.
        result.Add(Make(1, "sparse-subset", seed + 2, full: false, custom: false));
        // Shape 2: rich shape + custom shape functions (type-check only at runtime in this evaluator).
        result.Add(Make(2, "shape-functions", seed + 3, full: true, custom: true));
        // Shape 3: nested/dyn shape, different variable names.
        result.Add(Make(3, "nested-dyn", seed + 4, full: true, custom: false, alternateNames: true));
        return result;
    }

    private static Synthesized Make(int id, string name, int seed, bool full, bool custom, bool alternateNames = false)
    {
        var random = new SampleSequence(seed);
        var shape = Shape.Empty;
        var entries = new List<(string Name, ExprType Type)>
        {
            (alternateNames ? "n" : "i", ExprType.Int),
            (alternateNames ? "n2" : "j", ExprType.Int),
            (alternateNames ? "u" : "u", ExprType.Uint),
            (alternateNames ? "d" : "d", ExprType.Double),
            (alternateNames ? "txt" : "s", ExprType.String),
            (alternateNames ? "txt2" : "t", ExprType.String),
            (alternateNames ? "flag" : "b", ExprType.Bool),
            (alternateNames ? "raw" : "by", ExprType.Bytes),
            (alternateNames ? "when" : "ts", ExprType.Timestamp),
            (alternateNames ? "span" : "du", ExprType.Duration),
            (alternateNames ? "numbers" : "xs", ExprType.ListOf(ExprType.Int)),
            (alternateNames ? "words" : "ys", ExprType.ListOf(ExprType.String)),
            (alternateNames ? "flags" : "ls", ExprType.ListOf(ExprType.Bool)),
            (alternateNames ? "matrix" : "matrix", ExprType.ListOf(ExprType.ListOf(ExprType.Int))),
            (alternateNames ? "scores" : "ms", ExprType.MapOf(ExprType.String, ExprType.Int)),
            (alternateNames ? "ages" : "mk", ExprType.MapOf(ExprType.Int, ExprType.String)),
            (alternateNames ? "weights" : "mb", ExprType.MapOf(ExprType.Bool, ExprType.Double)),
            (alternateNames ? "buckets" : "ml", ExprType.MapOf(ExprType.String, ExprType.ListOf(ExprType.Int))),
            (alternateNames ? "maybe" : "opt", ExprType.OptionalOf(ExprType.Int)),
            (alternateNames ? "maybeText" : "opts", ExprType.OptionalOf(ExprType.String)),
            (alternateNames ? "maybeNumbers" : "optxs", ExprType.OptionalOf(ExprType.ListOf(ExprType.Int))),
            (alternateNames ? "maybeMap" : "mapopt", ExprType.MapOf(ExprType.String, ExprType.OptionalOf(ExprType.Int))),
            (alternateNames ? "any" : "any", ExprType.Dyn),
        };

        foreach (var (varName, type) in entries)
        {
            if (!full && type.Kind == TypeKind.Optional)
            {
                continue; // sparse shape exercises synthesized optionals without a matching variable
            }

            if (!full && type.Kind == TypeKind.Map && random.Next(100) < 35)
            {
                continue;
            }

            if (!full && type.Kind == TypeKind.List && random.Next(100) < 20)
            {
                continue;
            }

            shape = shape.WithVariable(varName, type);
        }

        if (!full)
        {
            // Always keep at least one list and one map for macro range selection.
            if (shape.Variable("xs") is null)
            {
                shape = shape.WithVariable("xs", ExprType.ListOf(ExprType.Int));
            }

            if (shape.Variable("ms") is null)
            {
                shape = shape.WithVariable("ms", ExprType.MapOf(ExprType.String, ExprType.Int));
            }
        }

        var functions = custom ? Custom.ToList() : [];
        foreach (var overload in functions)
        {
            shape = shape.WithFunction(overload);
        }

        var bindings = new Dictionary<string, Value>(StringComparer.Ordinal);
        var valueRandom = new SampleSequence(seed * 7919);
        foreach (var varName in shape.VariableNames)
        {
            if (shape.Variable(varName) is { } type)
            {
                bindings[varName] = ValueFor(type, valueRandom, 0);
            }
        }

        return new Synthesized(id, name, shape, functions, bindings);
    }

    private static readonly string[] Strings = ["a", "foo", "true", "1"];

    public static Value ValueFor(ExprType type, SampleSequence random, int depth)
    {
        switch (type.Kind)
        {
            case TypeKind.Dyn when depth > 2:
                return Value.Of(3L);
            case TypeKind.Dyn:
                return Chance(random, 50) ? (Value)Value.Of("dyn") : Value.Of(7L);
            case TypeKind.Null:
                return Value.Null;
            case TypeKind.Bool:
                return Value.Of(random.Next(2) == 0);
            case TypeKind.Int:
                return Value.Of((long)random.Next(1, 5));
            case TypeKind.Uint:
                return Value.Of((ulong)random.Next(1, 5));
            case TypeKind.Double:
                return Value.Of(1.5 + random.Next(0, 4));
            case TypeKind.String:
                return Value.Of(Strings[random.Next(Strings.Length)]);
            case TypeKind.Bytes:
                return Value.OfBytes(Encoding.UTF8.GetBytes("ab"));
            case TypeKind.Timestamp:
                return Value.Timestamp(1_600_000_000L, 0);
            case TypeKind.Duration:
                return Value.Duration(3600, 0);
            case TypeKind.Type:
                return Value.Type(TypeName(type.Arguments[0]));
            case TypeKind.List:
                {
                    var items = new List<Value>();
                    var count = depth > 2 ? 1 : 2;
                    for (var i = 0; i < count; i++)
                    {
                        items.Add(ValueFor(type.Arguments[0], random, depth + 1));
                    }

                    return Value.List(items);
                }
            case TypeKind.Map:
                {
                    var entries = new List<KeyValuePair<Value, Value>>();
                    var keys = KeyValues(type.Arguments[0]);
                    var count = depth > 2 ? 1 : Math.Min(2, keys.Count);
                    for (var i = 0; i < count; i++)
                    {
                        entries.Add(new(keys[i], ValueFor(type.Arguments[1], random, depth + 1)));
                    }

                    return Value.Map(entries);
                }
            case TypeKind.Optional:
                return random.Next(3) == 0
                    ? Value.OptionalNone
                    : Value.OptionalOf(ValueFor(type.Arguments[0], random, depth + 1));
            default:
                return Value.Null;
        }
    }

    private static List<Value> KeyValues(ExprType type) => type.Kind switch
    {
        TypeKind.Bool => [Value.Of(true), Value.Of(false)],
        TypeKind.Int => [Value.Of(1L), Value.Of(2L), Value.Of(3L)],
        TypeKind.Uint => [Value.Of(1UL), Value.Of(2UL), Value.Of(3UL)],
        TypeKind.String => [Value.Of("a"), Value.Of("b"), Value.Of("c")],
        _ => [Value.Of(1L)],
    };

    private static bool Chance(SampleSequence random, int percent) => random.Next(100) < percent;

    private static string TypeName(ExprType type) => type.Kind switch
    {
        TypeKind.Int => "int",
        TypeKind.Uint => "uint",
        TypeKind.Double => "double",
        TypeKind.String => "string",
        TypeKind.Bool => "bool",
        TypeKind.Bytes => "bytes",
        TypeKind.Timestamp => "google.protobuf.Timestamp",
        TypeKind.Duration => "google.protobuf.Duration",
        TypeKind.List => "list",
        TypeKind.Map => "map",
        TypeKind.Null => "null_type",
        TypeKind.Optional => "optional_type",
        TypeKind.Type => "type",
        _ => "dyn",
    };
}
