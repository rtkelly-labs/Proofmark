using System.Globalization;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Claims;
using Proofmark.Expressions;
using Proofmark.Generator.Emit;
using Proofmark.Values;
using ITypeSymbol = Microsoft.CodeAnalysis.ITypeSymbol;
using SymbolEqualityComparer = Microsoft.CodeAnalysis.SymbolEqualityComparer;

namespace Proofmark.Generator.Binding;

/// <summary>
/// Lowers a claim's expressions to C#. Names resolve in a fixed order, each explicit: a lambda's parameter, a
/// definition in the block (written in place, so C# infers its types where it is used), the documented member, a
/// registered function or value, a CEL function. Anything else is a diagnostic, never a guess. Operators keep CEL's
/// meaning where C#'s differs (<c>==</c> compares values, as Proofmark.Testing's <c>ClaimEquality</c> says), and
/// .NET calls are left to C#, which infers generics, picks overloads and finds extension methods.
/// <code>
/// Some(2) -- Map(x => x + 1)   with Some registered, Map on Option ──▶ global::Lib.ResultTags.Some(2).Map(x => (x + 1))
/// [1, 2] == [1, 2]                                                 ──▶ global::Proofmark.Testing.ClaimEquality.Equal(…)
/// </code>
/// </summary>
internal sealed class ClaimLowering
{
    private const string Testing = "global::Proofmark.Testing.";
    private const string Linq = "global::System.Linq.Enumerable.";
    private const int MaxDepth = 32;

    /// <summary>
    /// The most C# one definition may write where it is used. Each use writes the definition in place, so definitions
    /// that each use the last twice double the C# at every line; past this the claim is refused, not built.
    /// </summary>
    internal const int MaxDefinitionLength = 1 << 16;

    private readonly List<string> _parameters = [];
    private readonly HashSet<string> _scenario = new(StringComparer.Ordinal);
    private List<(Expr Input, BareInput Place)> _bare = [];
    private readonly HashSet<string> _expanding = new(StringComparer.Ordinal);
    private readonly ClaimScope scope;
    private readonly DocTarget target;
    private readonly IReadOnlyDictionary<string, ClaimText> definitions;
    private readonly List<(Expr Root, int Offset)> _roots = [];

    // Each piece's own text, where the claim gives one: a fractional literal is written from it, never through a double.
    private readonly Dictionary<Expr, string> _texts = new(ClaimTypes.ByReference.Instance);

    /// <summary>Each input computed at a place of a number type, which it is written in: <c>1 + 1</c> at an int adds ints.</summary>
    private readonly Dictionary<Expr, BareInput> _numbers = new(ClaimTypes.ByReference.Instance);
    private readonly ClaimTypes _types = new();
    private readonly Dictionary<Expr, int> _slots = new(ClaimTypes.ByReference.Instance);
    private readonly Dictionary<string, string> _recorded = new(StringComparer.Ordinal);
    private readonly Dictionary<Expr, string> _lifts = new(ClaimTypes.ByReference.Instance);
    private readonly Dictionary<Expr, ITypeSymbol> _typed = new(ClaimTypes.ByReference.Instance);
    private readonly Dictionary<Expr, (ITypeSymbol Type, bool Spread)> _pinned = new(ClaimTypes.ByReference.Instance);
    private readonly ClaimTyping? _typing;

    // The outcome's holes (_ where it means any value) and the calls that hold one, which match rather than compare.
    private readonly HashSet<Expr> _holes = new(ClaimTypes.ByReference.Instance);
    private readonly HashSet<Expr> _tags = new(ClaimTypes.ByReference.Instance);

    /// <summary>The claim's prose notes, as written: a definition among them, <c>(two = 2)</c>, is named when its name is used.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Whether <paramref name="note"/> is written as a definition of <paramref name="name"/>: <c>(two = 2)</c>.</summary>
    private static bool Defines(string note, string name) =>
        note.Length > name.Length + 2 && note[0] == '(' && note.Substring(1).TrimStart().StartsWith(name, StringComparison.Ordinal)
        && note.Substring(1).TrimStart().Substring(name.Length).TrimStart().StartsWith("=", StringComparison.Ordinal);

    /// <summary>
    /// What the documented member gives, which a number outcome takes when no typing does: 2.5 at a decimal property
    /// is 2.5m in every body, the first included, so it compares as a decimal.
    /// </summary>
    public Microsoft.CodeAnalysis.ITypeSymbol? Gives { get; init; }

    // The claim's own call, whose receiver alone is checked to run the documented member: a call of the name in an
    // input or the outcome is another value, whatever it runs.
    private Expr? _operation;

    /// <summary>The hole a claim's outcome writes where any value will do: <c>Fail(_)</c>.</summary>
    private const string Hole = "_";

    /// <summary>The local a generated test's stand-ins record their calls into.</summary>
    public const string Calls = "__calls";

    /// <summary>
    /// Whether <paramref name="outcome"/> is a bare <c>runs</c>, which claims only that the call completes: <c>"1" --
    /// Split() --&gt; runs</c>. A block's definition named runs is its value instead.
    /// </summary>
    public bool Completes(ClaimText outcome) => outcome.Expression is IdentifierExpr { Name: "runs" } && !definitions.ContainsKey("runs");

    /// <summary>Whether the outcome has holes, so it matches what the call gave as a pattern of any type.</summary>
    public bool Patterned => _holes.Count > 0;

    /// <summary>
    /// The stand-ins the claim checks, by the names its notes and its outcome give them (<c>(f not called)</c>,
    /// <c>f(1) runs</c>): a lambda the claim passes at a parameter of one of these names records its calls.
    /// </summary>
    public IReadOnlyCollection<string> Checked { get; set; } = [];

    /// <summary>The names of the block's definitions that did not parse, which a claim can't use.</summary>
    public IReadOnlyCollection<string> Refused { get; init; } = [];

    /// <summary>The definition whose refusal failed the claim, the innermost when one uses another; null for none.</summary>
    public string? RefusedDefinition { get; private set; }

    /// <summary>
    /// The name a stand-in the claim names records its calls under (a parameter of the documented member, or a name
    /// the claim passes for one); null when nothing records under it, so no check on it could fail.
    /// </summary>
    public string? Recorded(string name) => _recorded.TryGetValue(name, out var key) ? key : null;

    /// <summary>Whether any stand-in records its calls, so the test declares <see cref="Calls"/>.</summary>
    public bool Records => _recorded.Count > 0;

    /// <summary>
    /// Lowers claims against <paramref name="target"/>, with the block's <paramref name="definitions"/>; with a
    /// <paramref name="typing"/>, the claim's tags are typed at the member's places (<see cref="ClaimTyping"/>), and a tag
    /// at a place that stays open becomes <see cref="OpenBare"/>.
    /// </summary>
    public ClaimLowering(ClaimScope scope, DocTarget target, IReadOnlyDictionary<string, ClaimText> definitions, ClaimTyping? typing = null)
    {
        this.scope = scope;
        this.target = target;
        this.definitions = definitions;
        _typing = typing;
        _ = typing?.Definitions = definitions;
        _ = typing?.IsWide = _types.IsWide;
        foreach (var definition in definitions.Values)
        {
            Root(definition);
        }
    }

    /// <summary>
    /// Why the claim could not be lowered: a code, a message, and the offset in the block's text of the node at fault
    /// (an expression's spans count from its own piece of the claim, so its piece's offset is added).
    /// </summary>
    public (string Id, string Message, int Offset)? Failure { get; private set; }

    /// <summary>Whether a bare input (<c>None</c>, <c>[]</c>) is given the closed type of its place in the documented member.</summary>
    public bool CastsBare { get; init; }

    /// <summary>The claim's outcome, which the typing also solves the member's result from.</summary>
    public Expr? Outcome { get; init; }

    /// <summary>Whether the claim's call is the documented member's, its inputs and outcome typed against it.</summary>
    public bool Pinned { get; private set; }

    /// <summary>A piece of the claim (an input, the operation, the outcome, a definition) and its offset, typed by CEL's rules.</summary>
    private void Root((Expr Root, int Offset) piece)
    {
        _roots.Add(piece);
        _types.Infer(piece.Root);
    }

    /// <summary>A piece of the claim as written, whose literals are written from its text.</summary>
    private void Root(ClaimText piece)
    {
        _texts[piece.Expression!] = piece.Text;
        Root((piece.Expression!, piece.Span.Start));
    }

    /// <summary>The scenario names the claim's composition defines as locals: <c>_orders</c>.</summary>
    public void Scenario(IEnumerable<string> names) => _scenario.UnionWith(names);

    /// <summary>What the claim says the call gives, which is compared as any value: see <see cref="Untyped(Expr)"/>.</summary>
    public string? Expected(ClaimText text)
    {
        // A bare hole claims nothing of the value; a claim that the call only completes says runs.
        if (text.Expression is IdentifierExpr { Name: Hole } bare)
        {
            Root((bare, text.Span.Start));
            return Fail(ClaimDiagnostics.NotRunYet, "'--> _' says nothing about what the call gives; write --> runs to claim only that it completes", bare);
        }

        _ = Holes(text.Expression!);

        // A number outcome takes the type of what the member gives, so it compares as one: 2.5 at a decimal property or
        // operator is 2.5m, its own digits, never through a double, and 2.5f at a float; a conversion's whole number is
        // cast to its result, which is exact.
        _texts[text.Expression!] = text.Text;
        var value = Untyped(text.Expression!, text.Span.Start);
        if (text.Expression is not ConstantExpr { Value: IntValue or UintValue or DoubleValue } constant
            || (_typing?.Result ?? Gives) is not { SpecialType: >= Microsoft.CodeAnalysis.SpecialType.System_SByte and <= Microsoft.CodeAnalysis.SpecialType.System_Double } result)
        {
            return value;
        }

        return (constant.Value, result.SpecialType) switch
        {
            (DoubleValue, Microsoft.CodeAnalysis.SpecialType.System_Decimal) => Suffixed(value!, "m"),
            (DoubleValue, Microsoft.CodeAnalysis.SpecialType.System_Single) => Suffixed(value!, "f"),
            _ when target.IsConversion => $"(({ClaimScope.Display(result)})({value}))",
            _ => value,
        };
    }

    /// <summary>
    /// The expression as C#, where nothing gives it a type: an empty list has no type for C# to give it there, so it
    /// is written as an empty array of object, which the equality contract compares item by item. The expression's
    /// spans count from <paramref name="offset"/>.
    /// </summary>
    public string? Untyped(Expr expression, int offset)
    {
        Root((expression, offset));
        return Untyped(expression);
    }

    /// <summary>
    /// Finds the holes in an outcome where one may stand, a list's item, a map's value or a call's argument, and the
    /// calls that hold one, nested at any depth: <c>Ok([_, Some(_)])</c>. Whether <paramref name="expression"/> holds one.
    /// </summary>
    private bool Holes(Expr expression)
    {
        IEnumerable<Expr> places = expression switch
        {
            ListExpr list => list.Elements,
            MapExpr map => map.Entries.Select(entry => entry.Value),
            CallExpr { Target: null } call when SyntaxFacts.IsValidIdentifier(call.Function) => call.Arguments,
            _ => [],
        };
        var holds = false;
        foreach (var place in places)
        {
            holds |= place is IdentifierExpr { Name: Hole } ? _holes.Add(place) : Holes(place);
        }

        if (holds && expression is CallExpr tag)
        {
            _ = _tags.Add(tag);
        }

        return holds;
    }

    /// <summary>
    /// A call with holes, as the pattern it is (<c>Fail(_)</c>): it matches a value projected as the tagged tuple
    /// <c>("Fail", x)</c>, or, when every argument is a hole, any value of the function's one result type. Holes and
    /// values together need the tuple, so a result type with no projection refuses them.
    /// </summary>
    private string? Tag(CallExpr call)
    {
        var name = call.Function;
        var found = scope.Find(name).Where(r => r.IsMethod).ToList();
        if (found.Count > 1)
        {
            return Registered(name, call, call);
        }

        var returns = found.Count == 1 ? found[0].Returns : TypeNamed(name) ?? "";
        if (found.Count == 0 && returns.Length == 0 && name != target.Name)
        {
            return Unknown(name, call);
        }

        if (call.Names.Count > 0)
        {
            return Fail(ClaimDiagnostics.NotRunYet, $"'{name}(…)' with holes takes its arguments in order; write them without names", call);
        }

        var holesOnly = call.Arguments.All(_holes.Contains);
        if (!holesOnly && returns.Length > 0 && !scope.Projections.Any(projection => projection.Type == returns))
        {
            return Fail(
                ClaimDiagnostics.NotRunYet,
                $"'{name}(…)' with holes and values matches a value projected as (\"{name}\", …), and {Short(returns)} has no projection; write every argument as _, or project {Short(returns)} as a tagged tuple",
                call);
        }

        var arguments = new List<string>();
        foreach (var argument in call.Arguments)
        {
            if (Lower(argument) is not { } lowered)
            {
                return null;
            }

            arguments.Add(lowered);
        }

        var isResult = holesOnly && returns.Length > 0 ? $"static a => a is {returns}" : "null";
        return $"{Testing}ClaimPattern.Tag(\"{name}\", {isResult}, {string.Join(", ", arguments)})";
    }

    /// <summary>Whether <paramref name="owner"/>.<paramref name="function"/> names the documented static method or constructor.</summary>
    private bool Documented(Expr owner, string function)
    {
        if (function != target.Name)
        {
            return false;
        }

        if (target.Kind == DocClaims.DocMemberKind.Constructor)
        {
            return Parts(owner) is { } parts && FullType([.. parts, function]) == target.Type;
        }

        return target.Kind == DocClaims.DocMemberKind.Method && target.IsStatic
            && ((owner is IdentifierExpr named && named.Name == target.TypeName) || (Parts(owner) is { } typed && FullType(typed) == target.Type));
    }

    /// <summary>The type all of a dotted name's parts name, when one assembly defines it; null otherwise.</summary>
    private string? FullType(List<string> parts) =>
        scope.Qualified(parts) is { } found && found.Taken == parts.Count && found.Assemblies.Count == 1 ? found.Type : null;

    /// <summary>
    /// The parts of a chain of plain names (<c>NodaTime.Text.LocalDatePattern</c>) whose first part nothing in the claim's
    /// scope names: no lambda parameter, definition, registered function or type the claim names bare. Null otherwise.
    /// </summary>
    private List<string>? Parts(Expr expression)
    {
        var parts = new List<string>();
        var part = expression;
        while (part is SelectExpr select && !select.IsTest && SyntaxFacts.IsValidIdentifier(select.Field))
        {
            parts.Add(select.Field);
            part = select.Operand;
        }

        if (part is not IdentifierExpr root || _parameters.Contains(root.Name) || _scenario.Contains(root.Name) || definitions.ContainsKey(root.Name)
            || scope.Find(root.Name).Count > 0 || TypeNamed(root.Name) is not null)
        {
            return null;
        }

        parts.Add(root.Name);
        parts.Reverse();
        return parts;
    }

    /// <summary>
    /// A dotted name whose leading parts name a public type (<c>NodaTime.Duration.Zero</c>, <c>NodaTime.LocalDate(2010, 6,
    /// 19)</c>, <c>NodaTime.LocalDate.Add(a, b)</c>), written through that type; false when it names none, so it lowers as
    /// a selection or a call on a value. The longest prefix that names a type wins, as CEL's selections resolve.
    /// </summary>
    private bool Qualified(Expr expression, out string? text)
    {
        text = null;
        var call = expression as CallExpr;
        var parts = Parts(call?.Target ?? expression);
        if (parts is null)
        {
            return false;
        }

        if (call is not null)
        {
            parts.Add(call.Function);
        }

        var found = scope.Qualified(parts);
        if (found is null && scope.Namespace(parts) is var space && space > 0)
        {
            // A namespace, or one written with a name it holds no type of, says so, not that its first part is unknown.
            var named = string.Join(".", parts.Take(space));
            text = Fail(
                ClaimDiagnostics.UnknownName,
                space == parts.Count
                    ? $"'{named}' is a namespace, not a value; write a type of it, such as {named}.Name"
                    : $"'{named}.{parts[space]}' is not a public type of the namespace {named}",
                expression);
            return true;
        }

        // A name that is all type is a value only when it is constructed.
        if (found is null || (call is null && found.Taken == parts.Count))
        {
            return false;
        }

        if (found.Assemblies.Count > 1)
        {
            text = Fail(
                ClaimDiagnostics.Ambiguous,
                $"'{string.Join(".", parts.Take(found.Taken))}' is defined by {string.Join(" and ", found.Assemblies)}; reference only one of them",
                expression);
            return true;
        }

        var members = string.Concat(parts.Skip(found.Taken).Select(part => "." + Escape(part)));
        if (call is null)
        {
            text = found.Type + members;
            return true;
        }

        // The documented constructor or member, written qualified, takes its arguments at its parameters.
        var constructs = found.Taken == parts.Count;
        var member = constructs ? target.Type : found.Taken == parts.Count - 1 ? $"{found.Type}.{call.Function}" : "";
        if (member == (target.Kind == DocClaims.DocMemberKind.Constructor ? target.Type : $"{target.Type}.{target.Name}"))
        {
            Mark(call);
        }

        var arguments = Arguments(call);
        text = arguments is null ? null : constructs ? $"new {found.Type}({arguments})" : $"{found.Type}{members}({arguments})";
        return true;
    }

    private string? Untyped(Expr expression) =>
        expression is ListExpr list && list.Elements.Count == 0 ? "global::System.Array.Empty<object>()" : Lower(expression);

    /// <summary>The operation called with the claim's inputs: the documented member, or a call on the first input.</summary>
    public string? Call(IReadOnlyList<ClaimInput> inputs, ClaimText operationText)
    {
        foreach (var input in inputs)
        {
            Root(input.Value);
        }

        Root(operationText);
        var operation = _operation = operationText.Expression!;
        // The documented static method or constructor called through its own type (Span.FromDays(2), or qualified,
        // Lib.Time.Span.FromDays(2)) is the documented call, pinned as FromDays(2) is: as written, C# could bind another overload.
        if (operation is CallExpr qualified && qualified.Target is { } owner && Documented(owner, qualified.Function))
        {
            operation = new CallExpr(null, qualified.Function, qualified.Arguments, qualified.Span, qualified.Names);
            Root((operation, operationText.Span.Start));
        }

        // The documented static method written as the claim's own call, `Fail("no") --> …`, takes its arguments as
        // inputs, so they are typed and the call pinned like any other.
        var documented = operation is CallExpr { Target: null } own && own.Function == target.Name && target.IsStatic && target.Kind == DocClaims.DocMemberKind.Method;
        if (inputs.Count == 0 && !documented)
        {
            return target.IsConversion && _typing is { } typing ? Converted(operation, typing.Result!, typing) : Lower(operation);
        }

        var (name, arguments, names) = operation switch
        {
            CallExpr { Target: null } call when SyntaxFacts.IsValidIdentifier(call.Function) => (call.Function, call.Arguments, call.Names),
            IdentifierExpr identifier => (identifier.Name, (IReadOnlyList<Expr>)[], (IReadOnlyList<string>)[]),
            _ => (null, [], []),
        };
        if (name is null)
        {
            return Fail(ClaimDiagnostics.NotRunYet, $"'{operation}' after inputs is not a call; write the member the claim documents, such as {target.Name}(…)", operation);
        }

        var positional = inputs.Where(input => input.Name is null).Select(input => input.Value.Expression!).ToList();
        var named = inputs.Where(input => input.Name is not null).Select(input => (input.Name!.Text, Value: input.Value.Expression!)).ToList();
        var callNamed = names.Count == 0 ? [] : arguments.Skip(arguments.Count - names.Count).Select((a, i) => (names[i], a)).ToList();
        var callPositional = arguments.Take(arguments.Count - names.Count).ToList();

        if (name == target.Name && target.IsStatic && target.Kind == DocClaims.DocMemberKind.Method)
        {
            // A static or extension method takes the inputs, then the call's own arguments, in parameter order.
            var slots = Slots(positional.Concat(callPositional).ToList(), named.Concat(callNamed).ToList());
            return slots is null ? null : $"{target.Type}.{name}{_typing?.Arguments}({slots})";
        }

        // An instance member, or another call: the first input is the receiver, the rest lead the arguments.
        if (positional.Count == 0)
        {
            return Fail(ClaimDiagnostics.NotRunYet, $"'{name}' has only named inputs; give the value it is called on first", operation);
        }

        if (name == target.Name)
        {
            Place(positional);
            Number(positional.Concat(callPositional).ToList());
            Mark(positional.Skip(1).Concat(callPositional).ToList(), named.Concat(callNamed));
            Type(positional.Concat(callPositional).ToList());
        }

        var receiver = Lower(positional[0]);
        var rest = Arguments(positional.Skip(1).Concat(callPositional).ToList(), named.Concat(callNamed).ToList());
        if (receiver is null || rest is null)
        {
            return null;
        }

        // A name without parentheses is a property: `Some(1) -- IsSome --> true`.
        return operation is IdentifierExpr
            ? $"{Dispatches(receiver, name, operation)}.{Escape(name)}"
            : $"{Dispatches(receiver, name, operation)}.{Escape(name)}{(name == target.Name ? _typing?.Arguments : null)}({rest})";
    }

    /// <summary>
    /// A conversion operator's operand, typed as its parameter and cast to what it gives, so C# applies the operator the
    /// claim documents and no other conversion; left as written while the operator's type is open.
    /// </summary>
    private string? Converted(Expr operand, ITypeSymbol result, ClaimTyping typing)
    {
        // The typed lowering runs only once the claim lowered as written, so its operand lowers.
        Type([operand]);
        var value = Lower(operand)!;
        return typing.Closed(result) is { } closed ? $"(({ClaimScope.Display(closed)})({value}))" : value;
    }

    /// <summary>
    /// The first bare input (a registered tag such as <c>None</c>, or <c>[]</c>) whose place in the documented member has a
    /// type argument the claim never fixes: what a PM0527 names when C# can't infer the call.
    /// </summary>
    public Expr? OpenBare { get; private set; }

    /// <summary>
    /// Gives each bare input the closed type of its place in the documented member, in order: C# infers no type
    /// argument through a tag's conversion, nor from <c>[]</c>. A bare input in an open place is kept as
    /// <see cref="OpenBare"/>.
    /// </summary>
    private void Place(List<Expr> inputs)
    {
        Number(inputs);
        for (var index = 0; index < inputs.Count && index < target.Places.Count; index++)
        {
            if (index < target.Lifts.Count && target.Lifts[index] is { } lift)
            {
                _lifts[inputs[index]] = lift;
            }

            var bare = IsBare(inputs[index]);
            if (bare && target.Places[index] is { } place)
            {
                if (CastsBare)
                {
                    _bare.Add((inputs[index], place));
                }
            }
            else if (bare)
            {
                OpenBare ??= inputs[index];
            }
        }
    }

    /// <summary>
    /// Solves the documented member's type parameters from the inputs in place order and the outcome, then types each
    /// tag whose place they close; the first tag whose place stays open is <see cref="OpenBare"/>.
    /// </summary>
    private void Type(List<Expr> inputs)
    {
        if (_typing is not { } typing)
        {
            return;
        }

        OpenBare = null;
        Pinned = true;

        var placed = inputs.Select((input, i) => (Place: typing.Place(i, inputs.Count, input), Input: input))
            .Where(pair => pair.Place is not null)
            .Select(pair => (Place: pair.Place!, pair.Input))
            .ToList();
        foreach (var (place, input) in placed)
        {
            typing.Solve(place, input);
        }

        if (Outcome is { } outcome && typing.Result is { } result)
        {
            typing.Solve(result, outcome);
            Register(result, outcome);
        }

        foreach (var (place, input) in placed)
        {
            Register(place, input);
        }

        // An argument of a member that has overloads is written as its place's closed type, so C# binds the member the
        // claim documents and no overload that fits the value as written better: a lambda, a list or null. The
        // receiver is the call's own; an argument given as a completed task is typed inside it.
        if (!typing.Overloaded || typing.Vague)
        {
            return;
        }

        foreach (var (place, input) in placed.Skip(target.IsStatic ? 0 : 1))
        {
            if (_lifts.ContainsKey(input) || IsTag(input) || typing.Closed(place) is not { } closed)
            {
                continue;
            }

            // Only a value that converts implicitly is cast: a cast would make `1.5` an int where C# refuses it. A list
            // is written as a collection expression, which converts to any collection place.
            var own = typing.TypeOf(input);
            var fits = own is not null && (typing.Fits(closed, own) || ClaimTyping.Holds(closed, input));
            if (fits || own is null || input is ListExpr)
            {
                _pinned[input] = (closed, Spread: !fits && input is ListExpr);
            }
        }
    }

    /// <summary>Marks each tag in <paramref name="expression"/> to be written as its place's solved type.</summary>
    private void Register(ITypeSymbol place, Expr expression)
    {
        var typing = _typing!;
        var at = ClaimTyping.Awaited(place) ?? place;
        var closed = typing.Closed(at);
        switch (expression)
        {
            case ListExpr { Elements.Count: > 0 } list when typing.Element(at) is { } element:
                foreach (var item in list.Elements)
                {
                    Register(element, item);
                }

                if (closed is not null && list.Elements.Any(IsTag))
                {
                    _typed[list] = closed;
                }

                break;
            case LambdaExpr lambda when ClaimTyping.Returned(at) is { } returned:
                Register(returned, lambda.Body);
                break;
            case var tag when IsTag(tag):
                var own = typing.TypeOf(tag);
                if (closed is null)
                {
                    // Every input and the outcome are solved already, so a tag whose own type fitted would have closed it.
                    OpenBare ??= tag;
                }
                // C# can bind a registered call to another overload than the one that gives its place's type (it
                // prefers a non-generic method), so a call is always written with the type arguments that give it.
                else if (own is null || (tag is CallExpr call && typing.HasGeneric(call.Function)) || !SymbolEqualityComparer.Default.Equals(own, closed))
                {
                    _typed[tag] = closed;
                }

                break;
        }
    }

    /// <summary>
    /// Whether C# may not type the expression where it stands: <c>[]</c>, or a registered value or call (a tag), which
    /// C# binds without its place.
    /// </summary>
    private bool IsTag(Expr expression) => expression switch
    {
        ListExpr list => list.Elements.Count == 0,
        IdentifierExpr identifier => Registers(identifier.Name),
        CallExpr { Target: null } call => Registers(call.Function),
        _ => false,
    };

    private bool Registers(string name) =>
        !_scenario.Contains(name) && !definitions.ContainsKey(name) && scope.Find(name).Count == 1;

    /// <summary>
    /// A tag written as <paramref name="type"/>: a list as an array of its element type, a registered call with the
    /// type arguments that make it give the type, anything else cast to it.
    /// </summary>
    private string? Typed(Expr expression, ITypeSymbol type)
    {
        _bare = [.. _bare.Where(entry => !ReferenceEquals(entry.Input, expression))];
        // The claim lowered once already without the typing, so each piece of it lowers again.
        if (expression is ListExpr { Elements.Count: > 0 } list && _typing!.Element(type) is { } element)
        {
            return $"new {ClaimScope.Display(element)}[] {{ {string.Join(", ", list.Elements.Select(item => Lower(item)!))} }}";
        }

        if (expression is CallExpr call && (_typing!.Bound(call.Function, call.Arguments, type) ?? _typing.Bound(call.Function, call.Arguments, type, loose: true)) is { IsGenericMethod: true } method)
        {
            // A tag the call takes is written as the type the chosen method takes there: Some(Fail("no")) as an
            // Option<Result<int, string>> takes a Result<int, string>.
            for (var i = 0; i < call.Arguments.Count && i < method.Parameters.Length; i++)
            {
                if (IsTag(call.Arguments[i]) && !SymbolEqualityComparer.Default.Equals(_typing.TypeOf(call.Arguments[i]), method.Parameters[i].Type))
                {
                    _typed[call.Arguments[i]] = method.Parameters[i].Type;
                }
            }

            return $"{ClaimScope.Display(method.ContainingType)}.{Escape(call.Function)}<{string.Join(", ", method.TypeArguments.Select(ClaimScope.Display))}>({Arguments(call)!})";
        }

        // A registered method written without parentheses, such as Ok, is a call with no arguments.
        if (expression is IdentifierExpr identifier && _typing!.Bound(identifier.Name, [], type) is { IsGenericMethod: true } named)
        {
            return $"{ClaimScope.Display(named.ContainingType)}.{Escape(identifier.Name)}<{string.Join(", ", named.TypeArguments.Select(ClaimScope.Display))}>()";
        }

        // A value of a type of its own that doesn't convert is left to C#, whose error names it.
        var own = _typing!.TypeOf(expression);
        var value = Lower(expression)!;
        return own is null || _typing.Fits(type, own) ? $"(({ClaimScope.Display(type)})({value}))" : value;
    }

    /// <summary>
    /// Marks each argument of the documented member computed at a place of a number type (the receiver first for an
    /// instance member), to be written in it: the claim's inputs and the call's own arguments alike.
    /// </summary>
    private void Number(List<Expr> arguments)
    {
        for (var index = 0; index < arguments.Count && index < target.Places.Count; index++)
        {
            if (target.Places[index] is { } numbered && numbered.Number.Length > 0 && Computed(arguments[index], numbered.Many))
            {
                _numbers[arguments[index]] = numbered;
            }
        }
    }

    /// <summary>
    /// Whether the input is computed in a type CEL chooses (its ints 64-bit) where the place takes a .NET number: arithmetic
    /// or a choice at one number, a list or a map or filter at many.
    /// </summary>
    private bool Computed(Expr input, bool many) => many
        ? input is ListExpr { Elements.Count: > 0 } || input is ComprehensionExpr { Macro.Function: "map" or "filter" }
        : input is CallExpr { Function: Operators.Conditional } || (input is CallExpr call && Numeric(call) && Arithmetic(call.Function) is not null);

    /// <summary>The C# operator of CEL arithmetic; null for any other function. Only numbers reach it at a number place.</summary>
    private static string? Arithmetic(string function) => function switch
    {
        Operators.Add => "+",
        Operators.Subtract => "-",
        Operators.Multiply => "*",
        Operators.Divide => "/",
        Operators.Remainder => "%",
        Operators.Negate => "-",
        _ => null,
    };

    /// <summary>
    /// The input written in the place's number type <paramref name="number"/>, as the host would write it: its literals
    /// with the type's suffix (<c>0.1m</c>), its arithmetic in the type (checked, as the test is, so an overflow is the
    /// host's), a list as an array of it, a map or filter giving one; anything else as it lowers.
    /// </summary>
    private string? Numbered(Expr expression, string number, bool many)
    {
        switch (expression)
        {
            case ListExpr { Elements.Count: > 0 } list when many:
                var items = list.Elements.Select(item => Numbered(item, number, many: false)).ToList();
                return items.Any(item => item is null) ? null : $"new {number}[] {{ {string.Join(", ", items)} }}";
            case ComprehensionExpr { Macro: var macro } when many && macro.Function is "map" or "filter":
                return Mapped(macro, number);
            case ConstantExpr { Value: IntValue } constant when !many:
                return Suffixed(Constant(constant.Value), number switch
                {
                    "long" => "L",
                    "ulong" => "UL",
                    "uint" => "U",
                    "decimal" => "m",
                    "float" => "f",
                    "double" => "d",
                    _ => "",
                });
            case ConstantExpr { Value: DoubleValue fraction } constant when !many:
                var written = Fractional(constant, fraction.Number);
                return number switch
                {
                    "decimal" => Suffixed(written, "m"),
                    "float" => Suffixed(written, "f"),
                    _ => written,
                };
            case CallExpr { Function: Operators.Conditional } choice when !many:
                return Lower(choice.Arguments[0]) is { } condition && Numbered(choice.Arguments[1], number, many) is { } whenTrue
                    && Numbered(choice.Arguments[2], number, many) is { } whenFalse
                    ? $"({condition} ? {whenTrue} : {whenFalse})"
                    : null;
            case CallExpr call when !many && Arithmetic(call.Function) is { } op:
                var operands = call.Arguments.Select(operand => Numbered(operand, number, many)).ToList();
                if (operands.Any(operand => operand is null))
                {
                    return null;
                }

                var value = operands.Count == 1 ? $"({op}{operands[0]})" : $"({operands[0]} {op} {operands[1]})";
                // C# computes a short or a byte as an int, so the result is cast back, checked as the test is.
                return number is "sbyte" or "byte" or "short" or "ushort" ? $"(({number}){value})" : value;
            default:
                return Lower(expression);
        }
    }

    /// <summary>A map or filter at many numbers: a filter's list and a map's result in the number type, as an array.</summary>
    private string? Mapped(CallExpr macro, string number)
    {
        var variable = (IdentifierExpr)macro.Arguments[0];
        var filter = macro.Function == "filter";
        // A filter keeps its list's items, so they are the place's numbers; a map's are too when they're int literals,
        // which CEL would make 64-bit: [1, 2].map(x, x * 10) at an int[] maps ints.
        var numbered = filter || macro.Target is ListExpr { Elements.Count: > 0 } literal && literal.Elements.All(item => item is ConstantExpr { Value: IntValue });
        var items = numbered ? Numbered(macro.Target!, number, many: true) : Lower(macro.Target!);
        _parameters.Add(variable.Name);
        var kept = filter || macro.Arguments.Count == 3 ? Lower(macro.Arguments[1]) : "";
        var result = filter ? "" : Numbered(macro.Arguments[macro.Arguments.Count - 1], number, many: false);
        _parameters.RemoveAt(_parameters.Count - 1);
        if (items is null || kept is null || result is null)
        {
            return null;
        }

        var v = Escape(variable.Name);
        var source = kept.Length == 0 ? items : $"{Linq}Where({items}, {v} => {kept})";
        return filter ? $"{Linq}ToArray({source})" : $"{Linq}ToArray({Linq}Select({source}, {v} => {result}))";
    }

    /// <summary>Whether the input has no type of its own: <c>[]</c>, or a name that isn't a scenario name or a definition.</summary>
    private bool IsBare(Expr input) => input switch
    {
        ListExpr list => list.Elements.Count == 0,
        IdentifierExpr identifier => !_scenario.Contains(identifier.Name)
            && !definitions.ContainsKey(identifier.Name),
        _ => false,
    };

    /// <summary>The expression as C#, or null with <see cref="Failure"/> set.</summary>
    private string? Lower(Expr expression)
    {
        if (_types.Refusal(expression) is { } refusal)
        {
            // CEL refuses the piece, as the Checker says, at the operator it names.
            return Fail(refusal.Code, refusal.Message, expression, refusal.Span.Start);
        }

        // An input at a place that takes a task of a value is given as a completed one: claims never say async.
        if (_lifts.TryGetValue(expression, out var lift))
        {
            _ = _lifts.Remove(expression);
            return Lower(expression) is { } value ? $"{lift}({value})" : null;
        }

        if (_pinned.TryGetValue(expression, out var pinned))
        {
            // A list whose array doesn't convert to its place is spread into a collection expression, which does. Only
            // the typed lowering pins, once the claim lowered as written, so the value lowers.
            _ = _pinned.Remove(expression);
            var value = Lower(expression)!;
            return $"(({ClaimScope.Display(pinned.Type)})({(pinned.Spread ? $"[.. {value}]" : value)}))";
        }

        if (_typed.TryGetValue(expression, out var typed))
        {
            _ = _typed.Remove(expression);
            return Typed(expression, typed);
        }

        if (_numbers.TryGetValue(expression, out var numbered))
        {
            _ = _numbers.Remove(expression);
            return Numbered(expression, numbered.Number, numbered.Many);
        }

        var bare = _bare.FirstOrDefault(entry => ReferenceEquals(entry.Input, expression));
        if (bare.Place is { } place)
        {
            _ = _bare.Remove(bare);

            // The claim lowered once already without the cast, so the bare input itself lowers. The parentheses make
            // (T)([]) a cast of a collection expression, where (T)[] would index.
            return $"(({place.Cast})({Lower(expression)}))";
        }

        if (_parameters.Count + _expanding.Count > MaxDepth)
        {
            return Fail(ClaimDiagnostics.NotRunYet, "the claim nests definitions too deeply to write as C#", expression);
        }

        if (_slots.TryGetValue(expression, out var at) && at < target.Delegates.Count && target.Delegates[at] is { } slot
            && StandIn(expression, target.Parameters[at], slot, out var recording))
        {
            return recording;
        }

        if (expression is SelectExpr or CallExpr { Target: not null } && Qualified(expression, out var qualified))
        {
            return qualified;
        }

        return expression switch
        {
            ConstantExpr { Value: IntValue number } constant when _types.IsWide(constant) => Wide(number.Number),
            CallExpr when _types.Sum(expression) is { } sum => _types.IsWide(expression) ? Wide(sum) : Constant(Value.Of(sum)),
            ConstantExpr { Value: DoubleValue number } constant => Fractional(constant, number.Number),
            ConstantExpr constant => Constant(constant.Value),
            IdentifierExpr identifier => Identifier(identifier),
            SelectExpr { IsTest: true } select => Fail(ClaimDiagnostics.NotRunYet, $"has({select.Operand}.{select.Field}) is not run as a test yet", select),
            SelectExpr select when !SyntaxFacts.IsValidIdentifier(select.Field) => Quoted(select),
            SelectExpr select => Lower(select.Operand) is { } operand ? $"{Dispatches(operand, select.Field, select)}.{Escape(select.Field)}" : null,
            CallExpr { Function: Operators.OptionalSelect } select => Optional(select, "optional selection", "select the field plainly where it is always there"),
            CallExpr { Function: Operators.OptionalIndex } index => Optional(index, "optional index", "index it plainly where the item is always there"),
            CallExpr { Target: IdentifierExpr { Name: "optional" }, Function: "of" or "none" or "ofNonZeroValue" } call => Optional(call, "optional", "write the value itself"),
            CallExpr call => Call(call),
            ListExpr list when Enumerable.Range(0, list.Elements.Count).Any(list.IsOptional) => Optional(list, "optional element", "write each element plainly"),
            MapExpr map when map.Entries.Any(entry => entry.IsOptional) => Optional(map, "optional entry", "write each entry plainly"),
            ListExpr list => List(list),
            MapExpr map => Map(map),
            ComprehensionExpr comprehension => Macro(comprehension.Macro),
            _ => Lambda((LambdaExpr)expression),
        };
    }

    private string? Fail(string id, string message, Expr node) => Fail(id, message, node, node.Span.Start);

    /// <summary>
    /// CEL's optionals (<c>m.?a</c>, <c>m[?k]</c>, <c>optional.of(1)</c>, <c>[?x]</c>, <c>{?k: v}</c>), which have no .NET
    /// value for a claim to give or compare, are PM0522 with the plain form to write instead.
    /// </summary>
    private string? Optional(Expr node, string form, string instead) =>
        Fail(ClaimDiagnostics.NotRunYet, $"'{node}' is CEL's {form}, which is not run as a test yet; {instead}", node);

    /// <summary>
    /// A backtick-quoted field, <c>x.`a-b`</c>, names a map key, not a C# member: written as C# member access its text
    /// would be code (<c>x.`a - b`</c> as <c>x.a - b</c>), so it is refused.
    /// </summary>
    private string? Quoted(SelectExpr select) =>
        Fail(ClaimDiagnostics.NotRunYet, $"'`{select.Field}`' is a quoted field, which has no C# member to read; write a plain name", select);

    /// <summary>
    /// The exception type a <c>throws</c> outcome names, as C#: a name or a dotted name, each part a C# identifier, and
    /// never the claim's text itself, which could carry anything into <c>typeof(…)</c>.
    /// </summary>
    public string? ExceptionType(ClaimText text)
    {
        Root((text.Expression!, text.Span.Start));
        return TypeName(text.Expression!) ?? Fail(
            ClaimDiagnostics.NotRunYet,
            $"'{text.Text}' after throws is not a type name; write one such as throws ArgumentException",
            text.Expression!);
    }

    // A bare exception type the claim's scope names (imported, registered or the declaring type) is written as that type.
    private string? TypeName(Expr expression) => expression switch
    {
        IdentifierExpr identifier => TypeNamed(identifier.Name) ?? Escape(identifier.Name),
        SelectExpr { IsTest: false } select when SyntaxFacts.IsValidIdentifier(select.Field) && TypeName(select.Operand) is { } qualifier
            => $"{qualifier}.{Escape(select.Field)}",
        _ => null,
    };

    /// <summary>Fails at <paramref name="start"/>, an offset in the piece of the claim that holds <paramref name="node"/>.</summary>
    private string? Fail(string id, string message, Expr node, int start)
    {
        // A node's span counts from the start of its own piece of the claim (an input, the operation, the outcome or a
        // definition), so the piece that holds it gives the offset.
        Failure ??= (id, message, _roots.First(root => Holds(root.Root, node)).Offset + start);
        return null;
    }

    private static bool Holds(Expr tree, Expr node) => ReferenceEquals(tree, node) || tree switch
    {
        SelectExpr select => Holds(select.Operand, node),
        CallExpr call => (call.Target is { } receiver && Holds(receiver, node)) || call.Arguments.Any(argument => Holds(argument, node)),
        ListExpr list => list.Elements.Any(element => Holds(element, node)),
        MapExpr map => map.Entries.Any(entry => Holds(entry.Key, node) || Holds(entry.Value, node)),
        ComprehensionExpr comprehension => Holds(comprehension.Macro, node),
        LambdaExpr lambda => Holds(lambda.Body, node),
        _ => false,
    };

    private string? Identifier(IdentifierExpr identifier)
    {
        var name = identifier.Name;
        if (_parameters.Contains(name) || _scenario.Contains(name))
        {
            return Escape(name);
        }

        if (name == Hole)
        {
            return _holes.Contains(identifier)
                ? $"((object){Testing}ClaimPattern.Any)"
                : Fail(ClaimDiagnostics.NotRunYet, "'_' matches any value only in an outcome, as a list's item, a map's value or a call's argument, such as Fail(_)", identifier);
        }

        if (definitions.TryGetValue(name, out var definition))
        {
            if (!_expanding.Add(name))
            {
                return Fail(ClaimDiagnostics.NotRunYet, $"'{name}' is defined in terms of itself", identifier);
            }

            // Lowering stops at its first failure, so a definition that gives nothing failed itself, or through one it uses,
            // which is named first.
            var lowered = Lower(definition.Expression!);
            _ = _expanding.Remove(name);
            if (lowered is null)
            {
                RefusedDefinition ??= name;
            }

            return lowered is null ? null
                : lowered.Length > MaxDefinitionLength ? Fail(
                    ClaimDiagnostics.NotRunYet,
                    $"'{name}' writes more than {MaxDefinitionLength} characters of C# where it is used; use each definition fewer times",
                    identifier)
                : $"({lowered})";
        }

        return Registered(name, identifier, call: null) is { } found
            ? found
            : Failure is not null ? null
            : TypeNamed(name) ?? Unknown(name, identifier);
    }

    private string? Call(CallExpr call)
    {
        if (call.Target is { } receiverExpr)
        {
            var receiver = Lower(receiverExpr);
            var arguments = Arguments(call);
            if (receiver is null || arguments is null)
            {
                return null;
            }

            return call.Function switch
            {
                "size" when call.Names.Count == 0 && _types.IsWide(call) => $"((long){Testing}Cel.Size({receiver}))",
                "contains" or "startsWith" or "endsWith" or "size" when call.Names.Count == 0
                    => $"{Testing}Cel.{char.ToUpperInvariant(call.Function[0])}{call.Function.Substring(1)}({receiver}{(arguments.Length > 0 ? ", " + arguments : "")})",
                _ => $"{Dispatches(receiver, call.Function, call)}.{Escape(call.Function)}({arguments})",
            };
        }

        return call.Function switch
        {
            Operators.Add when call.Arguments.Any(IsList) || Is(call, TypeKind.List) => Helper("Cel.Concat", call),
            Operators.Add when call.Arguments.Any(IsString) || Is(call, TypeKind.String) => Helper("Cel.Concat", call),
            // CEL arithmetic through the checked Cel helpers, its int literals 64-bit (see ClaimTypes.IsWide): overflow
            // and division by zero throw at run time, where C# would refuse a constant one or wrap.
            Operators.Add when Numeric(call) => Helper("Cel.Add", call),
            Operators.Subtract when Numeric(call) => Helper("Cel.Subtract", call),
            Operators.Multiply when Numeric(call) => Helper("Cel.Multiply", call),
            Operators.Divide when Numeric(call) => Helper("Cel.Divide", call),
            Operators.Remainder when Numeric(call) => Helper("Cel.Remainder", call),
            Operators.Negate when Numeric(call) => Helper("Cel.Negate", call),
            Operators.Add => Binary(call, "+"),
            Operators.Subtract => Binary(call, "-"),
            Operators.Multiply => Binary(call, "*"),
            Operators.Divide => Binary(call, "/"),
            Operators.Remainder => Binary(call, "%"),
            Operators.Less => Relation(call, "<"),
            Operators.LessOrEqual => Relation(call, "<="),
            Operators.Greater => Relation(call, ">"),
            Operators.GreaterOrEqual => Relation(call, ">="),
            Operators.And => Logic("Cel.And", call),
            Operators.Or => Logic("Cel.Or", call),
            Operators.Negate => Lower(call.Arguments[0]) is { } negated ? $"(-{negated})" : null,
            Operators.Not => Lower(call.Arguments[0]) is { } not ? $"(!{not})" : null,
            // A claim on a type's == or != runs that operator; any other compares as CEL does, structurally.
            Operators.Equal when target.Name == "op_Equality" => Binary(call, "=="),
            Operators.NotEqual when target.Name == "op_Inequality" => Binary(call, "!="),
            Operators.Equal => Helper("ClaimEquality.Equal", call),
            Operators.NotEqual => Helper("ClaimEquality.Equal", call) is { } equal ? $"(!{equal})" : null,
            Operators.In => Helper("Cel.In", call),
            Operators.Conditional => Conditional(call),
            Operators.Index => Lower(call.Arguments[0]) is { } indexed && Lower(call.Arguments[1]) is { } index ? $"{Receiver(indexed)}[{index}]" : null,
            "size" when call.Arguments.Count == 1 && call.Names.Count == 0 => Helper("Cel.Size", call) is not { } size ? null : _types.IsWide(call) ? $"((long){size})" : size,
            _ => Function(call),
        };
    }

    private string? Function(CallExpr call)
    {
        var name = call.Function;
        if (_parameters.Contains(name))
        {
            return Arguments(call) is { } invoked ? $"{Escape(name)}({invoked})" : null;
        }

        if (definitions.ContainsKey(name))
        {
            return Fail(ClaimDiagnostics.NotRunYet, $"'{name}' is a definition; call it as part of the member's call, such as Map({name})", call);
        }

        if (_tags.Contains(call))
        {
            return Tag(call);
        }

        if (name == target.Name)
        {
            Mark(call);
        }

        if (name == target.Name && target.Kind is DocClaims.DocMemberKind.Constructor)
        {
            return Arguments(call) is { } arguments ? $"new {target.Type}({arguments})" : null;
        }

        if (name == target.Name && target.Kind is DocClaims.DocMemberKind.Method && target.IsStatic)
        {
            return Arguments(call) is { } arguments ? $"{target.Type}.{Escape(name)}({arguments})" : null;
        }

        return Registered(name, call, call) is { } found
            ? found
            : Failure is not null ? null
            : TypeNamed(name) is { } type ? (Arguments(call) is { } constructed ? $"new {type}({constructed})" : null)
            : Unknown(name, call);
    }

    /// <summary>
    /// A type a claim names, as generated code names it: the documented member's declaring type, or a registered class.
    /// Registered functions, definitions and parameters come first, so a function <c>Money(long)</c> beside the type wins.
    /// </summary>
    private string? TypeNamed(string name) => name == target.TypeName ? target.Type : scope.TypeNamed(name);

    /// <summary>A type as a claim writes it qualified: <c>Lib.Time.Span</c> for <c>global::Lib.Time.Span</c>.</summary>
    private static string Qualified(string type) => type.Substring("global::".Length);

    /// <summary>A registered member called <paramref name="name"/>: called with <paramref name="call"/>'s arguments, or as a value.</summary>
    private string? Registered(string name, Expr node, CallExpr? call)
    {
        var found = scope.Find(name).Where(r => call is null ? r.IsValue : r.IsMethod).ToList();
        if (found.Count > 1)
        {
            return Fail(
                ClaimDiagnostics.Ambiguous,
                $"'{name}' is registered by {string.Join(" and ", found.Select(r => Short(r.Type)))}; write {string.Join(" or ", found.Select(r => $"{Qualified(r.Type)}.{name}"))}, or register only one of them",
                node);
        }

        if (found.Count == 0)
        {
            return null;
        }

        var member = found[0];
        if (call is null)
        {
            return member.ValueIsCall ? $"{member.Type}.{Escape(name)}()" : $"{member.Type}.{Escape(name)}";
        }

        return Arguments(call) is { } arguments ? $"{member.Type}.{Escape(name)}({arguments})" : null;
    }

    /// <summary>
    /// A name nothing in scope defines: a stand-in, or PM0520, whose hint names the types of the documented member's
    /// assembly that define it, or the type it is, as the type to register; a definition the block refuses is PM0533's.
    /// </summary>
    private string? Unknown(string name, Expr node)
    {
        if (Refused.Contains(name))
        {
            RefusedDefinition = name;
            return Fail(ClaimDiagnostics.RefusedDefinition, name, node);
        }

        // A definition written in the claim's tail is a note, which nothing reads: say so, never "a stand-in".
        if (Notes.FirstOrDefault(note => Defines(note, name)) is { } noted)
        {
            return Fail(ClaimDiagnostics.StandIn, $"'{name}' is defined in a note, and a definition in a note isn't read: put {noted} on its own line above the claim", node);
        }

        if (char.IsLower(name[0]))
        {
            return Fail(ClaimDiagnostics.StandIn, $"'{name}' is a stand-in, which is not run as a test yet; define it in the block, such as ({name} = x => x + 1)", node);
        }

        // A type two imported namespaces both hold is written qualified, never picked.
        var imported = scope.Imported(name);
        if (imported.Count > 1)
        {
            return Fail(ClaimDiagnostics.Ambiguous, $"'{name}' is a type of more than one imported namespace; write {string.Join(" or ", imported)}", node);
        }

        // A type of the library nothing imports or registers, and no class defines as a function, is named as the type it is.
        var defining = scope.Defining(name, target.Assembly);
        var types = defining.Count == 0 ? scope.Unregistered(name, target.Assembly) : [];
        return Fail(
            ClaimDiagnostics.UnknownName,
            types.Count > 0
                ? $"'{name}' is the type {types[0].Type}, which a claim names bare only when its namespace is imported or it is registered; write it qualified, {types[0].Type}, or import its namespace with [assembly: ProofmarkNamespace(\"{types[0].Namespace}\")]"
                : $"'{name}' is not a definition, a lambda parameter, {target.Display} or a registered function; {ToRegister(defining)}",
            node);
    }

    /// <summary>What a PM0520 says to register: the type that defines the name, or the ones that do, when there are any.</summary>
    private static string ToRegister(IReadOnlyList<string> defining) => defining.Count switch
    {
        0 => "register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
        1 => $"{defining[0]} defines it: register it with [assembly: ProofmarkFunctions(typeof({defining[0]}))]",
        _ => $"{string.Join(", ", defining.Take(defining.Count - 1))} and {defining[defining.Count - 1]} define it: register the one it means with [assembly: ProofmarkFunctions(typeof(...))]",
    };

    /// <summary>
    /// CEL orders strings, ordinally, where C# has no <c>&lt;</c> on them: a comparison with a string literal compares
    /// through <c>Cel.Compare</c>.
    /// </summary>
    private string? Relation(CallExpr call, string op) =>
        call.Arguments.Any(argument => IsString(argument) || _types.Of(argument) is { Kind: TypeKind.String })
            ? Helper("Cel.Compare", call) is { } compared ? $"({compared} {op} 0)" : null
            : Binary(call, op);

    /// <summary>Whether CEL's rules type the node as <paramref name="kind"/>.</summary>
    private bool Is(Expr node, TypeKind kind) => _types.Of(node)?.Kind == kind;

    /// <summary>Whether CEL's rules type the operator as int, uint or double arithmetic, which CEL checks and C# folds.</summary>
    private bool Numeric(CallExpr call) => _types.Of(call)?.Kind is TypeKind.Int or TypeKind.Uint or TypeKind.Double;

    /// <summary>An int literal as a 64-bit C# literal: <c>(2147483647L)</c>.</summary>
    private static string Wide(long number) => $"({number.ToString(CultureInfo.InvariantCulture)}L)";

    /// <summary>Whether the operand is a string literal, which makes <c>+</c> CEL's string concatenation and <c>&lt;</c> its string order.</summary>
    private static bool IsString(Expr operand) => operand is ConstantExpr { Value: StringValue };

    /// <summary>Whether the operand is a list literal, which makes <c>+</c> CEL's list concatenation.</summary>
    private static bool IsList(Expr operand) => operand is ListExpr;

    private string? Binary(CallExpr call, string op) =>
        Lower(call.Arguments[0]) is { } left && Lower(call.Arguments[1]) is { } right ? $"({left} {op} {right})" : null;

    /// <summary>CEL's <c>&amp;&amp;</c> or <c>||</c>, which decide even when one side fails, as Proofmark.Testing's <c>Cel</c> runs them.</summary>
    private string? Logic(string helper, CallExpr call) =>
        Lower(call.Arguments[0]) is { } left && Lower(call.Arguments[1]) is { } right ? $"{Testing}{helper}(() => {left}, () => {right})" : null;

    private string? Conditional(CallExpr call) =>
        Lower(call.Arguments[0]) is { } condition && Lower(call.Arguments[1]) is { } whenTrue && Lower(call.Arguments[2]) is { } whenFalse
            ? $"({condition} ? {whenTrue} : {whenFalse})"
            : null;

    /// <summary>A call to one of Proofmark.Testing's helpers, which take any value.</summary>
    private string? Helper(string helper, CallExpr call)
    {
        var parts = new List<string>();
        foreach (var argument in call.Arguments)
        {
            if (Untyped(argument) is not { } lowered)
            {
                return null;
            }

            parts.Add(lowered);
        }

        return $"{Testing}{helper}({string.Join(", ", parts)})";
    }

    private string? Arguments(CallExpr call)
    {
        var positional = call.Arguments.Take(call.Arguments.Count - call.Names.Count).ToList();
        var named = call.Names.Select((n, i) => (n, call.Arguments[positional.Count + i])).ToList();
        return Arguments(positional, named);
    }

    private string? Arguments(List<Expr> positional, List<(string Name, Expr Value)> named)
    {
        var parts = new List<string>();
        foreach (var argument in positional)
        {
            if (Lower(argument) is not { } lowered)
            {
                return null;
            }

            parts.Add(lowered);
        }

        foreach (var (name, value) in named)
        {
            if (Lower(value) is not { } lowered)
            {
                return null;
            }

            parts.Add($"{Escape(name)}: {lowered}");
        }

        return string.Join(", ", parts);
    }

    /// <summary>
    /// The arguments of a call to the documented static method, in its parameter order: each named one at its
    /// parameter, the positional ones filling the other parameters from the first.
    /// </summary>
    private string? Slots(List<Expr> positional, List<(string Name, Expr Value)> named)
    {
        var slots = new Expr?[Math.Max(target.Parameters.Count, positional.Count + named.Count)];
        foreach (var (name, value) in named)
        {
            var at = IndexOf(target.Parameters, name);
            if (at < 0)
            {
                return Fail(ClaimDiagnostics.UnknownName, $"'{name}' is not a parameter of {target.Display}", value);
            }

            slots[at] = value;
        }

        var next = 0;
        foreach (var value in positional)
        {
            while (slots[next] is not null)
            {
                next++;
            }

            slots[next] = value;
        }

        var used = slots.TakeWhile(slot => slot is not null).ToList();
        Place(used!);
        Type(used!);
        if (used.Count == named.Count + positional.Count)
        {
            Mark(used!, []);
            return Arguments(used!, []);
        }

        Mark(positional, named);
        return Arguments(positional, named);
    }

    private static int IndexOf(IReadOnlyList<string> items, string item)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] == item)
            {
                return i;
            }
        }

        return -1;
    }

    private string? List(ListExpr list)
    {
        if (list.Elements.Count == 0)
        {
            return "[]";
        }

        var items = new List<string>();
        foreach (var element in list.Elements)
        {
            if (Lower(element) is not { } lowered)
            {
                return null;
            }

            items.Add(lowered);
        }

        return $"new[] {{ {string.Join(", ", items)} }}";
    }

    private string? Map(MapExpr map)
    {
        if (map.Entries.Count == 0)
        {
            return Fail(ClaimDiagnostics.NotRunYet, "an empty map {} has no type to write in C#; give it an entry", map);
        }

        var entries = new List<string>();
        foreach (var entry in map.Entries)
        {
            if (Lower(entry.Key) is not { } key || Lower(entry.Value) is not { } value)
            {
                return null;
            }

            entries.Add($"({key}, {value})");
        }

        return $"{Testing}Cel.Map({string.Join(", ", entries)})";
    }

    /// <summary>A CEL macro, as the parser writes it: <c>range.all(x, body)</c>, and <c>range.map(x, filter, body)</c>.</summary>
    private string? Macro(CallExpr macro)
    {
        var variable = (IdentifierExpr)macro.Arguments[0];
        var rest = macro.Arguments.Skip(1).ToList();
        var items = Lower(macro.Target!);
        _parameters.Add(variable.Name);
        var lowered = rest.Select(part => Lower(part)).ToList();
        _parameters.RemoveAt(_parameters.Count - 1);
        if (items is null || lowered.Any(part => part is null))
        {
            return null;
        }

        var v = Escape(variable.Name);
        return (macro.Function, lowered.Count) switch
        {
            ("all", _) => $"{Linq}All({items}, {v} => {lowered[0]})",
            ("exists", _) => $"{Linq}Any({items}, {v} => {lowered[0]})",
            ("exists_one", _) => $"({Linq}Count({items}, {v} => {lowered[0]}) == 1)",
            ("map", 1) => $"{Linq}ToList({Linq}Select({items}, {v} => {lowered[0]}))",
            ("map", _) => $"{Linq}ToList({Linq}Select({Linq}Where({items}, {v} => {lowered[0]}), {v} => {lowered[1]}))",
            _ => $"{Linq}ToList({Linq}Where({items}, {v} => {lowered[0]}))",
        };
    }

    private string? Lambda(LambdaExpr lambda) => LambdaBody(lambda) is { } body ? $"{Parameters(lambda.Parameters)} => {body}" : null;

    private string? LambdaBody(LambdaExpr lambda)
    {
        foreach (var parameter in lambda.Parameters)
        {
            _parameters.Add(parameter);
        }

        var body = Lower(lambda.Body);
        for (var i = 0; i < lambda.Parameters.Count; i++)
        {
            _parameters.RemoveAt(_parameters.Count - 1);
        }
        return body;
    }

    private static string Parameters(IReadOnlyList<string> names) =>
        names.Count == 1 ? Escape(names[0]) : $"({string.Join(", ", names.Select(Escape))})";

    /// <summary>Each argument of a call to the documented member, at its parameter: the slot a stand-in stands in for.</summary>
    private void Mark(List<Expr> positional, IEnumerable<(string Name, Expr Value)> named)
    {
        for (var index = 0; index < positional.Count; index++)
        {
            // An argument past the last parameter is in its params array, at that parameter's slot.
            _slots[positional[index]] = target.Spreads ? Math.Min(index, target.Parameters.Count - 1) : index;
        }

        foreach (var (name, value) in named.Where(n => IndexOf(target.Parameters, n.Name) >= 0))
        {
            _slots[value] = IndexOf(target.Parameters, name);
        }
    }

    private void Mark(CallExpr call)
    {
        var positional = call.Arguments.Take(call.Arguments.Count - call.Names.Count).ToList();
        Mark(positional, call.Names.Select((n, i) => (n, call.Arguments[positional.Count + i])));
    }

    /// <summary>
    /// An argument at a delegate parameter, as the delegate C# needs. A lambda or definition the claim checks
    /// (<c>(bindFunc not called)</c>, by the parameter's name or its own) records its calls into <see cref="Calls"/>
    /// before its body runs; one for a delegate that returns a task of a value is written async, as claims never say
    /// async. A name the claim never defines records its calls and returns a default, completed if a task, when the
    /// result's type is settled without it. Anything else lowers as it is.
    /// </summary>
    private bool StandIn(Expr argument, string parameter, DelegateSlot slot, out string? code)
    {
        code = null;
        var lifts = slot.Returns == DelegateReturn.TaskOfValue;
        switch (argument)
        {
            case LambdaExpr lambda when Checked.Contains(parameter) || lifts:
                code = Recording(lambda, Checked.Contains(parameter) ? parameter : null, slot, [parameter]);
                return true;
            case IdentifierExpr { Name: var name } when definitions.TryGetValue(name, out var definition)
                && definition.Expression is LambdaExpr lambda
                && (Checked.Contains(parameter) || Checked.Contains(name) || lifts)
                && _expanding.Add(name):
                code = Recording(lambda, Checked.Contains(parameter) || Checked.Contains(name) ? name : null, slot, [name, parameter]);
                _ = _expanding.Remove(name);
                // A definition that does not lower is refused, as one written where it is used is (Identifier).
                RefusedDefinition = code is null ? name : RefusedDefinition;
                code = code is null ? null : $"({code})";
                return true;
            case IdentifierExpr { Name: var name } when IsStandIn(name) && slot.Settled:
                var parameters = Enumerable.Range(0, slot.Arity).Select(i => $"__a{i}").ToList();
                code = Delegate($"({string.Join(", ", parameters)})", name, slot, parameters, body: null);
                Alias(name, [name, parameter]);
                return true;
            default:
                return false;
        }
    }

    private string? Recording(LambdaExpr lambda, string? key, DelegateSlot slot, IReadOnlyList<string> aliases)
    {
        if (LambdaBody(lambda) is not { } body)
        {
            return null;
        }

        if (key is not null)
        {
            Alias(key, aliases);
        }

        return Delegate(Parameters(lambda.Parameters), key, slot, [.. lambda.Parameters.Select(Escape)], body);
    }

    /// <summary>
    /// A delegate that records its call under <paramref name="key"/> (when one is given), then runs
    /// <paramref name="body"/>, or for a stand-in returns a default. A task of a value is awaited for, so the lambda
    /// is async and awaits a completed task, which keeps C# from warning that it awaits nothing.
    /// </summary>
    private static string Delegate(string parameters, string? key, DelegateSlot slot, List<string> arguments, string? body)
    {
        var values = arguments.Count == 0 ? "global::System.Array.Empty<object>()" : $"new object[] {{ {string.Join(", ", arguments)} }}";
        var record = key is null ? "" : $"{Calls}.Record({XunitV3Emitter.Literal(key)}, {values}); ";
        const string Completed = "await global::System.Threading.Tasks.Task.CompletedTask;";
        return slot.Returns switch
        {
            DelegateReturn.Void => $"{parameters} => {{ {record}{(body is null ? "" : body + "; ")}}}",
            DelegateReturn.Task when body is null => $"async {parameters} => {{ {record}{Completed} }}",
            DelegateReturn.TaskOfValue => $"async {parameters} => {{ {record}{Completed} return {body ?? "default"}; }}",
            _ => $"{parameters} => {{ {record}return {body ?? "default"}; }}",
        };
    }

    private void Alias(string key, IReadOnlyList<string> aliases)
    {
        foreach (var alias in aliases)
        {
            _recorded[alias] = key;
        }
    }

    /// <summary>Whether <paramref name="name"/> means nothing the claim or the project defines: a stand-in.</summary>
    private bool IsStandIn(string name) =>
        char.IsLower(name[0]) && !_parameters.Contains(name) && !_scenario.Contains(name) && !definitions.ContainsKey(name) && !Refused.Contains(name)
        && scope.Find(name).Count == 0;

    /// <summary>
    /// The arguments a <c>name(…) runs</c> outcome names, each as the stand-in's parameter type when that is closed, so
    /// they compare as the arguments it records: <c>new object[] { (long)(1) }</c>.
    /// </summary>
    public string? RunArguments(string name, IReadOnlyList<Expr> arguments, int offset)
    {
        // The binder asks only for a name a stand-in records under, which is a delegate parameter's or its argument's.
        var slot = Enumerable.Range(0, target.Parameters.Count)
            .Where(i => target.Parameters[i] == name || _slots.Any(s => s.Value == i && s.Key is IdentifierExpr { Name: var n } && n == name))
            .Select(i => target.Delegates[i]!)
            .First();
        var parts = new List<string>();
        for (var index = 0; index < arguments.Count; index++)
        {
            Root((arguments[index], offset));
            if (Lower(arguments[index]) is not { } lowered)
            {
                return null;
            }

            parts.Add(index < slot.Types.Count && slot.Types[index] is { } type ? $"(({type})({lowered}))" : lowered);
        }

        return parts.Count == 0 ? "global::System.Array.Empty<object>()" : $"new object[] {{ {string.Join(", ", parts)} }}";
    }

    private static string Constant(Value value) => value switch
    {
        IntValue number => number.Number < 0 ? $"({number.Number.ToString(CultureInfo.InvariantCulture)})" : number.Number.ToString(CultureInfo.InvariantCulture),
        UintValue number => number.Number.ToString(CultureInfo.InvariantCulture) + "UL",
        StringValue text => XunitV3Emitter.Literal(text.Text),
        BoolValue truth => truth.Truth ? "true" : "false",
        BytesValue bytes => $"new byte[] {{ {string.Join(", ", bytes.Bytes.Select(b => b.ToString(CultureInfo.InvariantCulture)))} }}",

        // A literal is one of the kinds above or null; a double is written from its text (Fractional).
        _ => "null",
    };

    /// <summary>A double literal: always finite, since CEL has no literal for NaN and refuses one too large.</summary>
    /// <summary>
    /// A fractional literal as the claim writes it (<c>0.1</c>), so C# reads the claim's own digits, at a double place
    /// or, once C# says the place is a decimal or a float, with that suffix (<c>0.1m</c>); where no text is at hand,
    /// as the double.
    /// </summary>
    private string Fractional(ConstantExpr constant, double number)
    {
        var root = _roots.First(piece => Holds(piece.Root, constant)).Root;
        return !_texts.TryGetValue(root, out var text) ? Double(number)
            : number < 0 ? $"({text.Substring(constant.Span.Start, constant.Span.Length)})"
            : text.Substring(constant.Span.Start, constant.Span.Length);
    }

    /// <summary>A fractional literal with a type's suffix, inside its parentheses when negative: <c>(-2.5m)</c>.</summary>
    private static string Suffixed(string literal, string suffix) =>
        literal[0] == '(' ? $"{literal.Substring(0, literal.Length - 1)}{suffix})" : literal + suffix;

    private static string Double(double number)
    {
        var text = number.ToString("R", CultureInfo.InvariantCulture);
        text = text.IndexOfAny(['.', 'E', 'e']) < 0 ? text + ".0" : text;
        return number < 0 ? $"({text})" : text;
    }

    /// <summary>
    /// The receiver of a call of <paramref name="name"/>: for the documented member when it is an override or an interface
    /// implementation, checked at run time to be of its declaring type, as a receiver typed as the base or interface may
    /// run another member, and cast to the interface an explicit implementation is reached through; else as member access
    /// needs it.
    /// </summary>
    private string Dispatches(string receiver, string name, Expr node)
    {
        if (name != target.Name || target.Dispatched.Length == 0)
        {
            return Receiver(receiver);
        }

        // Only the claim's own call is checked to run the documented member; a call of the name elsewhere is a value.
        var checkedReceiver = ReferenceEquals(node, _operation)
            ? $"{Testing}ClaimCheck.Dispatches({receiver}, static r => r is {target.Type}, \"{target.Dispatched}\", \"{name}\")"
            : receiver;

        // An explicit implementation is reached only through its interface, wherever it is called:
        // ((global::System.IComparable)receiver).CompareTo(…), in the claim's own call or nested in an expression.
        return target.Through.Length > 0 ? $"(({target.Through}){checkedReceiver})" : ReferenceEquals(node, _operation) ? checkedReceiver : Receiver(receiver);
    }

    /// <summary>A receiver as C# member access needs it: parenthesised unless it is a plain name or call.</summary>
    private static string Receiver(string code) => (char.IsLetter(code[0]) || code[0] is '@' or '_' or '(') && !code.Contains(' ') ? code : $"({code})";

    /// <summary>A name as a C# identifier: <c>@class</c> for a keyword.</summary>
    internal static string Escape(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    private static string Short(string type) => type.Substring(Math.Max(type.LastIndexOf('.'), type.LastIndexOf(':')) + 1);
}
