using System.Text;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Cel.Tests.Oracle;

/// <summary>
/// Type-directed backward generator over an IShape: every choice is made from the expected result type, so printed
/// expressions reparse and pass Checker.Check by construction. It synthesizes scalars, lists, maps, optional types,
/// variables, has/index/select nodes and nested all/exists/exists_one/map/filter/transformList/transformMap/optMap/
/// optFlatMap comprehensions, plus optional map/list literal markers.
/// </summary>
internal sealed class TypedGenerator
{
    private static readonly string[] Predicates = ["contains", "startsWith", "endsWith", "matches"];
    private static readonly string[] Accessors = ["getFullYear", "getMonth", "getDate", "getDayOfWeek", "getDayOfYear", "getHours", "getMinutes", "getSeconds", "getMilliseconds"];
    private readonly IReadOnlyList<FunctionOverload> _customFunctions;
    private readonly SampleSequence _random;
    private readonly List<KeyValuePair<string, ExprType>> _shapeVars = [];
    private int _varCounter;

    public TypedGenerator(IShape shape, IReadOnlyList<FunctionOverload>? customFunctions, int seed)
    {
        _customFunctions = customFunctions ?? [];
        _random = new SampleSequence(seed);
        foreach (var name in shape.VariableNames)
        {
            if (shape.Variable(name) is { } type)
            {
                _shapeVars.Add(new(name, type));
            }
        }
    }

    internal sealed class Scope(Scope? parent)
    {
        private readonly Dictionary<string, ExprType> _locals = new(StringComparer.Ordinal);

        public Scope? Parent { get; } = parent;

        public Scope With(string name, ExprType type)
        {
            var child = new Scope(this);
            child._locals[name] = type;
            return child;
        }

        public IEnumerable<KeyValuePair<string, ExprType>> All()
        {
            for (var scope = this; scope is not null; scope = scope.Parent)
            {
                foreach (var pair in scope._locals)
                {
                    yield return pair;
                }
            }
        }
    }

    private string NextVar() => "v" + (_varCounter++);

    private static ConstantExpr Const(Value value) => new ConstantExpr(value);
    private static ConstantExpr Const(long value) => new ConstantExpr(Value.Of(value));
    private static ConstantExpr Const(ulong value) => new ConstantExpr(Value.Of(value));
    private static ConstantExpr Const(double value) => new ConstantExpr(Value.Of(value));
    private static ConstantExpr Const(string value) => new ConstantExpr(Value.Of(value));
    private static ConstantExpr Const(bool value) => new ConstantExpr(Value.Of(value));
    private static IdentifierExpr Ident(string name) => new IdentifierExpr(name);

    private static CallExpr Call(string function, params Expr[] args) => new CallExpr(null, function, args);
    private static CallExpr Method(Expr target, string function, params Expr[] args) => new CallExpr(target, function, args);
    private static CallExpr Binary(string op, Expr left, Expr right) => new CallExpr(null, op, [left, right]);
    private static CallExpr Unary(string op, Expr operand) => new CallExpr(null, op, [operand]);
    private static CallExpr Conditional(Expr condition, Expr whenTrue, Expr whenFalse) => new CallExpr(null, Operators.Conditional, [condition, whenTrue, whenFalse]);

    private static readonly string[] SimpleStrings = ["a", "foo", "bar", "1", "true", "x"];

    private bool Chance(int percent) => _random.Next(100) < percent;

    private T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];

    private List<(string Name, ExprType Type)> Candidates(ExprType target, Scope scope)
    {
        var result = new List<(string, ExprType)>();
        foreach (var local in scope.All())
        {
            if (local.Value.Equals(target))
            {
                result.Add((local.Key, local.Value));
            }
        }

        foreach (var variable in _shapeVars)
        {
            if (variable.Value.Equals(target))
            {
                result.Add((variable.Key, variable.Value));
            }
        }

        return result;
    }

    private IdentifierExpr? Variable(ExprType target, Scope scope)
    {
        var candidates = Candidates(target, scope);
        return candidates.Count == 0 ? null : Ident(Pick(candidates).Name);
    }

    private sealed record RangeInfo(Expr Expr, bool IsMap, ExprType Item, ExprType PairFirst, ExprType PairSecond);

    private List<RangeInfo> RangeCandidates(Scope scope, bool localsOnly = false)
    {
        var list = new List<RangeInfo>();
        void Offer(string name, ExprType type)
        {
            if (type.Kind == TypeKind.List)
            {
                var elem = type.Arguments[0];
                list.Add(new RangeInfo(Ident(name), false, elem, ExprType.Int, elem));
            }
            else if (type.Kind == TypeKind.Map)
            {
                var key = type.Arguments[0];
                var value = type.Arguments[1];
                list.Add(new RangeInfo(Ident(name), true, key, key, value));
            }
        }

        foreach (var local in scope.All())
        {
            Offer(local.Key, local.Value);
        }

        if (!localsOnly)
        {
            foreach (var variable in _shapeVars)
            {
                Offer(variable.Key, variable.Value);
            }
        }

        return list;
    }

    private RangeInfo MakeRange(ExprType listOrMapType, int depth, Scope scope)
    {
        var expr = Gen(listOrMapType, Math.Max(0, depth - 1), scope);
        if (listOrMapType.Kind == TypeKind.List)
        {
            var elem = listOrMapType.Arguments[0];
            return new RangeInfo(expr, false, elem, ExprType.Int, elem);
        }
        else
        {
            var key = listOrMapType.Arguments[0];
            var value = listOrMapType.Arguments[1];
            return new RangeInfo(expr, true, key, key, value);
        }
    }

    private RangeInfo PickAnyRange(int depth, Scope scope)
    {
        var candidates = RangeCandidates(scope);
        if (candidates.Count > 0 && (depth <= 1 || Chance(70)))
        {
            return Pick(candidates);
        }

        // Synthesize a small list range; element type cycles among simple scalars.
        ExprType[] elementTypes = [ExprType.Int, ExprType.String, ExprType.Bool, ExprType.Double];
        var elem = Pick(elementTypes);
        return MakeRange(ExprType.ListOf(elem), depth, scope);
    }

    private RangeInfo? PickRangeForItem(ExprType itemType, int depth, Scope scope)
    {
        var candidates = RangeCandidates(scope).Where(r => r.Item.Equals(itemType)).ToList();
        if (candidates.Count > 0 && (depth <= 1 || Chance(75)))
        {
            return Pick(candidates);
        }

        // A list literal with the requested item type is always a valid filter/map source.
        if (depth <= 0)
        {
            return candidates.Count > 0 ? Pick(candidates) : MakeRange(ExprType.ListOf(itemType), depth, scope);
        }

        return Chance(60) && candidates.Count > 0 ? Pick(candidates) : MakeRange(ExprType.ListOf(itemType), depth, scope);
    }

    private RangeInfo? PickRangeForPairFirst(ExprType firstType, int depth, Scope scope)
    {
        var candidates = RangeCandidates(scope).Where(r => r.PairFirst.Equals(firstType)).ToList();
        if (candidates.Count > 0 && (depth <= 1 || Chance(75)))
        {
            return Pick(candidates);
        }

        if (firstType.Equals(ExprType.Int))
        {
            return MakeRange(ExprType.ListOf(ExprType.Int), depth, scope);
        }

        if (firstType.Kind is TypeKind.Int or TypeKind.Uint or TypeKind.Bool or TypeKind.String)
        {
            return MakeRange(ExprType.MapOf(firstType, ExprType.Int), depth, scope);
        }

        return candidates.Count > 0 ? Pick(candidates) : null;
    }

    public Expr Gen(ExprType target, int depth, Scope? scope = null)
    {
        scope ??= new Scope(null);
        if (depth <= 0)
        {
            return Atomic(target, scope);
        }

        return target.Kind switch
        {
            TypeKind.Null => Atomic(target, scope),
            TypeKind.Bool => GenBool(target, depth, scope),
            TypeKind.Int => GenInt(target, depth, scope),
            TypeKind.Uint => GenUint(target, depth, scope),
            TypeKind.Double => GenDouble(target, depth, scope),
            TypeKind.String => GenString(target, depth, scope),
            TypeKind.Bytes => GenBytes(target, depth, scope),
            TypeKind.List => GenList(target, depth, scope),
            TypeKind.Map => GenMap(target, depth, scope),
            TypeKind.Optional => GenOptional(target, depth, scope),
            TypeKind.Timestamp => GenTimestamp(target, depth, scope),
            TypeKind.Duration => GenDuration(target, depth, scope),
            TypeKind.Type => GenType(target, depth, scope),
            TypeKind.Dyn => GenDyn(target, depth, scope),
            _ => Atomic(target, scope),
        };
    }

    private Expr Atomic(ExprType target, Scope scope)
    {
        // A variable of the exact target type is always the safest atom.
        if (Variable(target, scope) is { } variable && Chance(60))
        {
            return variable;
        }

        switch (target.Kind)
        {
            case TypeKind.Null:
                return Const(Value.Null);
            case TypeKind.Bool:
                return Const(Chance(50));
            case TypeKind.Int:
                return Const((long)_random.Next(-20, 40));
            case TypeKind.Uint:
                return Const((ulong)_random.Next(0, 40));
            case TypeKind.Double:
                return Const(_random.Next(-10, 30) + 0.5);
            case TypeKind.String:
                return Const(Pick(SimpleStrings));
            case TypeKind.Bytes:
                return Const(Value.OfBytes(Encoding.UTF8.GetBytes(Pick(SimpleStrings))));
            case TypeKind.Timestamp:
                return Call("timestamp", Const("2020-01-01T00:00:00Z"));
            case TypeKind.Duration:
                return Call("duration", Const("1h"));
            case TypeKind.List:
                return MakeListLiteral(target, 0, scope);
            case TypeKind.Map:
                return MakeMapLiteral(target, 0, scope);
            case TypeKind.Optional:
                return (Expr?)Variable(target, scope) ?? Method(Ident("optional"), "of", [Gen(target.Arguments[0], 0, scope)]);
            case TypeKind.Type:
                return MakeType(target, 0, scope);
            case TypeKind.Dyn:
                return (Expr?)Variable(target, scope) ?? Call("dyn", [Gen(ExprType.Int, 0, scope)]);
            default:
                return (Expr?)Variable(target, scope) ?? Const(Value.Null);
        }
    }

    private Expr GenDyn(ExprType target, int depth, Scope scope)
    {
        if (Variable(target, scope) is { } v && Chance(30))
        {
            return v;
        }

        if (Chance(20))
        {
            return Conditional(
                Gen(ExprType.Bool, depth - 1, scope),
                Call("dyn", [Gen(ExprType.Int, depth - 1, scope)]),
                Call("dyn", [Gen(ExprType.String, depth - 1, scope)]));
        }

        ExprType[] inner = [ExprType.Int, ExprType.String, ExprType.Bool, ExprType.ListOf(ExprType.Int), ExprType.MapOf(ExprType.String, ExprType.Int)];
        return Call("dyn", [Gen(Pick(inner), depth - 1, scope)]);
    }

    private Expr GenType(ExprType target, int depth, Scope scope)
    {
        if (Variable(target, scope) is { } v && Chance(20))
        {
            return v;
        }

        return MakeType(target, depth, scope);
    }

    private CallExpr MakeType(ExprType target, int depth, Scope scope)
    {
        var inner = target.Arguments[0];
        return Call("type", [Gen(inner, depth, scope)]);
    }

    private Expr GenBool(ExprType target, int depth, Scope scope)
    {
        if (depth <= 0)
        {
            return Atomic(target, scope);
        }

        var choice = _random.Next(100);
        if (choice < 14)
        {
            return (Expr?)Variable(target, scope) ?? Const(Chance(50));
        }

        if (choice < 24)
        {
            return Unary(Operators.Not, Gen(ExprType.Bool, depth - 1, scope));
        }

        if (choice < 36)
        {
            return Binary(Chance(50) ? Operators.And : Operators.Or, Gen(ExprType.Bool, depth - 1, scope), Gen(ExprType.Bool, depth - 1, scope));
        }

        if (choice < 46)
        {
            return Conditional(Gen(ExprType.Bool, depth - 1, scope), Gen(ExprType.Bool, depth - 1, scope), Gen(ExprType.Bool, depth - 1, scope));
        }

        if (choice < 58)
        {
            ExprType[] comparable =
            [
                ExprType.Int, ExprType.Uint, ExprType.Double, ExprType.String, ExprType.Bytes, ExprType.Bool,
                ExprType.Null, ExprType.Timestamp, ExprType.Duration, ExprType.ListOf(ExprType.Int),
                ExprType.MapOf(ExprType.String, ExprType.Int), ExprType.OptionalOf(ExprType.Int),
            ];
            var t = Pick(comparable);
            return Binary(Chance(50) ? Operators.Equal : Operators.NotEqual, Gen(t, depth - 1, scope), Gen(t, depth - 1, scope));
        }

        if (choice < 68)
        {
            ExprType[] ordered = [ExprType.Int, ExprType.Uint, ExprType.Double, ExprType.String, ExprType.Bytes, ExprType.Bool, ExprType.Timestamp, ExprType.Duration];
            var t = Pick(ordered);
            string op = Pick(new[] { Operators.Less, Operators.LessOrEqual, Operators.Greater, Operators.GreaterOrEqual });
            return Binary(op, Gen(t, depth - 1, scope), Gen(t, depth - 1, scope));
        }

        if (choice < 82)
        {
            return GenMacroBool(depth, scope);
        }

        if (choice < 88)
        {
            // in: item in a list or map
            var range = PickAnyRange(depth, scope);
            if (range.IsMap)
            {
                return Binary(Operators.In, Gen(range.PairFirst, depth - 1, scope), range.Expr);
            }

            return Binary(Operators.In, Gen(range.Item, depth - 1, scope), range.Expr);
        }

        if (choice < 92)
        {
            // has(m.f)
            var map = SelectMapString(depth, scope);
            return new SelectExpr(map, "f", true);
        }

        if (choice < 96)
        {
            // string receiver predicates and optional hasValue
            if (Chance(70))
            {
                string fn = Pick(Predicates);
                return Method(Gen(ExprType.String, depth - 1, scope), fn, Gen(ExprType.String, depth - 1, scope));
            }

            ExprType optType = Chance(50) ? ExprType.OptionalOf(ExprType.Int) : ExprType.OptionalOf(ExprType.String);
            return Method(Gen(optType, depth - 1, scope), "hasValue");
        }

        if (choice < 98)
        {
            return Call("bool", [Gen(Chance(50) ? ExprType.String : ExprType.Bool, depth - 1, scope)]);
        }

        if (TryCustom(target, depth, scope) is { } custom)
        {
            return custom;
        }

        return Const(Chance(50));
    }

    private CallExpr GenMacroBool(int depth, Scope scope)
    {
        var range = PickAnyRange(depth, scope);
        var choice = _random.Next(100);
        if (choice < 24)
        {
            var v = NextVar();
            var inner = scope.With(v, range.Item);
            return Method(range.Expr, "all", Ident(v), Gen(ExprType.Bool, depth - 1, inner));
        }

        if (choice < 46)
        {
            var v = NextVar();
            var inner = scope.With(v, range.Item);
            return Method(range.Expr, "exists", Ident(v), Gen(ExprType.Bool, depth - 1, inner));
        }

        if (choice < 60)
        {
            var v = NextVar();
            var inner = scope.With(v, range.Item);
            return Method(range.Expr, "exists_one", Ident(v), Gen(ExprType.Bool, depth - 1, inner));
        }

        if (choice < 76)
        {
            var a = NextVar();
            var b = NextVar();
            var inner = scope.With(a, range.PairFirst).With(b, range.PairSecond);
            return Method(range.Expr, "all", Ident(a), Ident(b), Gen(ExprType.Bool, depth - 1, inner));
        }

        if (choice < 90)
        {
            var x = NextVar();
            var y = NextVar();
            var inner = scope.With(x, range.PairFirst).With(y, range.PairSecond);
            return Method(range.Expr, "exists", Ident(x), Ident(y), Gen(ExprType.Bool, depth - 1, inner));
        }

        var ex1 = NextVar();
        var ex2 = NextVar();
        var exInner = scope.With(ex1, range.PairFirst).With(ex2, range.PairSecond);
        return Method(range.Expr, "existsOne", Ident(ex1), Ident(ex2), Gen(ExprType.Bool, depth - 1, exInner));
    }

    private Expr SelectMapString(int depth, Scope scope)
    {
        var candidates = new List<Expr>();
        foreach (var local in scope.All())
        {
            if (local.Value.Kind == TypeKind.Map && local.Value.Arguments[0].Equals(ExprType.String))
            {
                candidates.Add(Ident(local.Key));
            }
        }

        foreach (var variable in _shapeVars)
        {
            if (variable.Value.Kind == TypeKind.Map && variable.Value.Arguments[0].Equals(ExprType.String))
            {
                candidates.Add(Ident(variable.Key));
            }
        }

        if (candidates.Count > 0 && Chance(75))
        {
            return Pick(candidates);
        }

        return Gen(ExprType.MapOf(ExprType.String, ExprType.Int), Math.Max(0, depth - 1), scope);
    }

    private Expr GenInt(ExprType target, int depth, Scope scope)
    {
        if (depth <= 0)
        {
            return Atomic(target, scope);
        }

        var choice = _random.Next(100);
        if (choice < 12)
        {
            return (Expr?)Variable(target, scope) ?? Const((long)_random.Next(-20, 40));
        }

        if (choice < 34)
        {
            string op = Pick(new[] { Operators.Add, Operators.Subtract, Operators.Multiply, Operators.Divide, Operators.Remainder });
            var left = Gen(ExprType.Int, depth - 1, scope);
            var right = op is Operators.Divide or Operators.Remainder
                ? (Chance(70) ? Const((long)_random.Next(1, 9)) : Gen(ExprType.Int, depth - 1, scope))
                : Gen(ExprType.Int, depth - 1, scope);
            return Binary(op, left, right);
        }

        if (choice < 42)
        {
            return Unary(Operators.Negate, Gen(ExprType.Int, depth - 1, scope));
        }

        if (choice < 50)
        {
            return Conditional(Gen(ExprType.Bool, depth - 1, scope), Gen(ExprType.Int, depth - 1, scope), Gen(ExprType.Int, depth - 1, scope));
        }

        if (choice < 60)
        {
            // size of string, bytes, list or map
            ExprType[] sized = [ExprType.String, ExprType.Bytes, ExprType.ListOf(ExprType.Int), ExprType.MapOf(ExprType.String, ExprType.Int), ExprType.ListOf(ExprType.String)];
            return Call("size", Gen(Pick(sized), depth - 1, scope));
        }

        if (choice < 68)
        {
            // int(...) conversion
            ExprType[] from = [ExprType.Int, ExprType.Uint, ExprType.Double, ExprType.String, ExprType.Timestamp];
            return Call("int", Gen(Pick(from), depth - 1, scope));
        }

        if (choice < 82)
        {
            // filter(...).size()
            var range = PickAnyRange(depth, scope);
            var v = NextVar();
            var inner = scope.With(v, range.Item);
            var filtered = Method(range.Expr, "filter", Ident(v), Gen(ExprType.Bool, depth - 1, inner));
            return Call("size", filtered);
        }

        if (choice < 93)
        {
            // timestamp accessor
            var ts = Gen(ExprType.Timestamp, depth - 1, scope);
            string fn = Pick(Accessors);
            return fn is "getHours" or "getMinutes" or "getSeconds" or "getMilliseconds"
                ? Method(ts, fn)
                : Chance(50) ? Method(ts, fn) : Method(ts, fn, Const("UTC"));
        }

        if (choice < 97)
        {
            // indexing a list(int)
            return new CallExpr(
                null,
                Operators.Index,
                [Gen(ExprType.ListOf(ExprType.Int), depth - 1, scope), Const((long)_random.Next(0, 3))]);
        }

        if (TryCustom(target, depth, scope) is { } custom)
        {
            return custom;
        }

        return Const((long)_random.Next(-20, 40));
    }

    private Expr GenUint(ExprType target, int depth, Scope scope)
    {
        if (depth <= 0)
        {
            return Atomic(target, scope);
        }

        var choice = _random.Next(100);
        if (choice < 15)
        {
            return (Expr?)Variable(target, scope) ?? Const((ulong)_random.Next(0, 40));
        }

        if (choice < 48)
        {
            string op = Pick(new[] { Operators.Add, Operators.Subtract, Operators.Multiply, Operators.Divide, Operators.Remainder });
            var left = Gen(ExprType.Uint, depth - 1, scope);
            var right = op is Operators.Divide or Operators.Remainder
                ? (Chance(70) ? Const((ulong)_random.Next(1, 9)) : Gen(ExprType.Uint, depth - 1, scope))
                : Gen(ExprType.Uint, depth - 1, scope);
            return Binary(op, left, right);
        }

        if (choice < 65)
        {
            return Conditional(Gen(ExprType.Bool, depth - 1, scope), Gen(ExprType.Uint, depth - 1, scope), Gen(ExprType.Uint, depth - 1, scope));
        }

        if (choice < 88)
        {
            ExprType[] from = [ExprType.Int, ExprType.Double, ExprType.String];
            return Call("uint", Gen(Pick(from), depth - 1, scope));
        }

        if (TryCustom(target, depth, scope) is { } custom)
        {
            return custom;
        }

        return Const((ulong)_random.Next(0, 40));
    }

    private Expr GenDouble(ExprType target, int depth, Scope scope)
    {
        if (depth <= 0)
        {
            return Atomic(target, scope);
        }

        var choice = _random.Next(100);
        if (choice < 15)
        {
            return (Expr?)Variable(target, scope) ?? Const(_random.Next(-5, 20) + 0.25);
        }

        if (choice < 50)
        {
            string op = Pick(new[] { Operators.Add, Operators.Subtract, Operators.Multiply, Operators.Divide });
            var left = Gen(ExprType.Double, depth - 1, scope);
            var right = op == Operators.Divide
                ? (Chance(70) ? Const(_random.Next(1, 9) + 0.5) : Gen(ExprType.Double, depth - 1, scope))
                : Gen(ExprType.Double, depth - 1, scope);
            return Binary(op, left, right);
        }

        if (choice < 62)
        {
            return Unary(Operators.Negate, Gen(ExprType.Double, depth - 1, scope));
        }

        if (choice < 74)
        {
            return Conditional(Gen(ExprType.Bool, depth - 1, scope), Gen(ExprType.Double, depth - 1, scope), Gen(ExprType.Double, depth - 1, scope));
        }

        if (choice < 92)
        {
            ExprType[] from = [ExprType.Int, ExprType.Uint, ExprType.String];
            return Call("double", Gen(Pick(from), depth - 1, scope));
        }

        if (TryCustom(target, depth, scope) is { } custom)
        {
            return custom;
        }

        return Const(_random.Next(-5, 20) + 0.25);
    }

    private Expr GenString(ExprType target, int depth, Scope scope)
    {
        if (depth <= 0)
        {
            return Atomic(target, scope);
        }

        var choice = _random.Next(100);
        if (choice < 18)
        {
            return (Expr?)Variable(target, scope) ?? Const(Pick(SimpleStrings));
        }

        if (choice < 44)
        {
            return Binary(Operators.Add, Gen(ExprType.String, depth - 1, scope), Gen(ExprType.String, depth - 1, scope));
        }

        if (choice < 58)
        {
            return Conditional(Gen(ExprType.Bool, depth - 1, scope), Gen(ExprType.String, depth - 1, scope), Gen(ExprType.String, depth - 1, scope));
        }

        if (choice < 92)
        {
            ExprType[] from = [ExprType.Int, ExprType.Uint, ExprType.Double, ExprType.Bool, ExprType.Bytes, ExprType.String, ExprType.Timestamp, ExprType.Duration];
            return Call("string", Gen(Pick(from), depth - 1, scope));
        }

        if (TryCustom(target, depth, scope) is { } custom)
        {
            return custom;
        }

        return Const(Pick(SimpleStrings));
    }

    private Expr GenBytes(ExprType target, int depth, Scope scope)
    {
        if (depth <= 0)
        {
            return Atomic(target, scope);
        }

        var choice = _random.Next(100);
        if (choice < 20)
        {
            return (Expr?)Variable(target, scope) ?? Const(Value.OfBytes(Encoding.UTF8.GetBytes(Pick(SimpleStrings))));
        }

        if (choice < 50)
        {
            return Binary(Operators.Add, Gen(ExprType.Bytes, depth - 1, scope), Gen(ExprType.Bytes, depth - 1, scope));
        }

        if (choice < 65)
        {
            return Conditional(Gen(ExprType.Bool, depth - 1, scope), Gen(ExprType.Bytes, depth - 1, scope), Gen(ExprType.Bytes, depth - 1, scope));
        }

        if (choice < 90)
        {
            return Call("bytes", Gen(Chance(50) ? ExprType.String : ExprType.Bytes, depth - 1, scope));
        }

        if (TryCustom(target, depth, scope) is { } custom)
        {
            return custom;
        }

        return Const(Value.OfBytes(Encoding.UTF8.GetBytes(Pick(SimpleStrings))));
    }

    private ListExpr MakeListLiteral(ExprType target, int depth, Scope scope)
    {
        var elem = target.Arguments[0];
        var count = depth <= 0 ? 1 : _random.Next(1, 4);
        var elements = new List<Expr>();
        var optionalPositions = new List<int>();
        for (var i = 0; i < count; i++)
        {
            if (depth > 0 && Chance(15))
            {
                optionalPositions.Add(i);
                elements.Add(Gen(ExprType.OptionalOf(elem), Math.Max(0, depth - 1), scope));
            }
            else
            {
                elements.Add(Gen(elem, Math.Max(0, depth - 1), scope));
            }
        }

        return new ListExpr(elements, default, optionalPositions.Count == 0 ? null : optionalPositions);
    }

    private Expr GenList(ExprType target, int depth, Scope scope)
    {
        if (depth <= 0)
        {
            return (Expr?)Variable(target, scope) ?? MakeListLiteral(target, 0, scope);
        }

        var choice = _random.Next(100);
        if (choice < 14)
        {
            return (Expr?)Variable(target, scope) ?? MakeListLiteral(target, depth, scope);
        }

        if (choice < 34)
        {
            return MakeListLiteral(target, depth, scope);
        }

        if (choice < 42)
        {
            return Conditional(Gen(ExprType.Bool, depth - 1, scope), Gen(target, depth - 1, scope), Gen(target, depth - 1, scope));
        }

        if (choice < 50)
        {
            return Binary(Operators.Add, Gen(target, depth - 1, scope), Gen(target, depth - 1, scope));
        }

        if (choice < 72)
        {
            // map over any range into List(T); optionally filtered
            var range = PickAnyRange(depth, scope);
            var v = NextVar();
            var inner = scope.With(v, range.Item);
            if (Chance(35))
            {
                return Method(
                    range.Expr,
                    "map",
                    Ident(v),
                    Gen(ExprType.Bool, depth - 1, inner),
                    Gen(target.Arguments[0], depth - 1, inner));
            }

            return Method(range.Expr, "map", Ident(v), Gen(target.Arguments[0], depth - 1, inner));
        }

        if (choice < 86)
        {
            // filter over a range whose item type matches the target element type
            var range = PickRangeForItem(target.Arguments[0], depth, scope);
            if (range is not null)
            {
                var v = NextVar();
                var inner = scope.With(v, range.Item);
                return Method(range.Expr, "filter", Ident(v), Gen(ExprType.Bool, depth - 1, inner));
            }
        }

        if (choice < 95)
        {
            // transformList two variables, optionally filtered
            var range = PickAnyRange(depth, scope);
            var a = NextVar();
            var b = NextVar();
            var inner = scope.With(a, range.PairFirst).With(b, range.PairSecond);
            if (Chance(40))
            {
                return Method(
                    range.Expr,
                    "transformList",
                    Ident(a),
                    Ident(b),
                    Gen(ExprType.Bool, depth - 1, inner),
                    Gen(target.Arguments[0], depth - 1, inner));
            }

            return Method(range.Expr, "transformList", Ident(a), Ident(b), Gen(target.Arguments[0], depth - 1, inner));
        }

        if (TryCustom(target, depth, scope) is { } custom)
        {
            return custom;
        }

        return MakeListLiteral(target, depth, scope);
    }

    private MapExpr MakeMapLiteral(ExprType target, int depth, Scope scope)
    {
        var key = target.Arguments[0];
        var value = target.Arguments[1];
        var count = depth <= 0 ? 1 : _random.Next(1, 4);
        var entries = new List<MapEntry>();
        for (var i = 0; i < count; i++)
        {
            var entry = new MapEntry(Gen(key, Math.Max(0, depth - 1), scope), Gen(value, Math.Max(0, depth - 1), scope));
            if (depth > 0 && Chance(15))
            {
                entry = entry with
                {
                    Value = Gen(ExprType.OptionalOf(value), Math.Max(0, depth - 1), scope),
                    IsOptional = true,
                };
            }

            entries.Add(entry);
        }

        return new MapExpr(entries);
    }

    private Expr GenMap(ExprType target, int depth, Scope scope)
    {
        if (depth <= 0)
        {
            return (Expr?)Variable(target, scope) ?? MakeMapLiteral(target, 0, scope);
        }

        var key = target.Arguments[0];
        var value = target.Arguments[1];
        var choice = _random.Next(100);
        if (choice < 15)
        {
            return (Expr?)Variable(target, scope) ?? MakeMapLiteral(target, depth, scope);
        }

        if (choice < 36)
        {
            return MakeMapLiteral(target, depth, scope);
        }

        if (choice < 46)
        {
            return Conditional(Gen(ExprType.Bool, depth - 1, scope), Gen(target, depth - 1, scope), Gen(target, depth - 1, scope));
        }

        if (choice < 60)
        {
            // transformMap: result key is the range's PairFirst (int for a list, map key for a map)
            var range = PickRangeForPairFirst(key, depth, scope);
            if (range is not null)
            {
                var a = NextVar();
                var b = NextVar();
                var inner = scope.With(a, range.PairFirst).With(b, range.PairSecond);
                if (Chance(40))
                {
                    return Method(
                        range.Expr,
                        "transformMap",
                        Ident(a),
                        Ident(b),
                        Gen(ExprType.Bool, depth - 1, inner),
                        Gen(value, depth - 1, inner));
                }

                return Method(range.Expr, "transformMap", Ident(a), Ident(b), Gen(value, depth - 1, inner));
            }
        }

        if (TryCustom(target, depth, scope) is { } custom)
        {
            return custom;
        }

        return MakeMapLiteral(target, depth, scope);
    }

    private Expr GenOptional(ExprType target, int depth, Scope scope)
    {
        if (depth <= 0)
        {
            return (Expr?)Variable(target, scope) ?? Method(Ident("optional"), "of", [Gen(target.Arguments[0], 0, scope)]);
        }

        var inner = target.Arguments[0];
        var choice = _random.Next(100);
        if (choice < 15)
        {
            return (Expr?)Variable(target, scope) ?? Method(Ident("optional"), "of", [Gen(inner, depth - 1, scope)]);
        }

        if (choice < 34)
        {
            return Method(Ident("optional"), "of", [Gen(inner, depth - 1, scope)]);
        }

        if (choice < 46)
        {
            // conditional with optional.none() and optional.of(x): branches unify to Optional(inner)
            var cond = Gen(ExprType.Bool, depth - 1, scope);
            var none = Method(Ident("optional"), "none");
            var some = Method(Ident("optional"), "of", [Gen(inner, depth - 1, scope)]);
            var noneFirst = Chance(50);
            return Conditional(cond, noneFirst ? none : some, noneFirst ? some : none);
        }

        if (choice < 58)
        {
            return Conditional(Gen(ExprType.Bool, depth - 1, scope), Gen(target, depth - 1, scope), Gen(target, depth - 1, scope));
        }

        if (choice < 74)
        {
            // optMap over an optional range
            var sourceType = ChooseOptionalSource(depth, scope);
            var range = Gen(sourceType, depth - 1, scope);
            var v = NextVar();
            var innerScope = scope.With(v, sourceType.Arguments[0]);
            return Method(range, "optMap", Ident(v), Gen(inner, depth - 1, innerScope));
        }

        if (choice < 86)
        {
            // optFlatMap: transform itself gives Optional(inner)
            var sourceType = ChooseOptionalSource(depth, scope);
            var range = Gen(sourceType, depth - 1, scope);
            var v = NextVar();
            var innerScope = scope.With(v, sourceType.Arguments[0]);
            return Method(range, "optFlatMap", Ident(v), Gen(target, depth - 1, innerScope));
        }

        if (choice < 94)
        {
            // list[?i] -> Optional(element) when inner is the list element type
            var candidates = new List<Expr>();
            foreach (var local in scope.All())
            {
                if (local.Value.Kind == TypeKind.List && local.Value.Arguments[0].Equals(inner))
                {
                    candidates.Add(Ident(local.Key));
                }
            }

            foreach (var variable in _shapeVars)
            {
                if (variable.Value.Kind == TypeKind.List && variable.Value.Arguments[0].Equals(inner))
                {
                    candidates.Add(Ident(variable.Key));
                }
            }

            if (candidates.Count > 0)
            {
                return new CallExpr(null, Operators.OptionalIndex, [Pick(candidates), Const((long)_random.Next(0, 3))]);
            }
        }

        if (choice < 100)
        {
            // map[?k] -> Optional(value) if map's value type is inner; or m.?f on map(string, inner)
            var indexCandidates = new List<(Expr Expr, ExprType Key)>();
            var selectCandidates = new List<Expr>();
            foreach (var local in scope.All())
            {
                if (local.Value.Kind == TypeKind.Map && local.Value.Arguments[1].Equals(inner))
                {
                    indexCandidates.Add((Ident(local.Key), local.Value.Arguments[0]));
                    if (local.Value.Arguments[0].Equals(ExprType.String))
                    {
                        selectCandidates.Add(Ident(local.Key));
                    }
                }
            }

            foreach (var variable in _shapeVars)
            {
                if (variable.Value.Kind == TypeKind.Map && variable.Value.Arguments[1].Equals(inner))
                {
                    indexCandidates.Add((Ident(variable.Key), variable.Value.Arguments[0]));
                    if (variable.Value.Arguments[0].Equals(ExprType.String))
                    {
                        selectCandidates.Add(Ident(variable.Key));
                    }
                }
            }

            var useSelect = selectCandidates.Count > 0 && (indexCandidates.Count == 0 || Chance(50));
            if (useSelect)
            {
                return new CallExpr(null, Operators.OptionalSelect, [Pick(selectCandidates), Const("f")]);
            }

            if (indexCandidates.Count > 0)
            {
                var pick = Pick(indexCandidates);
                return new CallExpr(null, Operators.OptionalIndex, [pick.Expr, Gen(pick.Key, depth - 1, scope)]);
            }
        }

        return Method(Ident("optional"), "of", [Gen(inner, depth - 1, scope)]);
    }

    private ExprType ChooseOptionalSource(int depth, Scope scope)
    {
        // Prefer an optional variable already in scope or shape.
        var have = new List<ExprType>();
        foreach (var local in scope.All())
        {
            if (local.Value.Kind == TypeKind.Optional)
            {
                have.Add(local.Value);
            }
        }

        foreach (var variable in _shapeVars)
        {
            if (variable.Value.Kind == TypeKind.Optional)
            {
                have.Add(variable.Value);
            }
        }

        if (have.Count > 0 && Chance(70))
        {
            return Pick(have);
        }

        ExprType[] inner = [ExprType.Int, ExprType.String, ExprType.Bool, ExprType.Double];
        return ExprType.OptionalOf(Pick(inner));
    }

    private Expr GenTimestamp(ExprType target, int depth, Scope scope)
    {
        if (depth <= 0)
        {
            return Atomic(target, scope);
        }

        var choice = _random.Next(100);
        if (choice < 22)
        {
            return (Expr?)Variable(target, scope) ?? Call("timestamp", Const("2020-01-01T00:00:00Z"));
        }

        if (choice < 42)
        {
            ExprType[] from = [ExprType.String, ExprType.Int, ExprType.Timestamp];
            return Call("timestamp", Gen(Pick(from), depth - 1, scope));
        }

        if (choice < 62)
        {
            return Binary(Operators.Add, Gen(ExprType.Timestamp, depth - 1, scope), Gen(ExprType.Duration, depth - 1, scope));
        }

        if (choice < 74)
        {
            return Binary(Operators.Subtract, Gen(ExprType.Timestamp, depth - 1, scope), Gen(ExprType.Duration, depth - 1, scope));
        }

        if (choice < 88)
        {
            return Conditional(Gen(ExprType.Bool, depth - 1, scope), Gen(ExprType.Timestamp, depth - 1, scope), Gen(ExprType.Timestamp, depth - 1, scope));
        }

        if (TryCustom(target, depth, scope) is { } custom)
        {
            return custom;
        }

        return Call("timestamp", Const("2020-01-01T00:00:00Z"));
    }

    private Expr GenDuration(ExprType target, int depth, Scope scope)
    {
        if (depth <= 0)
        {
            return Atomic(target, scope);
        }

        var choice = _random.Next(100);
        if (choice < 20)
        {
            return (Expr?)Variable(target, scope) ?? Call("duration", Const("1h"));
        }

        if (choice < 42)
        {
            return Call("duration", Gen(Chance(50) ? ExprType.String : ExprType.Duration, depth - 1, scope));
        }

        if (choice < 60)
        {
            // timestamp - timestamp -> duration
            return Binary(Operators.Subtract, Gen(ExprType.Timestamp, depth - 1, scope), Gen(ExprType.Timestamp, depth - 1, scope));
        }

        if (choice < 76)
        {
            string op = Chance(50) ? Operators.Add : Operators.Subtract;
            return Binary(op, Gen(ExprType.Duration, depth - 1, scope), Gen(ExprType.Duration, depth - 1, scope));
        }

        if (choice < 90)
        {
            return Conditional(Gen(ExprType.Bool, depth - 1, scope), Gen(ExprType.Duration, depth - 1, scope), Gen(ExprType.Duration, depth - 1, scope));
        }

        if (TryCustom(target, depth, scope) is { } custom)
        {
            return custom;
        }

        return Call("duration", Const("1h"));
    }

    private CallExpr? TryCustom(ExprType target, int depth, Scope scope)
    {
        var overloads = _customFunctions
            .Where(o => o.Receiver is null && string.IsNullOrEmpty(o.Name) == false && o.Result.Equals(target))
            .Where(o => o.Parameters.All(p => p.Kind is not (TypeKind.Parameter or TypeKind.Error or TypeKind.Function or TypeKind.Dyn)))
            .ToList();
        if (overloads.Count == 0 || !Chance(25))
        {
            return null;
        }

        var overload = Pick(overloads);
        var args = overload.Parameters.Select(p => Gen(p, Math.Max(0, depth - 1), scope)).ToArray();
        return new CallExpr(null, overload.Name, args);
    }
}
