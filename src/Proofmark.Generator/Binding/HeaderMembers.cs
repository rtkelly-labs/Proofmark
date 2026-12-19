using Microsoft.CodeAnalysis;
using Proofmark.Claims;
using Proofmark.Claims.Headers;
using Proofmark.Expressions;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.Binding;

/// <summary>
/// Resolves a <c>.claims</c> header that names a member (<see cref="ClaimsHeader"/>) to the members it names, and
/// gives each claim under it the one member it calls: the header's holes narrow the group, then each claim's count of
/// arguments. Each member a claim calls becomes a member of its own, with its documentation ID and those claims (and
/// every definition), so it binds as a doc-ID header's member does, and its tests are named for it.
/// <code>
/// MoreEnumerable.Batch
///     [1, 2, 3] -- Batch(2) --&gt; …            ──▶ M:MoreLinq.MoreEnumerable.Batch``1(…,System.Int32)
///     [1, 2, 3] -- Batch(2, b =&gt; b) --&gt; …    ──▶ M:MoreLinq.MoreEnumerable.Batch``2(…,System.Int32,…)
/// </code>
/// </summary>
internal static class HeaderMembers
{
    /// <summary>One member per member the header's claims call, or none, with the header's or a claim's diagnostic.</summary>
    public static IEnumerable<DocMember> Expand(DocMember header, Compilation compilation, List<ClaimDiagnostic> diagnostics)
    {
        var parsed = ClaimsHeader.Parse(header.DocId, out _)!;
        var (group, problem, code) = Resolve(parsed, header.DocId, compilation, header.Imports);
        if (problem is not null)
        {
            diagnostics.Add(new ClaimDiagnostic(code, problem, header.Spot));
            return [];
        }

        // Each claim goes to the one member its arguments fit; a definition goes to every member, as any claim may use it.
        var lines = header.Blocks[0].Lines;
        if (group.Count == 1)
        {
            return [Member(header, group[0], [.. lines])];
        }

        var claims = group.ToDictionary(member => member, _ => new List<DocLine>(), SymbolEqualityComparer.Default);
        var shared = new List<DocLine>();

        // A claim that applies a named step fits as the step's call, and every use of one step calls one member.
        var parsedLines = lines.Select(line => (Line: line, Parsed: ClaimParser.ParseLine(line.Text, new Position(line.Spot.Line, line.Spot.Column)))).ToList();
        var definitions = parsedLines.Select(item => item.Parsed.Line).OfType<ClaimDefinition>()
            .GroupBy(definition => definition.Name.Text).ToDictionary(named => named.Key, named => named.Last().Value);
        var steps = new Dictionary<string, ISymbol>();
        foreach (var (line, result) in parsedLines)
        {
            // Report a refusal once, even when no overload gets a claim or several share the block.
            if (result.Diagnostics.Count > 0)
            {
                foreach (var diagnostic in result.Diagnostics)
                {
                    diagnostics.Add(new ClaimDiagnostic(diagnostic.Code, diagnostic.Message, line.Spot with { Column = diagnostic.Position.Column }));
                }

                continue;
            }

            if (result.Line is not Claim claim)
            {
                shared.Add(line);
                continue;
            }

            // A group of more than one is a method's overloads or a type's constructors: a property's name is its own.
            var fitted = ClaimSteps.Fitted(claim, definitions);
            var fits = group.Where(member => Fits((IMethodSymbol)member, fitted)).ToList();
            var step = claim.When.Operation.Expression is IdentifierExpr { Name: var name } && !ReferenceEquals(fitted, claim) ? name : null;
            if (fits.Count == 1 && step is not null && steps.TryGetValue(step, out var earlier) && !SymbolEqualityComparer.Default.Equals(earlier, fits[0]))
            {
                diagnostics.Add(new ClaimDiagnostic(ClaimDiagnostics.Ambiguous, $"'{line.Text}' uses the step {step} as {Hole(fits[0])}, where an earlier claim uses it as {Hole(earlier)}; a step calls one member, so make a step for each", line.Spot));
                continue;
            }

            if (fits.Count == 1)
            {
                if (step is not null)
                {
                    steps[step] = fits[0];
                }

                claims[fits[0]].Add(line);
                continue;
            }

            diagnostics.Add(fits.Count == 0
                ? new ClaimDiagnostic(ClaimDiagnostics.Unpinned, $"'{line.Text}' calls none of the members '{header.DocId}' names, which take {Takes(group)}: {Listed(group)}; give it the arguments one of them takes", line.Spot)
                : new ClaimDiagnostic(ClaimDiagnostics.Ambiguous, $"'{line.Text}' could call any of {Listed(fits)}; narrow the header with holes to the one it calls, such as {Hole(fits[0])}", line.Spot));
        }

        return group.Where(member => claims[member].Count > 0)
            .Select(member => Member(header, member, [.. lines.Where(line => shared.Contains(line) || claims[member].Contains(line))]));
    }

    /// <summary>The members a header names, or why it names none, with its code.</summary>
    internal static (List<ISymbol> Group, string? Problem, string Code) Resolve(ClaimsHeader header, string text, Compilation compilation, IReadOnlyList<string> imports)
    {
        var segments = header.Segments;
        List<INamespaceSymbol> scopes = [compilation.GlobalNamespace, .. imports.Select(import => Namespace(compilation, import)).OfType<INamespaceSymbol>()];

        // A type the whole name gives, with parameters, is its constructors: LocalDate(_, _, _).
        var whole = header.Operator is null && header.Parameters is not null ? Types(scopes, segments) : [];
        var owners = header.Operator is not null ? Types(scopes, segments)
            : whole.Count > 0 ? whole
            : segments.Count > 1 ? Types(scopes, segments.Take(segments.Count - 1).ToList())
            : [];
        var explicitly = whole.Count == 0 && header.Operator is null && owners.Count == 0 && segments.Count > 2;
        if (explicitly)
        {
            owners = Types(scopes, segments.Take(segments.Count - 2).ToList());
        }

        if (owners.Count == 0)
        {
            var named = string.Join(".", (header.Operator is null ? segments.Take(segments.Count - 1) : segments).Select(segment => segment.Name));
            return ([], segments.Count == 1 && header.Operator is null
                ? $"'{text}' names no type; a header names the type, then the member, such as Calc.{segments[0].Name}"
                : $"'{named}' is no type of the project, its references or the file's using lines; write the type's name, qualified if no using line imports it", ClaimDiagnostics.NoMember);
        }

        if (owners.Count > 1)
        {
            return ([], $"'{text}' could mean a type of more than one namespace: {string.Join(" or ", owners.Select(owner => owner.ToDisplayString()))}; qualify it", ClaimDiagnostics.Ambiguous);
        }

        var owner = owners[0];
        var name = segments[segments.Count - 1];
        var members = whole.Count > 0 ? owner.InstanceConstructors.Where(Public).Cast<ISymbol>().ToList()
            : header.Operator is { } op ? Operators(owner, op)
            : explicitly ? owner.GetMembers().Where(member => Implements(member, segments[segments.Count - 2], name.Name)).ToList()
            : Named(owner, name.Name);
        var group = members.Where(member => Narrows(header, name, member)).ToList();
        return group.Count > 0 ? (group, null, "")
            : members.Count == 0 ? ([], $"'{owner.Name}' has no public member '{text.Substring(text.LastIndexOf('.') + 1)}' a claim can call", ClaimDiagnostics.NoMember)
            : ([], $"'{text}' matches none of its members: {Listed(members)}", ClaimDiagnostics.NoMember);
    }

    /// <summary>A member as a header names it exactly, with holes for its type parameters: <c>MoreEnumerable.Batch[_](IEnumerable[_], int)</c>.</summary>
    internal static string Hole(ISymbol member)
    {
        var owner = Owner(member.ContainingType);
        var parameters = member is IMethodSymbol method ? "(" + string.Join(", ", method.Parameters.Select(p => ClaimTypeNames.Print(p.Type))) + ")" : "";
        return member switch
        {
            IMethodSymbol { MethodKind: MethodKind.Constructor } => owner + parameters,
            IMethodSymbol { MethodKind: MethodKind.Conversion } conversion => $"{owner}.{(conversion.Name == "op_Implicit" ? "implicit" : "explicit")} operator {ClaimTypeNames.Print(conversion.ReturnType)}{parameters}",
            IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } op => $"{owner}.operator {Token(op.Name)}{parameters}",
            IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 } impl => $"{owner}.{ClaimTypeNames.Print(impl.ExplicitInterfaceImplementations[0].ContainingType)}.{impl.ExplicitInterfaceImplementations[0].Name}{parameters}",
            IMethodSymbol { Arity: > 0 } generic => $"{owner}.{generic.Name}[{string.Join(", ", generic.TypeParameters.Select(_ => "_"))}]{parameters}",
            _ => $"{owner}.{member.Name}{parameters}",
        };
    }

    /// <summary>A type as a header names it: within the types that contain it, its type parameters holes, <c>Outer.Inner[_]</c>.</summary>
    private static string Owner(INamedTypeSymbol type) =>
        (type.ContainingType is { } outer ? Owner(outer) + "." : "") + type.Name + (type.Arity > 0 ? "[" + string.Join(", ", type.TypeParameters.Select(_ => "_")) + "]" : "");

    private static string Listed(IEnumerable<ISymbol> members) => string.Join(", ", members.Select(Hole));

    private static string Takes(IReadOnlyList<ISymbol> group) =>
        string.Join(" or ", group.Select(member => member is IMethodSymbol method ? method.Parameters.Length : 0).Distinct().OrderBy(n => n)) + " arguments";

    /// <summary>The member a header's claims call, as a member of its own: its documentation ID, kind and claim name.</summary>
    private static DocMember Member(DocMember header, ISymbol member, List<DocLine> lines)
    {
        var (kind, name) = member switch
        {
            IPropertySymbol => (DocMemberKind.Property, member.Name),
            IMethodSymbol { MethodKind: MethodKind.Constructor } => (DocMemberKind.Constructor, member.ContainingType.Name),
            IMethodSymbol { MethodKind: MethodKind.Conversion or MethodKind.UserDefinedOperator } => (DocMemberKind.Operator, member.Name),
            IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 } impl => (DocMemberKind.Method, impl.ExplicitInterfaceImplementations[0].Name),
            _ => (DocMemberKind.Method, member.Name),
        };
        // A member of a constructed type, IPattern<string>.Format through IShown, is its definition's: M:Lib.IPattern`1.Format(`0).
        return new DocMember(member.OriginalDefinition.GetDocumentationCommentId()!, kind, name, header.Spot, EquatableArray.Of(new DocBlock(null, EquatableArray.From(lines)))) { Imports = header.Imports, Source = header.Source };
    }

    /// <summary>
    /// Whether a claim's arguments fit <paramref name="method"/>: its inputs and the call's own arguments, and the value
    /// the call is made on, which is the receiver of an instance member and, for a static one, an extension method's
    /// first argument or the type it is called through, <c>Duration.Multiply(d, 2)</c>.
    /// </summary>
    private static bool Fits(IMethodSymbol method, Claim claim)
    {
        var operation = claim.When.Operation.Expression;

        // A constructor is called by its type's name, as an input, Box(1, 2) -- Value --> 3, or as the claim's own call.
        if (method.MethodKind == MethodKind.Constructor)
        {
            var made = claim.When.Inputs.Select(input => input.Value.Expression).Append(operation)
                .OfType<CallExpr>().FirstOrDefault(call => call.Function == method.ContainingType.Name);
            return made is not null && Takes(method, made.Arguments.Count);
        }

        // A conversion takes the one value it converts, 3 --> Box(3), so its result type, or a typed hole, picks it.
        if (method.MethodKind == MethodKind.Conversion)
        {
            return true;
        }

        var given = claim.When.Inputs.Count + (operation is CallExpr call ? call.Arguments.Count : 0);
        var through = operation is CallExpr { Target: not null };
        if (!method.IsStatic)
        {
            return Takes(method, given + (through ? 1 : 0) - 1);
        }

        return Takes(method, given) || (through && Takes(method, given + 1));
    }

    private static bool Takes(IMethodSymbol method, int count) =>
        count >= method.Parameters.Count(p => !p.IsOptional && !p.IsParams) && (count <= method.Parameters.Length || method.Parameters.Any(p => p.IsParams));

    /// <summary>Whether <paramref name="member"/> is one the header's holes and types allow.</summary>
    private static bool Narrows(ClaimsHeader header, HeaderSegment name, ISymbol member)
    {
        // A constructor's type arguments are its type's, which named it.
        var method = member as IMethodSymbol;
        if (header.Operator is null && name.Arguments is { } arguments && method?.MethodKind != MethodKind.Constructor && (method?.Arity ?? 0) != arguments.Count)
        {
            return false;
        }

        // An operator is a method.
        if (header.Operator?.Result is { } result && !ClaimTypeNames.Matches(result, method!.ReturnType))
        {
            return false;
        }

        return header.Parameters is not { } parameters
            || (method is not null && method.Parameters.Length == parameters.Count && parameters.Zip(method.Parameters, (type, parameter) => ClaimTypeNames.Matches(type, parameter.Type)).All(same => same));
    }

    /// <summary>A type's public members of a name a claim can call, from the nearest type in its bases that has one, as C# looks a member up.</summary>
    private static List<ISymbol> Named(INamedTypeSymbol owner, string name)
    {
        foreach (var type in Bases(owner))
        {
            var found = type.GetMembers(name).Where(member => Public(member) && member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol { IsIndexer: false }).ToList();
            if (found.Count > 0)
            {
                return found;
            }
        }

        return [];
    }

    private static IEnumerable<INamedTypeSymbol> Bases(INamedTypeSymbol owner)
    {
        for (var type = owner; type is not null; type = type.BaseType)
        {
            yield return type;
        }

        foreach (var face in owner.AllInterfaces)
        {
            yield return face;
        }
    }

    /// <summary>The operators or conversions a header names: <c>==</c> is op_Equality; <c>+</c> is binary or unary.</summary>
    private static List<ISymbol> Operators(INamedTypeSymbol owner, HeaderOperator op)
    {
        var names = op.Result is not null
            ? [op.Token == "implicit" ? "op_Implicit" : "op_Explicit"]
            : OperatorNames.Where(pair => pair.Token == op.Token).Select(pair => pair.Metadata).ToList();
        return [.. owner.GetMembers().Where(member => Public(member) && names.Contains(member.Name))];
    }

    /// <summary>An operator's token from its metadata name: <c>==</c> for op_Equality.</summary>
    private static string Token(string metadata) => OperatorNames.First(pair => pair.Metadata == metadata).Token;

    /// <summary>Each operator C# lets a type define, by its token and its metadata name; a unary and a binary share + and -.</summary>
    private static readonly (string Token, string Metadata)[] OperatorNames =
    [
        ("+", "op_Addition"), ("+", "op_UnaryPlus"), ("-", "op_Subtraction"), ("-", "op_UnaryNegation"), ("==", "op_Equality"),
        ("!=", "op_Inequality"), ("<", "op_LessThan"), (">", "op_GreaterThan"), ("<=", "op_LessThanOrEqual"),
        (">=", "op_GreaterThanOrEqual"), ("*", "op_Multiply"), ("/", "op_Division"), ("%", "op_Modulus"), ("!", "op_LogicalNot"),
        ("~", "op_OnesComplement"), ("++", "op_Increment"), ("--", "op_Decrement"), ("&", "op_BitwiseAnd"), ("|", "op_BitwiseOr"),
        ("^", "op_ExclusiveOr"), ("<<", "op_LeftShift"), (">>", "op_RightShift"), (">>>", "op_UnsignedRightShift"), ("true", "op_True"), ("false", "op_False"),
    ];

    /// <summary>Whether <paramref name="member"/> explicitly implements <paramref name="name"/> of the interface <paramref name="face"/> names: <c>IComparable</c>, or <c>IComparable[Deeper]</c>.</summary>
    private static bool Implements(ISymbol member, HeaderSegment face, string name) =>
        member is IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 } method
        && method.ExplicitInterfaceImplementations[0] is var implemented
        && implemented.Name == name
        && implemented.ContainingType.Name == face.Name
        && implemented.ContainingType.TypeArguments.Length == (face.Arguments?.Count ?? 0)
        && (face.Arguments ?? []).Zip(implemented.ContainingType.TypeArguments, (type, argument) => ClaimTypeNames.Matches(type, argument)).All(same => same);

    private static bool Public(ISymbol member) => member.DeclaredAccessibility == Accessibility.Public;

    /// <summary>The public types a dotted name gives, from each scope: the global namespace and each imported one.</summary>
    private static List<INamedTypeSymbol> Types(IReadOnlyList<INamespaceSymbol> scopes, IReadOnlyList<HeaderSegment> segments)
    {
        IEnumerable<INamedTypeSymbol> found = [];
        foreach (var scope in scopes)
        {
            IEnumerable<INamespaceOrTypeSymbol> current = [scope];
            foreach (var segment in segments)
            {
                current = [.. current.SelectMany(container => container.GetMembers(segment.Name)).OfType<INamespaceOrTypeSymbol>()
                    .Where(next => next is INamedTypeSymbol type
                        ? Public(type) && (segment.Arguments is null || type.Arity == segment.Arguments.Count)
                        : segment.Arguments is null)];
            }

            found = found.Concat(current.OfType<INamedTypeSymbol>());
        }

        return [.. found.Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)];
    }

    /// <summary>The namespace a dotted name gives, across the project and its references; null when none.</summary>
    private static INamespaceSymbol? Namespace(Compilation compilation, string name)
    {
        INamespaceSymbol? current = compilation.GlobalNamespace;
        foreach (var part in name.Split('.'))
        {
            current = current?.GetNamespaceMembers().FirstOrDefault(member => member.Name == part);
        }

        return current;
    }
}
