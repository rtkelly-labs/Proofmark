using Microsoft.CodeAnalysis;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.Binding;

/// <summary>
/// What a claim's names can mean, read from the compilation once per run: the classes registered with
/// <c>[assembly: ProofmarkFunctions(typeof(...))]</c> and their public static members. Nothing else is in scope beyond
/// the documented member itself, so no name binds by accident.
/// <code>
/// [assembly: ProofmarkFunctions(typeof(ResultTags))], ResultTags.Some&lt;T&gt;(T value) ──▶ "Some" means global::Lib.ResultTags.Some
/// </code>
/// </summary>
internal sealed class ClaimScope
{
    /// <summary>The registration attribute's metadata name.</summary>
    public const string Attribute = "Proofmark.Testing.ProofmarkFunctionsAttribute";

    /// <summary>The namespace import attribute's metadata name.</summary>
    public const string NamespaceAttribute = "Proofmark.Testing.ProofmarkNamespaceAttribute";

    /// <summary>The projection attribute's metadata name.</summary>
    public const string ProjectionAttribute = "Proofmark.Testing.ProofmarkProjectionAttribute";

    private readonly Dictionary<string, List<Registered>> _names;
    private readonly Dictionary<string, List<ISymbol>> _symbols;
    private readonly Compilation _compilation;
    private readonly HashSet<INamedTypeSymbol> _registered;
    private readonly Dictionary<(string Name, string Assembly), IReadOnlyList<string>> _defining = new();
    private readonly Dictionary<string, IReadOnlyList<string>> _imported = new(StringComparer.Ordinal);

    private ClaimScope(
        Compilation compilation,
        HashSet<INamedTypeSymbol> registered,
        Dictionary<string, List<Registered>> names,
        Dictionary<string, List<ISymbol>> symbols,
        IReadOnlyList<Projection> projections,
        IReadOnlyList<GenericProjection> generics,
        IReadOnlyList<ClaimDiagnostic> problems,
        IReadOnlyList<string> namespaces)
    {
        _compilation = compilation;
        _registered = registered;
        _names = names;
        _symbols = symbols;
        Projections = projections;
        Generics = generics;
        Problems = problems;
        Namespaces = namespaces;
    }

    /// <summary>The namespaces a claim's bare type names resolve in: the project's imports, and its file's.</summary>
    public IReadOnlyList<string> Namespaces { get; }

    /// <summary>This scope with a <c>.claims</c> file's imports added; this scope itself when there are none.</summary>
    public ClaimScope Importing(IReadOnlyList<string> imports) =>
        imports.Count == 0 ? this : new(_compilation, _registered, _names, _symbols, Projections, Generics, Problems, Namespaces.Concat(imports).ToList());

    /// <summary>Whether <paramref name="name"/> (<c>NodaTime.Text</c>) names a namespace of the compilation or one it references.</summary>
    public static bool IsNamespace(Compilation compilation, string name)
    {
        var space = compilation.GlobalNamespace;
        foreach (var part in name.Split('.'))
        {
            space = Child(space, part);
            if (space is null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The registered classes' <c>[ProofmarkProjection]</c> methods, each a static method of one closed parameter.</summary>
    public IReadOnlyList<Projection> Projections { get; }

    /// <summary>
    /// The registered classes' generic <c>[ProofmarkProjection]</c> methods, each of one parameter of a generic type over
    /// the method's own type parameters, at most one for each generic type: registered for each closed type of it the
    /// bound claims compare.
    /// </summary>
    public IReadOnlyList<GenericProjection> Generics { get; }

    /// <summary>A PM0526 for each projection method of another shape, and a PM0520 for each import that names no namespace.</summary>
    public IReadOnlyList<ClaimDiagnostic> Problems { get; }

    /// <summary>The registrations of <paramref name="compilation"/>'s own assembly.</summary>
    public static ClaimScope Of(Compilation compilation)
    {
        var names = new Dictionary<string, List<Registered>>(StringComparer.Ordinal);
        var symbols = new Dictionary<string, List<ISymbol>>(StringComparer.Ordinal);
        var registrations = compilation.Assembly.GetAttributes()
            .Where(attribute => attribute.AttributeClass?.ToDisplayString() == Attribute)
            .ToList();
        var types = registrations
            .SelectMany(attribute => attribute.ConstructorArguments)
            .SelectMany(Values)
            .Select(argument => argument.Value)
            .OfType<INamedTypeSymbol>()
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .ToList();
        foreach (var type in types)
        {
            var members = type.GetMembers()
                .Where(member => member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol or IFieldSymbol)
                .Where(member => member is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, CanBeReferencedByName: true });
            foreach (var group in members.GroupBy(member => member.Name, StringComparer.Ordinal))
            {
                var value = group.FirstOrDefault(member => member is IPropertySymbol or IFieldSymbol);
                var registered = new Registered(
                    Display(type),
                    group.Key,
                    IsMethod: group.Any(member => member is IMethodSymbol),
                    IsValue: value is not null || group.Any(member => member is IMethodSymbol { Parameters.Length: 0 }),
                    ValueIsCall: value is null)
                {
                    Returns = Returns(group.OfType<IMethodSymbol>()),
                };
                if (!names.TryGetValue(group.Key, out var list))
                {
                    names[group.Key] = list = [];
                }

                list.Add(registered);
                symbols[group.Key] = (symbols.TryGetValue(group.Key, out var overloads) ? overloads : Enumerable.Empty<ISymbol>()).Concat(group).ToList();
            }
        }

        var projections = new List<Projection>();
        var generics = new List<GenericProjection>();
        var problems = new List<ClaimDiagnostic>();
        foreach (var method in types.SelectMany(type => type.GetMembers()).OfType<IMethodSymbol>()
            .Where(method => method.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == ProjectionAttribute)))
        {
            var shaped = method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, ReturnsVoid: false, Parameters.Length: 1 }
                && method.Parameters[0] is { RefKind: RefKind.None, Type: { IsRefLikeType: false } };
            var parameter = method.Parameters.FirstOrDefault()?.Type;
            var why = !shaped
                ? "a projection is a public static method that takes one value of a closed type, or of a generic type over the method's own type parameters, and returns what claims compare it as"
                : method.IsGenericMethod && Generic(method) is null
                    ? "a generic projection takes a generic type over its own type parameters, each without constraints, such as CompareAs<T>(Result<T> result)"
                    : method.IsGenericMethod && generics.FirstOrDefault(other => SymbolEqualityComparer.Default.Equals(other.Definition, parameter!.OriginalDefinition)) is { } first
                        ? $"{first.Name} projects {parameter!.OriginalDefinition.ToDisplayString()} already"
                        : null;
            if (why is not null)
            {
                var at = (method.Locations.FirstOrDefault(location => location.IsInSource)
                    ?? registrations[0].ApplicationSyntaxReference!.GetSyntax().GetLocation()).GetLineSpan();
                problems.Add(new ClaimDiagnostic(
                    ClaimDiagnostics.BadProjection,
                    $"{method.ContainingType.Name}.{method.Name} can't be a projection: {why}",
                    new SourceSpot(at.Path, at.StartLinePosition.Line + 1, at.StartLinePosition.Character + 1)));
            }
            else if (method.IsGenericMethod)
            {
                generics.Add(new GenericProjection(((INamedTypeSymbol)parameter!).OriginalDefinition, $"{Display(method.ContainingType)}.{method.Name}", $"{method.ContainingType.Name}.{method.Name}"));
            }
            else
            {
                projections.Add(new Projection(Display(parameter!), $"{Display(method.ContainingType)}.{method.Name}"));
            }
        }

        var namespaces = new List<string>();
        foreach (var attribute in compilation.Assembly.GetAttributes().Where(attribute => attribute.AttributeClass?.ToDisplayString() == NamespaceAttribute))
        {
            foreach (var name in attribute.ConstructorArguments.SelectMany(Values).Select(value => value.Value as string ?? "null"))
            {
                if (IsNamespace(compilation, name))
                {
                    namespaces.Add(name);
                    continue;
                }

                var at = attribute.ApplicationSyntaxReference!.GetSyntax().GetLocation().GetLineSpan();
                problems.Add(new ClaimDiagnostic(
                    ClaimDiagnostics.UnknownName,
                    $"'{name}' in [assembly: ProofmarkNamespace] names no namespace of the project or the assemblies it references",
                    new SourceSpot(at.Path, at.StartLinePosition.Line + 1, at.StartLinePosition.Character + 1)));
            }
        }

        return new ClaimScope(compilation, new HashSet<INamedTypeSymbol>(types, SymbolEqualityComparer.Default), names, symbols, projections, generics, problems, namespaces);
    }

    /// <summary>The registered members called <paramref name="name"/>, one per class: none, one, or an ambiguity.</summary>
    public IReadOnlyList<Registered> Find(string name) => _names.TryGetValue(name, out var list) ? list : [];

    /// <summary>
    /// The public, non-generic types of <paramref name="assembly"/> (the documented member's: a static class, an enum) that no registration names
    /// and that have a public static member called <paramref name="name"/>, as <c>typeof</c> names them, in order: what
    /// a PM0520 tells the user to register. Looked up only for a name nothing defines, once per name.
    /// </summary>
    public IReadOnlyList<string> Defining(string name, string assembly)
    {
        if (!_defining.TryGetValue((name, assembly), out var found))
        {
            _defining[(name, assembly)] = found = [.. _compilation.SourceModule.ReferencedAssemblySymbols.Append(_compilation.Assembly)
                .Where(candidate => candidate.Name == assembly)
                .SelectMany(candidate => Types(candidate.GlobalNamespace))
                .Where(type => type is { DeclaredAccessibility: Accessibility.Public, IsGenericType: false } && !_registered.Contains(type))
                .Where(type => type.GetMembers(name).Any(member =>
                    member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol or IFieldSymbol
                    && member is { IsStatic: true, DeclaredAccessibility: Accessibility.Public }))
                .Select(type => type.ToDisplayString())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(type => type, StringComparer.Ordinal)];
        }

        return found;
    }

    /// <summary>Every type in <paramref name="space"/> and the namespaces and types in it.</summary>
    private static IEnumerable<INamedTypeSymbol> Types(INamespaceOrTypeSymbol space) =>
        space.GetTypeMembers().SelectMany(type => Types(type).Prepend(type))
            .Concat(space is INamespaceSymbol ns ? ns.GetNamespaceMembers().SelectMany(Types) : []);

    /// <summary>
    /// The registered class called <paramref name="name"/>, as generated code names it: a claim constructs it
    /// (<c>Span(1)</c>) and names its static members (<c>Span.FromDays(1)</c>). Null for none, or for two of the name.
    /// </summary>
    public string? TypeNamed(string name)
    {
        var named = _registered.Where(type => type.Name == name && type is { DeclaredAccessibility: Accessibility.Public, IsGenericType: false }).Take(2).ToList();
        var imported = Imported(name);
        return named.Count == 1 ? Display(named[0]) : imported.Count == 1 ? $"global::{imported[0]}" : null;
    }

    /// <summary>
    /// The public, non-generic types called <paramref name="name"/> in the imported namespaces, each qualified
    /// (<c>NodaTime.Duration</c>): one binds, two or more are a name the claim must qualify.
    /// </summary>
    public IReadOnlyList<string> Imported(string name)
    {
        if (!_imported.TryGetValue(name, out var found))
        {
            _imported[name] = found = [.. Namespaces.Select(space => $"{space}.{name}")
                .Where(qualified => Qualified(qualified.Split('.')) is { } type && type.Taken == qualified.Split('.').Length && type.Assemblies.Count == 1)
                .Distinct(StringComparer.Ordinal)];
        }

        return found;
    }

    /// <summary>
    /// The public, non-generic types of <paramref name="assembly"/> called <paramref name="name"/> that no registration
    /// names, as <c>typeof</c> names them, with their namespaces: what a PM0520 on a type's name tells the user to import.
    /// </summary>
    public IReadOnlyList<(string Type, string Namespace)> Unregistered(string name, string assembly) =>
        [.. _compilation.SourceModule.ReferencedAssemblySymbols.Append(_compilation.Assembly)
            .Where(candidate => candidate.Name == assembly)
            .SelectMany(candidate => Types(candidate.GlobalNamespace))
            .Where(type => type.Name == name && type is { DeclaredAccessibility: Accessibility.Public, IsGenericType: false } && !_registered.Contains(type))
            .Select(type => (type.ToDisplayString(), type.ContainingNamespace.ToDisplayString()))
            .Distinct()
            .OrderBy(type => type.Item1, StringComparer.Ordinal)];

    /// <summary>
    /// The longest prefix of a dotted name's parts (<c>NodaTime.LocalDate.Add</c>) that names a public, non-generic type of
    /// the compilation or one it references, and how many parts it takes; null when no prefix names one. A fully
    /// qualified name is explicit, so it needs no registration. Two assemblies that define the type give both.
    /// </summary>
    public QualifiedType? Qualified(IReadOnlyList<string> parts)
    {
        QualifiedType? longest = null;
        var space = _compilation.GlobalNamespace;
        for (var at = 0; at < parts.Count && space is not null; at++)
        {
            var types = Visible(space.GetTypeMembers(parts[at], 0));
            var taken = at + 1;
            while (types.Count == 1 && taken < parts.Count && Visible(types[0].GetTypeMembers(parts[taken], 0)) is { Count: > 0 } nested)
            {
                types = nested;
                taken++;
            }

            longest = types.Count > 0 ? new QualifiedType(Display(types[0]), [.. types.Select(type => type.ContainingAssembly.Name).OrderBy(name => name, StringComparer.Ordinal)], taken) : longest;
            space = Child(space, parts[at]);
        }

        return longest;
    }

    /// <summary>How many of a dotted name's leading parts name a namespace (<c>Lib.Text</c> of <c>Lib.Text.Nope</c>); 0 for none.</summary>
    public int Namespace(IReadOnlyList<string> parts)
    {
        var space = _compilation.GlobalNamespace;
        var taken = 0;
        while (taken < parts.Count && Child(space, parts[taken]) is { } child)
        {
            space = child;
            taken++;
        }

        return taken;
    }

    /// <summary>A params attribute argument's values: the array's elements, none for a null array.</summary>
    private static IEnumerable<TypedConstant> Values(TypedConstant argument) => argument.IsNull ? [] : argument.Values;

    private static INamespaceSymbol? Child(INamespaceSymbol space, string name) => space.GetNamespaceMembers().FirstOrDefault(member => member.Name == name);

    private static List<INamedTypeSymbol> Visible(IEnumerable<INamedTypeSymbol> types) =>
        [.. types.Where(type => type.DeclaredAccessibility == Accessibility.Public)];

    /// <summary>Every registered member called <paramref name="name"/>, each overload, from every registered class.</summary>
    public IReadOnlyList<ISymbol> Symbols(string name) => _symbols.TryGetValue(name, out var list) ? list : [];

    /// <summary>The one non-generic type <paramref name="methods"/> all return; empty when there is none.</summary>
    private static string Returns(IEnumerable<IMethodSymbol> methods)
    {
        var returns = methods.Select(method => method.ReturnType).Distinct<ITypeSymbol>(SymbolEqualityComparer.Default).ToList();
        return returns.Count == 1 && returns[0] is INamedTypeSymbol { IsGenericType: false } named ? Display(named) : "";
    }

    /// <summary>A type as generated code names it: <c>global::Lib.ResultTags</c>.</summary>
    public static string Display(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    /// <summary>
    /// The generic type a generic projection method takes, when it takes one over exactly its own type parameters, in
    /// order and each without constraints, so every closed type of it can be passed; null for any other parameter.
    /// </summary>
    private static INamedTypeSymbol? Generic(IMethodSymbol method)
    {
        var named = method.Parameters[0].Type as INamedTypeSymbol;
        var over = named is not null && Enumerable.SequenceEqual(named.TypeArguments, method.TypeParameters.Cast<ITypeSymbol>(), SymbolEqualityComparer.Default);
        var free = method.TypeParameters.All(parameter => parameter is
        {
            HasReferenceTypeConstraint: false, HasValueTypeConstraint: false, HasUnmanagedTypeConstraint: false,
            HasNotNullConstraint: false, HasConstructorConstraint: false, ConstraintTypes.Length: 0,
        });
        return over && free ? named!.OriginalDefinition : null;
    }
}

/// <summary>
/// What a bare input becomes in a place of a closed type: a tag or <c>[]</c> cast to it,
/// <c>((global::Lib.Option&lt;int&gt;)(None))</c>, which C# can target-type where it can't infer.
/// </summary>
/// <param name="Cast">The type, as a cast names it.</param>
internal sealed record BareInput(string Cast)
{
    /// <summary>
    /// The C# name of the number type the place takes (<c>int</c> for an int place, or for an <c>int[]</c> or a sequence
    /// of ints), which arithmetic and lists in a claim's input are written in, as the host would write them; empty
    /// when the place takes no number.
    /// </summary>
    public string Number { get; init; } = "";

    /// <summary>Whether the place takes many numbers, an array or a sequence an array is, rather than one.</summary>
    public bool Many { get; init; }

    /// <summary>The bare input for a place of <paramref name="type"/>; null when the type is open.</summary>
    public static BareInput? Of(ITypeSymbol type) => Open(type) ? null : new BareInput(ClaimScope.Display(type))
    {
        Number = NumberOf(type) ?? (Element(type) is { } element ? NumberOf(element) ?? "" : ""),
        Many = NumberOf(type) is null && Element(type) is { } many && NumberOf(many) is not null,
    };

    /// <summary>The C# name of a number type; null for any other type.</summary>
    private static string? NumberOf(ITypeSymbol type) => type.SpecialType switch
    {
        SpecialType.System_SByte => "sbyte",
        SpecialType.System_Byte => "byte",
        SpecialType.System_Int16 => "short",
        SpecialType.System_UInt16 => "ushort",
        SpecialType.System_Int32 => "int",
        SpecialType.System_UInt32 => "uint",
        SpecialType.System_Int64 => "long",
        SpecialType.System_UInt64 => "ulong",
        SpecialType.System_Single => "float",
        SpecialType.System_Double => "double",
        SpecialType.System_Decimal => "decimal",
        _ => null,
    };

    /// <summary>The element of an array, or of a sequence an array converts to (<c>IReadOnlyList&lt;T&gt;</c>); null otherwise.</summary>
    private static ITypeSymbol? Element(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => array.ElementType,
        INamedTypeSymbol { TypeArguments.Length: 1 } named when named.OriginalDefinition.SpecialType is SpecialType.System_Collections_Generic_IEnumerable_T
            or SpecialType.System_Collections_Generic_IReadOnlyList_T or SpecialType.System_Collections_Generic_IReadOnlyCollection_T
            or SpecialType.System_Collections_Generic_IList_T or SpecialType.System_Collections_Generic_ICollection_T => named.TypeArguments[0],
        _ => null,
    };

    /// <summary>Whether the type has a type parameter in it, which generated code can't name.</summary>
    internal static bool Open(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => Open(array.ElementType),
        _ => type is INamedTypeSymbol named && named.TypeArguments.Any(Open),
    };
}

/// <summary>How a delegate returns: nothing, a value, a task, or a task of a value.</summary>
internal enum DelegateReturn
{
    /// <summary>It returns nothing.</summary>
    Void,

    /// <summary>It returns a value.</summary>
    Value,

    /// <summary>It returns a <c>Task</c> or <c>ValueTask</c> of no value.</summary>
    Task,

    /// <summary>It returns a <c>Task&lt;T&gt;</c> or <c>ValueTask&lt;T&gt;</c>.</summary>
    TaskOfValue,
}

/// <summary>
/// A parameter of the documented member whose type is a delegate, which a claim's lambda or stand-in stands in for.
/// Claims never say async: a lambda for a delegate that returns a task of a value is written as an async lambda, and a
/// name the claim never defines becomes a delegate that records its calls and returns a default, completed if a task.
/// </summary>
/// <param name="Arity">How many parameters the delegate takes.</param>
/// <param name="Returns">How it returns.</param>
/// <param name="Settled">
/// Whether its result type is known without it: false when the result has a type argument the call infers from what
/// the delegate returns (<c>Map(f)</c>), which only a definition in the claim can fix.
/// </param>
/// <param name="Types">Each of its parameters' types, as a cast names them; null for one with a type parameter in it.</param>
internal sealed record DelegateSlot(int Arity, DelegateReturn Returns, bool Settled, IReadOnlyList<string?> Types)
{
    /// <summary>The slot for a parameter of <paramref name="method"/> of <paramref name="type"/>; null when it is not a delegate.</summary>
    public static DelegateSlot? Of(ITypeSymbol type, IMethodSymbol method)
    {
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Delegate, DelegateInvokeMethod: { } invoke })
        {
            return null;
        }

        var types = invoke.Parameters.Select(p => BareInput.Open(p.Type) ? null : ClaimScope.Display(p.Type)).ToList();
        var returns = invoke.ReturnsVoid
            ? DelegateReturn.Void
            : Awaited(invoke.ReturnType) switch
            {
                0 => DelegateReturn.Task,
                1 => DelegateReturn.TaskOfValue,
                _ => DelegateReturn.Value,
            };
        return new DelegateSlot(invoke.Parameters.Length, returns, !Names(invoke.ReturnType, method), types);
    }

    /// <summary>A <c>Task</c> or <c>ValueTask</c>'s number of type arguments (0 or 1); -1 for any other type.</summary>
    internal static int Awaited(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "Task" or "ValueTask", Arity: 0 or 1 } named
        && named.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks"
            ? named.Arity
            : -1;

    /// <summary>Whether <paramref name="type"/> has one of <paramref name="method"/>'s own type parameters in it.</summary>
    private static bool Names(ITypeSymbol type, IMethodSymbol method) => type switch
    {
        ITypeParameterSymbol parameter => SymbolEqualityComparer.Default.Equals(parameter.DeclaringMethod, method),
        IArrayTypeSymbol array => Names(array.ElementType, method),
        INamedTypeSymbol named => named.TypeArguments.Any(argument => Names(argument, method)),
        _ => false,
    };
}

/// <summary>A projection: the type it projects and the method, as generated code names them.</summary>
/// <param name="Type">The projected type: <c>global::Resultful.VoidResult</c>.</param>
/// <param name="Method">The method: <c>global::Corpus.ResultfulTags.CompareAs</c>.</param>
internal sealed record Projection(string Type, string Method);

/// <summary>A generic projection: the generic type it projects, and the method as generated code and a message name it.</summary>
/// <param name="Definition">The generic type: <c>Resultful.Result&lt;T&gt;</c>.</param>
/// <param name="Method">The method: <c>global::Corpus.ResultfulTags.CompareAs</c>.</param>
/// <param name="Name">The method as a message names it: <c>ResultfulTags.CompareAs</c>.</param>
internal sealed record GenericProjection(INamedTypeSymbol Definition, string Method, string Name);

/// <summary>A registered member: its class, its name, and how a claim can use it.</summary>
/// <param name="Type">The registered class: <c>global::Lib.ResultTags</c>.</param>
/// <param name="Name">The member's name.</param>
/// <param name="IsMethod">Whether it is a method, called with arguments.</param>
/// <param name="IsValue">Whether a bare name means it: a property, a field, or a method with no parameters.</param>
/// <param name="ValueIsCall">Whether the bare name is a call, <c>None()</c>, because no property or field has it.</param>
internal sealed record Registered(string Type, string Name, bool IsMethod, bool IsValue, bool ValueIsCall)
{
    /// <summary>
    /// The type every method of the name returns, as generated code names it, which an outcome's <c>Fail(_)</c> tests a
    /// value against; empty when they differ or it is generic.
    /// </summary>
    public string Returns { get; init; } = "";
}

/// <summary>
/// The member a claim block documents, as values: how a claim's call reaches it. A claim with inputs calls it with
/// them; a static or extension method takes them in parameter order, an instance member on the first.
/// </summary>
/// <param name="Type">The containing type as generated code names it.</param>
/// <param name="Name">The member's name: <c>Add</c>; a constructor's is its type's.</param>
/// <param name="Kind">What the member is.</param>
/// <param name="IsStatic">Whether it is static (an extension method is).</param>
/// <param name="IsExtension">Whether it is an extension method.</param>
/// <param name="Parameters">Its parameter names, in order.</param>
/// <param name="Namespace">The containing type's namespace, for its extension methods.</param>
/// <param name="DocId">Its documentation ID.</param>
/// <param name="Display">How messages name it: <c>Calc.Add(int, int)</c>.</param>
internal sealed record DocTarget(
    string Type,
    string Name,
    DocMemberKind Kind,
    bool IsStatic,
    bool IsExtension,
    IReadOnlyList<string> Parameters,
    string Namespace,
    string DocId,
    string Display)
{
    /// <summary>Whether it is a user-defined conversion operator, whose claims convert their operand: <c>"SAVE10" --&gt; Some("SAVE10")</c>.</summary>
    public bool IsConversion { get; init; }

    /// <summary>
    /// The type a bare input takes in each place (the receiver first for an instance member, then each parameter), as
    /// a cast; null where the type has a type argument the claim would have to fix.
    /// </summary>
    public IReadOnlyList<BareInput?> Places { get; init; } = [];

    /// <summary>
    /// How a plain input reaches each place whose type is a task of a value, as claims never say async: the call that
    /// makes a completed one (<c>global::System.Threading.Tasks.Task.FromResult</c>); null for any other place. Such a
    /// place's <see cref="Places"/> entry is its value's type.
    /// </summary>
    public IReadOnlyList<string?> Lifts { get; init; } = [];

    /// <summary>Each parameter's delegate slot, in order; null for a parameter that is not a delegate.</summary>
    public IReadOnlyList<DelegateSlot?> Delegates { get; init; } = [];

    /// <summary>The declaring type's own name, which a claim may construct or name statics on; empty for a generic type.</summary>
    public string TypeName { get; init; } = "";

    /// <summary>Whether its last parameter is a params array, which takes every argument past it.</summary>
    public bool Spreads { get; init; }

    /// <summary>The name of the assembly that holds the member, where a PM0520 looks for a class to register.</summary>
    public string Assembly { get; init; } = "";

    /// <summary>
    /// The declaring type's name when the member is an override or implements an interface member, so a claim's receiver
    /// is checked at run time to be of it (<c>Base.Make() -- F()</c> may run another override); empty otherwise, and for a
    /// generic or ref-like type, which no type test or type argument can name.
    /// </summary>
    public string Dispatched { get; init; } = "";

    /// <summary>
    /// The interface an explicit implementation is called through (<c>global::System.IComparable</c> for
    /// <c>int IComparable.CompareTo(object)</c>), as only a receiver of the interface type reaches it; empty otherwise.
    /// </summary>
    public string Through { get; init; } = "";

    /// <summary>The receiver of an instance method, then each parameter's type.</summary>
    private static IEnumerable<ITypeSymbol> PlaceTypes(IMethodSymbol method) =>
        (method.IsStatic ? [] : new[] { (ITypeSymbol)method.ContainingType }).Concat(method.Parameters.Select(p => p.Type));

    /// <summary>The value type of a <c>Task&lt;T&gt;</c> or <c>ValueTask&lt;T&gt;</c>; null for any other type.</summary>
    private static ITypeSymbol? Awaited(ITypeSymbol type) =>
        DelegateSlot.Awaited(type) == 1 ? ((INamedTypeSymbol)type).TypeArguments[0] : null;

    /// <summary>The interface member <paramref name="symbol"/> explicitly implements; null when it implements none.</summary>
    private static ISymbol? Explicit(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 } method => method.ExplicitInterfaceImplementations[0],
        IPropertySymbol { ExplicitInterfaceImplementations.Length: > 0 } property => property.ExplicitInterfaceImplementations[0],
        _ => null,
    };

    /// <summary>Whether a call of <paramref name="symbol"/> through a base or interface may run another member.</summary>
    private static bool Dispatchable(ISymbol symbol) =>
        !symbol.IsStatic && !symbol.ContainingType.IsGenericType && !symbol.ContainingType.IsRefLikeType
            && (symbol.IsOverride || symbol.ContainingType.AllInterfaces.SelectMany(face => face.GetMembers())
                .Any(face => SymbolEqualityComparer.Default.Equals(symbol.ContainingType.FindImplementationForInterfaceMember(face), symbol)));

    /// <summary>The target for <paramref name="symbol"/>.</summary>
    public static DocTarget Of(ISymbol symbol, DocMemberKind kind, string name) => new(
        ClaimScope.Display(symbol.ContainingType),
        Explicit(symbol)?.Name ?? name,
        kind,
        symbol.IsStatic,
        symbol is IMethodSymbol { IsExtensionMethod: true },
        symbol is IMethodSymbol method ? [.. method.Parameters.Select(p => p.Name)] : [],
        symbol.ContainingNamespace.IsGlobalNamespace ? "" : symbol.ContainingNamespace.ToDisplayString(),
        symbol.GetDocumentationCommentId()!,
        symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat))
    {
        IsConversion = symbol is IMethodSymbol { MethodKind: MethodKind.Conversion },
        Assembly = symbol.ContainingAssembly.Name,
        Places = symbol is IMethodSymbol invoked
            ? [.. PlaceTypes(invoked).Select(type => BareInput.Of(Awaited(type) ?? type))]
            : symbol.IsStatic ? [] : [BareInput.Of(symbol.ContainingType)],
        Lifts = symbol is IMethodSymbol lifted
            ? [.. PlaceTypes(lifted).Select(type => Awaited(type) is null ? null : $"global::System.Threading.Tasks.{type.Name}.FromResult")]
            : [],
        Spreads = symbol is IMethodSymbol spread && spread.Parameters.Length > 0 && spread.Parameters[spread.Parameters.Length - 1].IsParams,
        // A params array's slot is its element's: each lambda in ThenAsync(f, g) is one of its delegates.
        TypeName = symbol.ContainingType.IsGenericType ? "" : symbol.ContainingType.Name,
        Dispatched = Dispatchable(symbol) ? symbol.ContainingType.Name : "",
        Through = Explicit(symbol) is { } face ? ClaimScope.Display(face.ContainingType) : "",
        Delegates = symbol is IMethodSymbol owner
            ? [.. owner.Parameters.Select(p => DelegateSlot.Of(p is { IsParams: true, Type: IArrayTypeSymbol array } ? array.ElementType : p.Type, owner))]
            : [],
    };
}

/// <summary>The type a dotted name's leading parts name, as generated code names it, and how many parts that takes.</summary>
/// <param name="Type">The type, as generated code names it.</param>
/// <param name="Assemblies">The assembly that defines it, or each one when two do, which C# could not choose between.</param>
/// <param name="Taken">How many of the name's parts name the type; the rest are its members.</param>
internal sealed record QualifiedType(string Type, IReadOnlyList<string> Assemblies, int Taken);
