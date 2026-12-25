using System.Globalization;
using Proofmark.Backends.Binding;
using Proofmark.Backends.Protocol;
using Proofmark.Claims;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using ListValue = Proofmark.Backends.Protocol.ListValue;
using MapValue = Proofmark.Backends.Protocol.MapValue;

namespace Proofmark.Backends.Running;

/// <summary>What one passed function was called with, under every name a claim can call it by.</summary>
internal sealed class CallRecord(string name)
{
    /// <summary>The name the claim gives it, or the parameter it was passed at.</summary>
    public string Name { get; set; } = name;

    /// <summary>The parameter it was passed at; null until it is passed.</summary>
    public string? Parameter { get; set; }

    /// <summary>Each call's arguments, in order.</summary>
    public List<IReadOnlyList<HostValue>> Calls { get; } = [];

    /// <summary>What a stand-in gives: the default of its parameter's result type.</summary>
    public HostValue Default { get; set; } = CelValue.Null;

    /// <summary>Whether it is a stand-in, which the claim names and never defines.</summary>
    public bool StandsIn { get; init; }
}

/// <summary>
/// Evaluates one claim's expressions: the backend's members and the claim's own functions are called here, and every
/// other part is CEL's, evaluated by its evaluator over the values the calls gave.
/// </summary>
/// <param name="backend">The backend.</param>
/// <param name="names">What names mean in the claim's block.</param>
/// <param name="definitions">The block's definitions.</param>
internal sealed class ClaimEvaluation(BackendConnection backend, MemberNames names, IReadOnlyDictionary<string, ClaimText> definitions)
{
    /// <summary>What a macro over a backend's value names it by; no claim can write it.</summary>
    private const string Range = "__range";

    private static readonly Dictionary<string, HostValue> NoLocals = new(StringComparer.Ordinal);

    private readonly Dictionary<string, HostValue> _defined = new(StringComparer.Ordinal);
    private readonly HashSet<string> _defining = new(StringComparer.Ordinal);

    /// <summary>Every function the claim passed, in the order it was first named.</summary>
    public Dictionary<Closure, CallRecord> Functions { get; } = [];

    /// <summary>Whether the header's member was called, which a claim under it must do.</summary>
    public bool CalledMember { get; private set; }

    /// <summary>The value of an expression.</summary>
    public HostValue Value(Expr expression) => Value(expression, NoLocals);

    /// <summary>The value of an input or an argument, where a name nothing defines is a stand-in for a function.</summary>
    public HostValue Argument(Expr expression, IReadOnlyDictionary<string, HostValue> locals) =>
        expression is IdentifierExpr { Name: var name } && !locals.ContainsKey(name) && !definitions.ContainsKey(name) && names.Resolve(name) is null
            ? StandIn(name)
            : Value(expression, locals);

    /// <summary>Calls the operation with the claim's inputs before its own arguments, at the member the block documents.</summary>
    public HostValue Operation(Expr operation, IReadOnlyList<Argument> inputs, IReadOnlyDictionary<string, HostValue> locals)
    {
        switch (operation)
        {
            // The documented member in a chain takes the inputs: "a,b" -- split(",").size() is split("a,b", ",").size().
            case CallExpr { Target: { } target } call when Documented(target):
                return Method(Operation(target, inputs, locals), call, locals);
            case SelectExpr { IsTest: false } select when Documented(select.Operand):
                return Field(Operation(select.Operand, inputs, locals), select.Field);
            case ComprehensionExpr loop when Documented(loop.Range):
                return Looped(loop, Operation(loop.Range, inputs, locals), locals);
            case CallExpr { Target: null } call when call.Function != names.Own && CelNames.Defines(call) && call.Arguments.Count > 0 && Documented(call.Arguments[0]):
                return Applied(call, null, [Operation(call.Arguments[0], inputs, locals), .. call.Arguments.Skip(1).Select(argument => Value(argument, locals))]);
            case CallExpr call when call.Target is null && !CelNames.Defines(call) && Function(call.Function, locals) is { } function:
                return function.Closure.Invoke([.. inputs.Select(static input => input.Value), .. call.Arguments.Select(argument => Argument(argument, locals))]);
            case CallExpr call when call.Function == names.Own || !CelNames.Defines(call):
                return Host(call, inputs, locals);
            case IdentifierExpr or SelectExpr { IsTest: false } when CelNames.Dotted(operation) is { } name && Static(name, inputs) is { } member:
                return Call(member, inputs);
            case IdentifierExpr { Name: var name } when Function(name, locals) is { } function:
                return function.Closure.Invoke([.. inputs.Select(static input => input.Value)]);
            case SelectExpr { IsTest: false } select when inputs.Count == 0:
                return Value(select, locals);
            default:
                throw inputs.Count == 0 && operation is not IdentifierExpr
                    ? new ClaimRefusedException("PM1008", $"'{Excerpt.Of(operation.ToString())}' calls no member of the {backend.Language} backend; a claim runs {names.Member.Name}")
                    : new ClaimRefusedException("PM1004", $"the {backend.Language} backend has no member '{Excerpt.Of(operation.ToString())}'; a claim here runs {names.Member.Name}");
        }
    }

    /// <summary>Whether two values are equal: as CEL has it, as the language has it for its objects, or field by field for two of one type.</summary>
    public bool Same(HostValue left, HostValue right)
    {
        if (left is CelValue a && right is CelValue b)
        {
            return ValueOperations.Equal(a.Value, b.Value).Equals(Values.Value.True);
        }

        if (left is ObjectValue one && right is ObjectValue other)
        {
            return backend.Same(one, other) || (one.Type == other.Type && one.View is { } fields && other.View is { } others && Same(fields, others));
        }

        // An object an outcome writes as its fields: {"x": 1, "y": 2}.
        if (left is ObjectValue { View: { } view } && right is not FunctionValue)
        {
            return Same(view, right);
        }

        if (right is ObjectValue && left is not (ObjectValue or FunctionValue))
        {
            return Same(right, left);
        }

        if (ArgumentFit.Items(left) is { } items && ArgumentFit.Items(right) is { } expected)
        {
            return items.Count == expected.Count && items.Zip(expected).All(pair => Same(pair.First, pair.Second));
        }

        return ArgumentFit.Entries(left) is { } entries && ArgumentFit.Entries(right) is { } wanted && entries.Count == wanted.Count
            && wanted.All(want => entries.Any(entry => Same(entry.Key, want.Key) && Same(entry.Value, want.Value)));
    }

    /// <summary>The parameter names a constructor or function an outcome calls has, for a pattern's holes; null when the backend has none.</summary>
    public (string Type, IReadOnlyList<string> Fields)? Shape(CallExpr call)
    {
        var member = CelNames.Dotted(call) is { } name ? names.Resolve(name) : null;
        var overload = member?.Overloads.FirstOrDefault(signature => signature.Parameters.Count == call.Arguments.Count);
        return overload is null ? null : (overload.Result.Name, [.. overload.Parameters.Select(static parameter => parameter.Name)]);
    }

    private bool Documented(Expr? expression) => expression switch
    {
        CallExpr call => call.Function == names.Own || Documented(call.Target) || (call.Target is null && CelNames.Defines(call) && call.Arguments.Count > 0 && Documented(call.Arguments[0])),
        SelectExpr select => select.Field == names.Own || Documented(select.Operand),
        ComprehensionExpr loop => Documented(loop.Range),
        IdentifierExpr name => name.Name == names.Own,
        _ => false,
    };

    private HostValue Value(Expr expression, IReadOnlyDictionary<string, HostValue> locals)
    {
        switch (expression)
        {
            case ConstantExpr constant:
                return new CelValue(constant.Value);
            case IdentifierExpr { Name: var name }:
                return Named(name, locals);
            case LambdaExpr lambda:
                return Closure(lambda, locals, null);
            case CallExpr or SelectExpr or ListExpr or MapExpr when !IsWhole(expression, locals) || CelNames.Read(expression).Any(name => !IsCel(name, locals)):
                return Mixed(expression, locals);
            case ComprehensionExpr loop when !IsWhole(loop, locals):
                return Looped(loop, Value(loop.Range, locals), locals);
            default:
                return Cel(expression, CelNames.Read(expression).Distinct().Where(name => Holds(name, locals)).ToDictionary(static name => name, name => Named(name, locals).ToCel(), StringComparer.Ordinal));
        }
    }

    /// <summary>Whether everything an expression calls or reads by a dotted name is CEL's.</summary>
    private bool IsWhole(Expr expression, IReadOnlyDictionary<string, HostValue> locals) =>
        CelNames.Only(expression) && !CelNames.Dots(expression).Any(dots => Dotted(dots, locals) is not null);

    /// <summary>The member a dotted name spells, such as <c>Kit.version</c> or <c>Kit.size(x)</c>, unless the claim defines its root.</summary>
    private HostMember? Dotted(Expr expression, IReadOnlyDictionary<string, HostValue> locals) =>
        CelNames.Dotted(expression) is { } name && !Holds(name.Split('.')[0], locals) ? names.Resolve(name) : null;

    /// <summary>Whether a name is the claim's own: a lambda's parameter or a definition.</summary>
    private bool Holds(string name, IReadOnlyDictionary<string, HostValue> locals) => locals.ContainsKey(name) || definitions.ContainsKey(name);

    /// <summary>A macro over a value the backend gave: CEL runs its body, which calls nothing of the backend's.</summary>
    private CelValue Looped(ComprehensionExpr loop, HostValue range, IReadOnlyDictionary<string, HostValue> locals)
    {
        if (!loop.Macro.Arguments.All(argument => IsWhole(argument, locals)))
        {
            throw new ClaimRefusedException("PM1008", $"'{Excerpt.Of(loop.ToString())}' calls the {backend.Language} backend inside a macro, whose body is CEL alone; claim the call by itself");
        }

        var bindings = loop.Macro.Arguments.SelectMany(CelNames.Read).Distinct().Where(name => Holds(name, locals))
            .ToDictionary(static name => name, name => Named(name, locals).ToCel(), StringComparer.Ordinal);
        bindings[Range] = range.ToCel();
        return Cel(Parser.Parse(new CallExpr(new IdentifierExpr(Range), loop.Macro.Function, loop.Macro.Arguments).ToString()).Expression!, bindings);
    }

    /// <summary>Whether a name holds a plain CEL value, or is CEL's own, so an expression of such names is CEL's whole.</summary>
    private bool IsCel(string name, IReadOnlyDictionary<string, HostValue> locals) =>
        Holds(name, locals) ? Named(name, locals) is CelValue : names.Resolve(name) is null;

    /// <summary>An expression CEL can't evaluate whole: its parts are evaluated first, and CEL applies the operator to them.</summary>
    private HostValue Mixed(Expr expression, IReadOnlyDictionary<string, HostValue> locals)
    {
        switch (expression)
        {
            case ListExpr { OptionalIndices.Count: 0 } list:
                return HostValue.List([.. list.Elements.Select(element => Value(element, locals))]);
            case MapExpr map when map.Entries.All(static entry => !entry.IsOptional):
                return HostValue.Map([.. map.Entries.Select(entry => new KeyValuePair<HostValue, HostValue>(Value(entry.Key, locals), Value(entry.Value, locals)))]);
            case SelectExpr { IsTest: false } select:
                return Dotted(select, locals) is { } member
                    ? Call(member, [])
                    : Field(Value(select.Operand, locals), select.Field);
            case CallExpr { Function: Operators.And or Operators.Or } logic:
                var left = Value(logic.Arguments[0], locals);
                return left is CelValue { Value: BoolValue known } && known.Truth == (logic.Function == Operators.Or) ? left : Applied(logic, null, [left, Value(logic.Arguments[1], locals)]);
            case CallExpr { Function: Operators.Conditional } choice:
                return Value(choice.Arguments[0], locals) is CelValue { Value: BoolValue condition }
                    ? Value(choice.Arguments[condition.Truth ? 1 : 2], locals)
                    : throw new ClaimRefusedException("PM1009", $"'{Excerpt.Of(choice.Arguments[0].ToString())}' chooses with '?', so it must be a bool");
            case CallExpr call when !CelNames.Defines(call) || (call.Target is not null && Dotted(call, locals) is not null):
                return call.Target is null && Function(call.Function, locals) is { } function
                    ? function.Closure.Invoke([.. call.Arguments.Select(argument => Value(argument, locals))])
                    : Host(call, [], locals);
            case CallExpr { Target: { } target } call:
                return Method(Value(target, locals), call, locals);
            case CallExpr call:
                return Applied(call, null, [.. call.Arguments.Select(argument => Value(argument, locals))]);
            default:
                throw new ClaimRefusedException("PM1008", $"'{Excerpt.Of(expression.ToString())}' has an optional part beside a value of the {backend.Language} backend; write the value out");
        }
    }

    /// <summary>
    /// CEL's own operator or function over values already known. Equality and indexing keep what CEL can't hold: two
    /// objects are equal as their language has it, and an object in a list comes out of it still an object.
    /// </summary>
    private HostValue Applied(CallExpr call, HostValue? target, IReadOnlyList<HostValue> arguments)
    {
        switch (call.Function)
        {
            case Operators.Equal or Operators.NotEqual:
                return new CelValue(Values.Value.Of(Same(arguments[0], arguments[1]) == (call.Function == Operators.Equal)));
            case Operators.Index when arguments[0] is ListValue list && arguments[1] is CelValue { Value: IntValue at } && at.Number >= 0 && at.Number < list.Items.Count:
                return list.Items[(int)at.Number];
            case Operators.Index when arguments[0] is MapValue map && map.Entries.Where(entry => Same(entry.Key, arguments[1])).Select(static entry => entry.Value).FirstOrDefault() is { } held:
                return held;
        }

        var bindings = new Dictionary<string, Value>(StringComparer.Ordinal);
        IdentifierExpr Bound(HostValue value)
        {
            var name = $"value{bindings.Count.ToString(CultureInfo.InvariantCulture)}";
            bindings[name] = value.ToCel();
            return new IdentifierExpr(name);
        }

        return Cel(new CallExpr(target is null ? null : Bound(target), call.Function, [.. arguments.Select(Bound)]), bindings);
    }

    private static CelValue Cel(Expr expression, IReadOnlyDictionary<string, Value> bindings) =>
        Evaluator.Evaluate(expression, bindings) is var value && value is ErrorValue error
            ? throw new ClaimRefusedException(error.Code, error.Message)
            : new CelValue(value);

    /// <summary>A name's value: a lambda's parameter, a definition, or a constant or property of the backend.</summary>
    private HostValue Named(string name, IReadOnlyDictionary<string, HostValue> locals)
    {
        if (locals.TryGetValue(name, out var local))
        {
            return Fresh(local);
        }

        if (_defined.TryGetValue(name, out var known))
        {
            return Fresh(known);
        }

        if (!definitions.TryGetValue(name, out var definition))
        {
            return names.Resolve(name) is { } member
                ? Call(member, [])
                : throw new ClaimRefusedException("PM0525", $"'{name}' is not defined; define it in the block, such as ({name} = 2), or pass it to a member as a stand-in");
        }

        if (!_defining.Add(name))
        {
            throw new ClaimRefusedException("PM0525", $"'{name}' is defined by itself; give it a value");
        }

        var value = definition.Expression switch
        {
            LambdaExpr lambda => Closure(lambda, NoLocals, name),
            { } expression => Value(expression, NoLocals),
            null => throw new ClaimRefusedException("PM0525", $"the definition of '{name}' is refused, so the claim is not run; fix the definition"),
        };
        return _defined[name] = value;
    }

    /// <summary>A named value as it is now: a call since it was named may have changed an object's fields.</summary>
    private HostValue Fresh(HostValue value) => value switch
    {
        ObjectValue { View: not null } o => backend.Show(o),
        ListValue list => new ListValue([.. list.Items.Select(Fresh)]),
        MapValue map => new MapValue([.. map.Entries.Select(entry => new KeyValuePair<HostValue, HostValue>(entry.Key, Fresh(entry.Value)))]),
        _ => value,
    };

    /// <summary>The function a name holds in scope, or null.</summary>
    private FunctionValue? Function(string name, IReadOnlyDictionary<string, HostValue> locals) =>
        locals.ContainsKey(name) || (definitions.TryGetValue(name, out var defined) && defined.Expression is LambdaExpr) ? Named(name, locals) as FunctionValue : null;

    /// <summary>The member a dotted name means as an operation, unless its root is a name the claim defines.</summary>
    private HostMember? Static(string name, IReadOnlyList<Argument> inputs)
    {
        var root = name.Split('.')[0];
        return definitions.ContainsKey(root) && (root != name || inputs.Count == 0) ? null : names.Resolve(name);
    }

    /// <summary>A call of a backend's member: a function by its name, or a method of an object.</summary>
    private HostValue Host(CallExpr call, IReadOnlyList<Argument> inputs, IReadOnlyDictionary<string, HostValue> locals)
    {
        if (CelNames.Dotted(call) is { } name && (call.Target is null || !Holds(name.Split('.')[0], locals)))
        {
            if (names.Resolve(name) is { } member)
            {
                return Call(member, [.. inputs, .. Arguments(call, locals)]);
            }

            throw new ClaimRefusedException("PM1004", $"the {backend.Language} backend has no member '{name}'; a claim here runs {names.Member.Name}");
        }

        return Method(Value(call.Target!, locals), call, locals, inputs);
    }

    /// <summary>A method of a value: the backend's for its objects, else CEL's.</summary>
    private HostValue Method(HostValue target, CallExpr call, IReadOnlyDictionary<string, HostValue> locals, IReadOnlyList<Argument>? inputs = null)
    {
        if (target is ObjectValue o)
        {
            return names.On(o, call.Function) is { } member
                ? Call(member, [new Argument(null, target), .. inputs ?? [], .. Arguments(call, locals)])
                : throw new ClaimRefusedException("PM1004", $"{o.Type} has no member '{call.Function}'");
        }

        return CelNames.Defines(call)
            ? Applied(call, target, [.. call.Arguments.Select(argument => Value(argument, locals))])
            : throw new ClaimRefusedException("PM1004", $"{Excerpt.Of(target.Show())} has no member '{call.Function}'; CEL's are size, contains, startsWith, endsWith and matches");
    }

    /// <summary>A property of an object, by the backend's own getter or the fields it shows; or a map's entry.</summary>
    private HostValue Field(HostValue target, string field)
    {
        if (target is ObjectValue o)
        {
            return names.On(o, field) is { } member ? Call(member, [new Argument(null, target)])
                : Held(o.View ?? CelValue.Null, field) ?? throw new ClaimRefusedException("PM1004", $"{o.Type} has no member '{field}'");
        }

        return Held(target, field) ?? Cel(new SelectExpr(new IdentifierExpr("value"), field), new Dictionary<string, Value>(StringComparer.Ordinal) { ["value"] = target.ToCel() });
    }

    /// <summary>What a map holds at a text key, or null.</summary>
    private static HostValue? Held(HostValue map, string key)
    {
        var name = new CelValue(Values.Value.Of(key));
        return (ArgumentFit.Entries(map) ?? []).Where(entry => entry.Key == name).Select(static entry => entry.Value).FirstOrDefault();
    }

    private IEnumerable<Argument> Arguments(CallExpr call, IReadOnlyDictionary<string, HostValue> locals)
    {
        var positional = call.Arguments.Count - call.Names.Count;
        return call.Arguments.Select((argument, i) => new Argument(i < positional ? null : call.Names[i - positional], Argument(argument, locals)));
    }

    private HostValue Call(HostMember member, IReadOnlyList<Argument> arguments)
    {
        CalledMember |= member == names.Member;
        var fitted = ArgumentFit.Fit(member, arguments, names.Overloads(member), documented: member == names.Member);
        var parameters = fitted.Signature.Parameters;
        for (var i = 0; i < fitted.Arguments.Count; i++)
        {
            if (fitted.Arguments[i] is FunctionValue { Closure: var closure })
            {
                var record = Functions[closure];
                var parameter = parameters[Math.Min(i, parameters.Count - 1)];
                record.Parameter = parameter.Name;
                record.Default = Default(parameter.Type.Result);
            }
        }

        return backend.Call(member.Name, fitted.Overload, fitted.Arguments);
    }

    /// <summary>What a stand-in gives for a result type: zero, empty, or null for one with no such value.</summary>
    private static HostValue Default(HostType? type) => type is null or { Nullable: true } ? CelValue.Null : type.Name switch
    {
        "int" => new CelValue(Values.Value.Of(0L)),
        "uint" => new CelValue(Values.Value.Of(0UL)),
        "double" => new CelValue(Values.Value.Of(0.0)),
        "bool" => new CelValue(Values.Value.False),
        "string" => new CelValue(Values.Value.Of("")),
        "bytes" => new CelValue(Values.Value.OfBytes([])),
        "list" => HostValue.List([]),
        "map" => HostValue.Map([]),
        _ => CelValue.Null,
    };

    /// <summary>A name the claim passes and never defines: it records its calls, and gives its result type's default.</summary>
    private FunctionValue StandIn(string name)
    {
        if (Functions.FirstOrDefault(function => function.Value.StandsIn && function.Value.Name == name).Key is { } known)
        {
            return new FunctionValue(known);
        }

        var record = new CallRecord(name) { StandsIn = true };
        return Recorded(record, null, _ => record.Default);
    }

    private FunctionValue Closure(LambdaExpr lambda, IReadOnlyDictionary<string, HostValue> locals, string? name) =>
        Recorded(new CallRecord(name ?? "the lambda"), lambda.Parameters.Count, given =>
        {
            if (given.Count != lambda.Parameters.Count)
            {
                throw new ClaimRefusedException("PM1005", $"'{Excerpt.Of(lambda.ToString())}' takes {lambda.Parameters.Count.ToString(CultureInfo.InvariantCulture)}, but it was called with {given.Count.ToString(CultureInfo.InvariantCulture)}");
            }

            var scope = new Dictionary<string, HostValue>(locals, StringComparer.Ordinal);
            for (var i = 0; i < given.Count; i++)
            {
                scope[lambda.Parameters[i]] = given[i];
            }

            return Value(lambda.Body, scope);
        });

    private FunctionValue Recorded(CallRecord record, int? arity, Func<IReadOnlyList<HostValue>, HostValue> invoke)
    {
        var function = backend.Function(arity, given =>
        {
            record.Calls.Add(given);
            return invoke(given);
        });
        Functions[function.Closure] = record;
        return function;
    }
}
