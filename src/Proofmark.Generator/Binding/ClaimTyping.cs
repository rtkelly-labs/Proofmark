using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Generator.Binding;

/// <summary>
/// Types what C# can't infer in a claim: a tag. A registered method whose type parameters only its result names,
/// <c>Fail&lt;T&gt;(params string[]) : Result&lt;T&gt;</c>, binds C# to another overload; a registered value such as
/// <c>None</c> has no type of the place's own. The documented member's type parameters are solved from the claim's
/// typed inputs, its lambdas' constant results and its typed outcome, as C# would; a tag at a place that is then closed
/// is given that type: the tag's overload with its type arguments (<c>Fail&lt;int&gt;(…)</c>), or a cast. A tag at a
/// place that stays open is what a PM0527 names: the claim never says its type, and no default is invented.
/// <code>
/// None -- Or("WELCOME") on Or&lt;T&gt;(Option&lt;T&gt;, T)   T = string ──▶ ((Option&lt;string&gt;)(None))
/// Fail(["x"]) -- ReturnOrValue(e => 0) on Result&lt;T&gt;          T = int ──▶ Result.Fail&lt;int&gt;(…)
/// </code>
/// </summary>
internal sealed class ClaimTyping
{
    private static readonly SymbolEqualityComparer Same = SymbolEqualityComparer.Default;

    private readonly Compilation _compilation;
    private readonly ClaimScope _scope;
    private readonly HashSet<ITypeParameterSymbol> _solvable = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ITypeParameterSymbol, ITypeSymbol> _solved = new(SymbolEqualityComparer.Default);
    private readonly ISymbol _member;
    private readonly ImmutableArray<ITypeParameterSymbol> _own;

    /// <summary>A typing for the documented <paramref name="member"/>, whose own and whose type's type parameters it solves.</summary>
    public ClaimTyping(Compilation compilation, ClaimScope scope, ISymbol member)
    {
        _compilation = compilation;
        _scope = scope;
        _member = member;
        _own = member is IMethodSymbol { TypeParameters: var own } ? own : [];
        _solvable.UnionWith(member is IMethodSymbol method ? method.TypeParameters : []);
        for (var type = member.ContainingType; type is not null; type = type.ContainingType)
        {
            _solvable.UnionWith(type.TypeParameters);
        }

        Places = member is IMethodSymbol invoked
            ? [.. (invoked.IsStatic ? [] : new[] { (ITypeSymbol)invoked.ContainingType }).Concat(invoked.Parameters.Select(p => p.Type))]
            : [member.ContainingType];
        Expands = member is IMethodSymbol { Parameters.Length: > 0 } expanding && expanding.Parameters[expanding.Parameters.Length - 1].IsParams;
        Result = ResultOf(member);
    }

    /// <summary>What <paramref name="member"/> gives: a method's result or a property's type; null for one that gives nothing.</summary>
    public static ITypeSymbol? ResultOf(ISymbol member) => member switch
    {
        IMethodSymbol { ReturnsVoid: false } returning => returning.ReturnType,
        IPropertySymbol property => property.Type,
        _ => null,
    };

    /// <summary>The receiver of an instance member, then each parameter's type, as declared.</summary>
    public IReadOnlyList<ITypeSymbol> Places { get; }

    /// <summary>Whether the member's last parameter is a <c>params</c> array, which the inputs from its place on fill one each.</summary>
    public bool Expands { get; }

    /// <summary>
    /// The place of the input at <paramref name="index"/> of <paramref name="count"/>: its parameter's type, or a
    /// <c>params</c> array's element type for each input from there on, unless one list fills the array; null past the end.
    /// </summary>
    public ITypeSymbol? Place(int index, int count, Expr input)
    {
        if (!Expands)
        {
            return index < Places.Count ? Places[index] : null;
        }

        var last = Places.Count - 1;
        // A list, or null, as the one argument at the params place is the array itself, as C# takes it.
        return index < last || (count == Places.Count && input is ListExpr or ConstantExpr { Value.Kind: ValueKind.Null }) ? Places[Math.Min(index, last)]
            : ((IArrayTypeSymbol)Places[last]).ElementType;
    }

    /// <summary>What the member gives, as declared; null for a void method.</summary>
    public ITypeSymbol? Result { get; }

    /// <summary>Whether a constant integer is written 64-bit (<see cref="ClaimTypes.IsWide"/>); the lowering sets it.</summary>
    public Func<ConstantExpr, bool> IsWide { get; set; } = _ => false;

    /// <summary>Learns the type parameters <paramref name="expression"/> fixes at a place of <paramref name="place"/>.</summary>
    public void Solve(ITypeSymbol place, Expr expression)
    {
        var at = Awaited(place) ?? place;
        switch (expression)
        {
            case ListExpr list when (Element(at) ?? Collected(at)) is { } element:
                foreach (var item in list.Elements)
                {
                    Solve(element, item);
                }

                break;
            case LambdaExpr lambda when Returned(at) is { } returned:
                var added = lambda.Parameters.Where(_parameters.Add).ToList();
                Solve(returned, lambda.Body);
                _parameters.ExceptWith(added);
                break;
            case IdentifierExpr { Name: var name } when Definitions.TryGetValue(name, out var definition) && _expanding.Add(name):
                // A definition is written in place, so its place is solved as its expression's.
                Solve(at, definition.Expression!);
                _ = _expanding.Remove(name);
                break;
            default:
                var learned = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(_solved, Same);
                var type = TypeOf(expression);
                if (type is not null && Unify(at, type, learned))
                {
                    Learn(learned);
                }
                else if (expression is CallExpr { Target: null, Names.Count: 0 } call && _scope.Symbols(call.Function).Count > 0)
                {
                    Through(at, call.Function, call.Arguments);
                }
                else if (expression is IdentifierExpr identifier && !_parameters.Contains(identifier.Name))
                {
                    // A registered name, or a stand-in, which says nothing of its place's type arguments.
                    Through(at, identifier.Name, []);
                }
                else if (type is null && expression is not ConstantExpr)
                {
                    // An operator or member expression, or a lambda's parameter: C# types it itself, and may fix the type
                    // arguments of its place.
                    _vague.UnionWith(Parameters(at));
                }

                break;
        }
    }

    private void Learn(Dictionary<ITypeParameterSymbol, ITypeSymbol> learned)
    {
        foreach (var pair in learned)
        {
            _solved[pair.Key] = pair.Value;
        }
    }

    /// <summary>
    /// Learns what a registered call fixes at <paramref name="place"/> through the overloads that give the place's own
    /// generic type, the arguments fixing what they can of each: <c>Ok(1)</c> at a <c>Result&lt;T, TError&gt;</c> says
    /// <c>T</c> is <c>int</c> through <c>Ok&lt;T, TError&gt;(T)</c>, and nothing of <c>TError</c>. A type parameter the
    /// overloads give differently, or only as one of their own still open, is learned from none.
    /// </summary>
    private void Through(ITypeSymbol place, string name, IReadOnlyList<Expr> arguments)
    {
        var types = arguments.Select(TypeOf).ToList();

        var methods = _scope.Symbols(name).OfType<IMethodSymbol>().ToList();
        var fits = Giving(place, methods, arguments, types, expanded: false);
        fits = fits.Count > 0 ? fits : Giving(place, methods, arguments, types, expanded: true);
        foreach (var parameter in fits.Count == 0 ? [] : fits[0].Keys.ToList())
        {
            if (!_solved.ContainsKey(parameter) && fits.All(fit => fit.TryGetValue(parameter, out var value) && Same.Equals(value, fits[0][parameter])))
            {
                _solved[parameter] = fits[0][parameter];
            }
        }
    }

    /// <summary>For each method whose arguments fit in the one form and whose return is the place's generic type, what it fixes of the place.</summary>
    private List<Dictionary<ITypeParameterSymbol, ITypeSymbol>> Giving(ITypeSymbol place, List<IMethodSymbol> methods, IReadOnlyList<Expr> arguments, List<ITypeSymbol?> types, bool expanded)
    {
        var fits = new List<Dictionary<ITypeParameterSymbol, ITypeSymbol>>();
        foreach (var method in methods)
        {
            var own = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(Same);
            var solvable = new HashSet<ITypeParameterSymbol>(method.TypeParameters, Same);
            var learned = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(Same);
            if (Form(method, types.Count, expanded) is { } places
                && places.Select((at, i) => types[i] is not { } type || Unify(at, type, own, solvable)).All(ok => ok))
            {
                // An argument this typing can't type, C# may: what it stands for is C#'s to infer, at the place too.
                var inferred = new HashSet<ITypeParameterSymbol>(
                    places.Where((at, i) => types[i] is null && arguments[i] is not ConstantExpr).SelectMany(at => Own(at, solvable)), Same);
                if (Gives(place, method.ReturnType, own, solvable, learned, inferred))
                {
                    fits.Add(learned);
                }
            }
        }

        return fits;
    }

    /// <summary>
    /// Whether <paramref name="returned"/>, with what the method's arguments fixed of its own type parameters, has the
    /// shape of <paramref name="place"/>, learning each of the member's type parameters it gives a closed type.
    /// </summary>
    private bool Gives(ITypeSymbol place, ITypeSymbol returned, Dictionary<ITypeParameterSymbol, ITypeSymbol> own, HashSet<ITypeParameterSymbol> solvable, Dictionary<ITypeParameterSymbol, ITypeSymbol> learned, HashSet<ITypeParameterSymbol> inferred)
    {
        if (place is ITypeParameterSymbol vague && Names(returned, inferred))
        {
            _ = _vague.Add(vague);
        }

        if (returned is ITypeParameterSymbol parameter)
        {
            if (!own.TryGetValue(parameter, out var fixedType))
            {
                return true;
            }

            returned = fixedType;
        }

        if (place is ITypeParameterSymbol placed)
        {
            if (!Names(returned, solvable))
            {
                learned[placed] = returned;
            }

            return true;
        }

        // An open place is a generic type, of the same definition as what fits it; an array place learns nothing here.
        return BareInput.Open(place)
            ? Same.Equals(place.OriginalDefinition, returned.OriginalDefinition) && place is INamedTypeSymbol named
                && named.TypeArguments.Zip(((INamedTypeSymbol)returned).TypeArguments, (p, g) => (p, g)).All(pair => Gives(pair.p, pair.g, own, solvable, learned, inferred))
            : Same.Equals(place, returned);
    }

    /// <summary>The method's own type parameters a type names.</summary>
    private static IEnumerable<ITypeParameterSymbol> Own(ITypeSymbol type, HashSet<ITypeParameterSymbol> parameters) =>
        Parts(type).OfType<ITypeParameterSymbol>().Where(parameters.Contains);

    /// <summary>Whether a type names any of <paramref name="parameters"/> still open.</summary>
    private static bool Names(ITypeSymbol type, HashSet<ITypeParameterSymbol> parameters) => Own(type, parameters).Any();

    /// <summary>A type and every type it is built of: an array's element type, a generic type's arguments, in depth.</summary>
    private static IEnumerable<ITypeSymbol> Parts(ITypeSymbol type) =>
        [type, .. (type is INamedTypeSymbol named ? named.TypeArguments : type is IArrayTypeSymbol array ? [array.ElementType] : []).SelectMany(Parts)];

    /// <summary>Whether the documented member has type parameters: its own, or its containing types'.</summary>
    public bool Generic => _solvable.Count > 0;

    private readonly HashSet<ITypeParameterSymbol> _vague = new(SymbolEqualityComparer.Default);
    private readonly HashSet<string> _parameters = new(StringComparer.Ordinal);
    private readonly HashSet<string> _expanding = new(StringComparer.Ordinal);

    /// <summary>The block's definitions, by name, each solved as its expression where the claim uses it.</summary>
    public IReadOnlyDictionary<string, Proofmark.Claims.ClaimText> Definitions { get; set; } = new Dictionary<string, Proofmark.Claims.ClaimText>(StringComparer.Ordinal);

    /// <summary>
    /// Whether an expression C# types itself stands where a type parameter goes: C# infers the call then, and the claim
    /// is not pinned, as this typing could solve the parameter otherwise than C# does (`1 + 1` is a long to C#).
    /// </summary>
    public bool Vague => _vague.Count > 0;

    /// <summary>The member's type parameters a type names.</summary>
    private IEnumerable<ITypeParameterSymbol> Parameters(ITypeSymbol type) => Own(type, _solvable);

    /// <summary>Whether a registered name has a generic method among its overloads, which C# may not pick.</summary>
    public bool HasGeneric(string name) => _scope.Symbols(name).OfType<IMethodSymbol>().Any(method => method.IsGenericMethod);

    /// <summary>Whether the documented member's type declares another method of its name, which C# may bind instead.</summary>
    public bool Overloaded => _member is IMethodSymbol && _member.ContainingType.GetMembers(_member.Name).Length > 1;

    /// <summary>
    /// The documented member's type parameters no input, lambda or outcome of the claim solves, in order, but for those
    /// an expression C# types itself stands at, which C# may infer.
    /// </summary>
    public IReadOnlyList<string> Open =>
        ((_member as IMethodSymbol)?.TypeParameters ?? []).Concat(Containing(_member.ContainingType).SelectMany(type => type.TypeParameters))
            .Where(parameter => !_solved.ContainsKey(parameter) && !_vague.Contains(parameter)).Select(parameter => parameter.Name).ToList();

    private static IEnumerable<INamedTypeSymbol> Containing(INamedTypeSymbol? type)
    {
        for (; type is not null; type = type.ContainingType)
        {
            yield return type;
        }
    }

    /// <summary>
    /// The documented method's type arguments as a call writes them, <c>&lt;int, string&gt;</c>, once all are solved, so
    /// C# binds that method and no overload; empty for a method that has none, or while one is open.
    /// </summary>
    public string Arguments => !Vague && _own.Length > 0 && _own.All(_solved.ContainsKey)
        ? $"<{string.Join(", ", _own.Select(parameter => ClaimScope.Display(_solved[parameter])))}>"
        : "";

    /// <summary><paramref name="type"/> with every solved type parameter put in; null while any is still open.</summary>
    public ITypeSymbol? Closed(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol parameter => _solved.TryGetValue(parameter, out var solved) ? solved : null,
        IArrayTypeSymbol array => Closed(array.ElementType) is { } element ? _compilation.CreateArrayTypeSymbol(element, array.Rank) : null,
        INamedTypeSymbol { IsGenericType: true } named => Close(named),
        _ => type,
    };

    private INamedTypeSymbol? Close(INamedTypeSymbol named)
    {
        var arguments = new List<ITypeSymbol>();
        foreach (var argument in named.TypeArguments)
        {
            if (Closed(argument) is not { } closed)
            {
                return null;
            }

            arguments.Add(closed);
        }

        return named.OriginalDefinition.Construct([.. arguments]);
    }

    /// <summary>The value type of a <c>Task&lt;T&gt;</c> or <c>ValueTask&lt;T&gt;</c>; null for any other type.</summary>
    public static ITypeSymbol? Awaited(ITypeSymbol type) =>
        DelegateSlot.Awaited(type) == 1 ? ((INamedTypeSymbol)type).TypeArguments[0] : null;

    /// <summary>What a delegate type's lambda returns, its task's value for an async one; null for another type or a void one.</summary>
    public static ITypeSymbol? Returned(ITypeSymbol type) =>
        (type as INamedTypeSymbol)?.DelegateInvokeMethod is { ReturnsVoid: false } invoke ? Awaited(invoke.ReturnType) ?? invoke.ReturnType : null;

    /// <summary>The element type a list literal takes at a place: an array's, or an interface's that an array implements.</summary>
    public ITypeSymbol? Element(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => array.ElementType,
        INamedTypeSymbol { TypeKind: Microsoft.CodeAnalysis.TypeKind.Interface, TypeArguments.Length: 1 } named
            when _compilation.CreateArrayTypeSymbol(named.TypeArguments[0]).AllInterfaces.Any(face => Same.Equals(face.OriginalDefinition, named.OriginalDefinition))
            => named.TypeArguments[0],
        _ => null,
    };

    /// <summary>
    /// The element type of a collection class a list builds at <paramref name="type"/>, the one sequence it implements:
    /// <c>List&lt;TOut&gt;</c> ──▶ <c>TOut</c>; null for any other type.
    /// </summary>
    private static ITypeSymbol? Collected(ITypeSymbol type)
    {
        var sequences = type is INamedTypeSymbol { TypeKind: Microsoft.CodeAnalysis.TypeKind.Class } named
            ? named.AllInterfaces.Where(face => face.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T).ToList()
            : [];
        return sequences.Count == 1 ? sequences[0].TypeArguments[0] : null;
    }

    /// <summary>
    /// The C# type of an expression that has one of its own, wherever it stands: a literal, a list of one type, or a
    /// registered call whose type arguments its arguments fix, as C# would bind it. Null for anything else.
    /// </summary>
    public ITypeSymbol? TypeOf(Expr expression) => expression switch
    {
        ConstantExpr { Value: IntValue number } constant => _compilation.GetSpecialType(
            !IsWide(constant) && number.Number is >= int.MinValue and <= int.MaxValue ? SpecialType.System_Int32 : SpecialType.System_Int64),
        ConstantExpr { Value: UintValue } => _compilation.GetSpecialType(SpecialType.System_UInt64),
        ConstantExpr { Value: DoubleValue } => _compilation.GetSpecialType(SpecialType.System_Double),
        ConstantExpr { Value: StringValue } => _compilation.GetSpecialType(SpecialType.System_String),
        ConstantExpr { Value: BoolValue } => _compilation.GetSpecialType(SpecialType.System_Boolean),
        ListExpr { Elements.Count: > 0 } list => ListOf(list),
        IdentifierExpr identifier => ValueOf(identifier.Name),
        CallExpr { Target: null, Names.Count: 0 } call => Bound(call.Function, call.Arguments, null)?.ReturnType,
        _ => null,
    };

    private IArrayTypeSymbol? ListOf(ListExpr list)
    {
        var types = list.Elements.Select(TypeOf).ToList();
        return types[0] is { } first && types.All(type => Same.Equals(type, first)) ? _compilation.CreateArrayTypeSymbol(first) : null;
    }

    /// <summary>The type of a registered value: a property's or field's, or a non-generic method's with no parameters.</summary>
    private ITypeSymbol? ValueOf(string name)
    {
        var members = _scope.Symbols(name);
        return members.Count == 1 && members[0] is IPropertySymbol or IFieldSymbol
            ? members[0] is IPropertySymbol property ? property.Type : ((IFieldSymbol)members[0]).Type
            : members.OfType<IMethodSymbol>().FirstOrDefault(m => m.Parameters.Length == 0 && !m.IsGenericMethod)?.ReturnType;
    }

    /// <summary>
    /// The registered method called <paramref name="name"/> with <paramref name="arguments"/> as C# would bind it, its
    /// type arguments fixed by its arguments and, when given, by the type it must give: the one overload that fits,
    /// constructed; null when none or more than one does.
    /// </summary>
    public IMethodSymbol? Bound(string name, IReadOnlyList<Expr> arguments, ITypeSymbol? gives, bool loose = false)
    {
        // Loose, a registered call or name among the arguments fits any place: it is written as that place's type.
        var types = arguments.Select(argument => loose && argument is CallExpr or IdentifierExpr ? null : TypeOf(argument)).ToList();
        var methods = _scope.Symbols(name).OfType<IMethodSymbol>().ToList();

        // C# prefers an overload the arguments fit as declared to one they fit only with its params array expanded.
        var fits = Fits(methods, types, gives, expanded: false);
        fits = fits.Count > 0 ? fits : Fits(methods, types, gives, expanded: true);

        // Overloads that agree on the type they give and on their type arguments are one binding to C#, which picks
        // among them itself once the type arguments are written; a non-generic one is C#'s pick over generic ones.
        var agreed = fits.Count > 0 && fits.All(fit => Same.Equals(fit.ReturnType, fits[0].ReturnType)
            && Enumerable.SequenceEqual(fit.TypeArguments, fits[0].TypeArguments, Same));
        var plain = fits.Where(fit => !fit.IsGenericMethod).ToList();
        return agreed ? fits[0] : plain.Count == 1 ? plain[0] : null;
    }

    /// <summary>Each of <paramref name="methods"/> the arguments of <paramref name="types"/> fit in the one form, constructed.</summary>
    private List<IMethodSymbol> Fits(List<IMethodSymbol> methods, List<ITypeSymbol?> types, ITypeSymbol? gives, bool expanded)
    {
        var fits = new List<IMethodSymbol>();
        foreach (var method in methods)
        {
            if (Form(method, types.Count, expanded) is not { } places)
            {
                continue;
            }

            var map = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
            var solvable = new HashSet<ITypeParameterSymbol>(method.TypeParameters, SymbolEqualityComparer.Default);
            // What a method gives must convert to the type wanted, not the other way: a closed return is a conversion.
            var fit = (gives is null || (BareInput.Open(method.ReturnType) ? Unify(method.ReturnType, gives, map, solvable) : _compilation.ClassifyCommonConversion(method.ReturnType, gives).IsImplicit))
                && places.Select((place, i) => types[i] is not { } type || Unify(place, type, map, solvable)).All(ok => ok)
                && method.TypeParameters.All(map.ContainsKey);
            if (fit)
            {
                fits.Add(method.IsGenericMethod ? method.Construct([.. method.TypeParameters.Select(p => map[p])]) : method);
            }
        }

        return fits;
    }

    /// <summary>
    /// The places a call of <paramref name="count"/> arguments fills in <paramref name="method"/>: its parameters as
    /// declared, or <paramref name="expanded"/>, a <c>params</c> array's elements one each; null when they don't number
    /// the arguments.
    /// </summary>
    private static List<ITypeSymbol>? Form(IMethodSymbol method, int count, bool expanded)
    {
        var declared = method.Parameters.Select(p => p.Type).ToList();
        if (!expanded || declared.Count == 0 || !method.Parameters[declared.Count - 1].IsParams || count < declared.Count - 1)
        {
            return !expanded && declared.Count == count ? declared : null;
        }

        var element = ((IArrayTypeSymbol)declared[declared.Count - 1]).ElementType;
        return [.. declared.Take(declared.Count - 1).Concat(Enumerable.Repeat(element, count - declared.Count + 1))];
    }

    private bool Unify(ITypeSymbol place, ITypeSymbol type, Dictionary<ITypeParameterSymbol, ITypeSymbol> map) =>
        Unify(place, type, map, _solvable);

    /// <summary>Whether a value of <paramref name="type"/> fits a place of <paramref name="place"/> as far as solved, learning nothing.</summary>
    public bool Fits(ITypeSymbol place, ITypeSymbol type) =>
        Unify(place, type, new Dictionary<ITypeParameterSymbol, ITypeSymbol>(_solved, SymbolEqualityComparer.Default));

    /// <summary>
    /// Whether <paramref name="input"/> is an int literal in the range of a narrower or unsigned <paramref name="place"/>,
    /// which C# converts implicitly though the types don't: <c>7</c> is a <c>short</c>, <c>-7</c> is no <c>uint</c>.
    /// </summary>
    public static bool Holds(ITypeSymbol place, Expr input)
    {
        var at = place.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T ? ((INamedTypeSymbol)place).TypeArguments[0] : place;
        return input is ConstantExpr { Value: IntValue { Number: var number } } && at.SpecialType switch
        {
            SpecialType.System_SByte => number is >= sbyte.MinValue and <= sbyte.MaxValue,
            SpecialType.System_Byte => number is >= byte.MinValue and <= byte.MaxValue,
            SpecialType.System_Int16 => number is >= short.MinValue and <= short.MaxValue,
            SpecialType.System_UInt16 => number is >= ushort.MinValue and <= ushort.MaxValue,
            SpecialType.System_UInt32 => number is >= uint.MinValue and <= uint.MaxValue,
            SpecialType.System_UInt64 => number >= 0,
            _ => false,
        };
    }

    /// <summary>
    /// Whether a value of <paramref name="type"/> fits <paramref name="place"/>, learning in <paramref name="map"/> the
    /// type parameters it fixes: structurally through generic types, arrays and the collection interfaces arrays
    /// implement, and through C#'s implicit conversions for a closed place.
    /// </summary>
    private bool Unify(ITypeSymbol place, ITypeSymbol type, Dictionary<ITypeParameterSymbol, ITypeSymbol> map, HashSet<ITypeParameterSymbol> solvable)
    {
        if (place is ITypeParameterSymbol parameter && solvable.Contains(parameter))
        {
            if (map.TryGetValue(parameter, out var known))
            {
                return Same.Equals(known, type);
            }

            map[parameter] = type;
            return true;
        }

        if (!BareInput.Open(place))
        {
            return _compilation.ClassifyCommonConversion(type, place).IsImplicit;
        }

        if (place is IArrayTypeSymbol placedArray)
        {
            return type is IArrayTypeSymbol givenArray && Unify(placedArray.ElementType, givenArray.ElementType, map, solvable);
        }

        // An open place that is no array is a generic type: every type parameter in a member's places is solvable.
        var placed = (INamedTypeSymbol)place;
        return type is IArrayTypeSymbol given
            ? Element(placed) is { } element && Unify(element, given.ElementType, map, solvable)
            : Same.Equals(placed.OriginalDefinition, type.OriginalDefinition)
                && placed.TypeArguments.Zip(((INamedTypeSymbol)type).TypeArguments, (p, g) => (p, g)).All(pair => Unify(pair.p, pair.g, map, solvable));
    }
}
