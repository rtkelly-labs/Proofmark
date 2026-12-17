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

    /// <summary>A typing for the documented <paramref name="member"/>, whose own and whose type's type parameters it solves.</summary>
    public ClaimTyping(Compilation compilation, ClaimScope scope, ISymbol member)
    {
        _compilation = compilation;
        _scope = scope;
        _solvable.UnionWith(member is IMethodSymbol method ? method.TypeParameters : []);
        for (var type = member.ContainingType; type is not null; type = type.ContainingType)
        {
            _solvable.UnionWith(type.TypeParameters);
        }

        Places = member is IMethodSymbol invoked
            ? [.. (invoked.IsStatic ? [] : new[] { (ITypeSymbol)invoked.ContainingType }).Concat(invoked.Parameters.Select(p => p.Type))]
            : [member.ContainingType];
        Expands = member is IMethodSymbol { Parameters.Length: > 0 } expanding && expanding.Parameters[expanding.Parameters.Length - 1].IsParams;
        Result = member switch
        {
            IMethodSymbol { ReturnsVoid: false } returning => returning.ReturnType,
            IPropertySymbol property => property.Type,
            _ => null,
        };
    }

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
        return index < last || (count == Places.Count && input is ListExpr) ? Places[Math.Min(index, last)]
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
            case ListExpr list when Element(at) is { } element:
                foreach (var item in list.Elements)
                {
                    Solve(element, item);
                }

                break;
            case LambdaExpr lambda when Returned(at) is { } returned:
                Solve(returned, lambda.Body);
                break;
            default:
                if (TypeOf(expression) is { } type)
                {
                    _ = Unify(at, type, _solved);
                }

                break;
        }
    }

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
    public IMethodSymbol? Bound(string name, IReadOnlyList<Expr> arguments, ITypeSymbol? gives)
    {
        var types = arguments.Select(TypeOf).ToList();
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
            var fit = (gives is null || Unify(method.ReturnType, gives, map, solvable))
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
