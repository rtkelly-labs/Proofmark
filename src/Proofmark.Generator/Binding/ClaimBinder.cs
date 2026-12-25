using System.Diagnostics;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Proofmark.Claims;
using Proofmark.Claims.Headers;
using Proofmark.Expressions;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Emit;
using Proofmark.Generator.Model;
using Proofmark.Generator.Wiring;

namespace Proofmark.Generator.Binding;

/// <summary>
/// Binds doc claims to the members they document and writes each as an xUnit v3 test: one class per member, one test
/// per claim line. A claim that does not parse keeps its parser's code; a name nothing defines, or a form not run yet,
/// is a PM052x or PM053x; and the tests are compiled once against the real compilation, so a claim C# can't compile (a type it
/// can't infer, an argument that doesn't fit) is PM0524 at the claim's line and is left out. The compiler never sees a
/// generated line that fails, so no <c>CSxxxx</c> reaches the user.
/// <code>
/// /// 2, 3 -- Add() --> 5   on static int Add(int a, int b)
///   ──▶ [Fact] async Task Line_12() { await ClaimCheck.Of(() => Calc.Add(2, 3)).Gives("2, 3 -- Add() --> 5", () => 5); }
/// </code>
/// </summary>
internal static class ClaimBinder
{
    /// <summary>The namespace generated tests live in.</summary>
    public const string Namespace = "Proofmark.Claims";

    private const string Check = "global::Proofmark.Testing.ClaimCheck.";

    /// <summary>
    /// Binds every member: those documented in the compilation's own source (by doc ID) and those of a library whose
    /// files were forwarded (by key). Nothing is generated when the project has no xUnit v3 or no Proofmark.Testing:
    /// the tests could not compile there.
    /// </summary>
    public static BindResult Bind(
        Compilation compilation,
        IReadOnlyList<DocMember> own,
        IReadOnlyList<LibraryMember> library,
        IReadOnlyList<WiringModel> wirings,
        bool timed,
        CancellationToken cancellationToken)
    {
        if (compilation.GetTypeByMetadataName("Xunit.FactAttribute") is null || compilation.GetTypeByMetadataName("Proofmark.Testing.ClaimCheck") is null)
        {
            return BindResult.Empty;
        }

        var scope = ClaimScope.Of(compilation);
        var diagnostics = new List<ClaimDiagnostic>();

        // A .claims header that names a member gives one member per member its claims call, each with its own ID.
        own = [.. own.SelectMany(member => ClaimsHeader.Names(member.DocId) ? HeaderMembers.Expand(member, compilation, diagnostics) : [member])];
        var bound = new List<(TestClass Class, DocTarget Target)>();
        var members = own.Select(member => (member, DocumentationCommentId.GetFirstSymbolForDeclarationId(member.DocId, compilation), (MemberKey?)null))
            .Concat(library.Select(lib => (lib.Member, Resolve(lib.Key, compilation), (MemberKey?)lib.Key)))
            .OrderBy(m => m.Item1.Spot.Path, StringComparer.Ordinal)
            .ThenBy(m => m.Item1.Spot.Line);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Pending(compilation, wirings) { Generics = scope.Generics, Timed = timed };
        foreach (var diagnostic in wirings.SelectMany(wiring => wiring.Diagnostics))
        {
            diagnostics.Add(ClaimWiring.From(diagnostic));
        }
        foreach (var (member, symbol, key) in members)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (member.Kind == DocMemberKind.Type)
            {
                continue;
            }

            // A member no claim form documents would get tests that never touch it, so its claims are reported, not run.
            if (Unclaimed(member.Kind) is { } noun)
            {
                diagnostics.Add(new ClaimDiagnostic(
                    ClaimDiagnostics.Unclaimed,
                    $"'{member.Name}' is {noun}, and a claim documents a method, constructor, operator or property, so its claims are not run; move them to one",
                    member.Spot));
                continue;
            }

            // A library member, or a .claims file's header (no key: an own member was read from this compilation), can be
            // missing; a header names the package's member by hand, so the remedy is to check both.
            if (symbol is null)
            {
                diagnostics.Add(new ClaimDiagnostic(
                    ClaimDiagnostics.NoMember,
                    key is null
                        ? $"{member.DocId} is not in the assemblies this project references; check the package reference and the documentation ID"
                        : $"{key.Display} is not in the assemblies this project references; reference the project it is documented in",
                    member.Spot));
                continue;
            }

            var target = DocTarget.Of(symbol, member.Kind, member.Name);
            var started = Stopwatch.GetTimestamp();
            var cases = Cases(member, target, symbol, scope.Importing(member.Imports), diagnostics, pending, cancellationToken);
            if (timed)
            {
                diagnostics.Add(new ClaimDiagnostic(ClaimDiagnostics.Timing, $"claims bound in {Microseconds(started)} µs (measured when last bound)", member.Spot));
            }
            if (cases.Count > 0)
            {
                bound.Add((new TestClass(Namespace, ClassName(target, names), EquatableArray.From(cases))
                {
                    Usings = EquatableArray.From(Usings(target)),
                    NullableEnabled = false,
                }, target));
            }
        }

        foreach (var problem in scope.Problems)
        {
            diagnostics.Add(problem);
        }

        // A generic projection is registered for each closed type of it the kept claims compare; a closed projection
        // is registered after them, so it is the one a type it names is compared through.
        var result = Compile(compilation, bound, diagnostics, pending, cancellationToken);
        var projections = pending.Projected.Distinct().OrderBy(projection => projection.Type, StringComparer.Ordinal).Concat(scope.Projections).ToList();
        return projections.Count == 0
            ? result
            : result with { Tests = EquatableArray.From([.. result.Tests, new GeneratedTest($"{Namespace}.Projections.g.cs", Projections(projections))]) };
    }

    /// <summary>
    /// The whole microseconds since <paramref name="started"/>, for PM0539, whose fixed form a profiler reads: "bound in
    /// 812 µs (measured when last bound)". A build whose inputs did not change reports the times its binding measured.
    /// </summary>
    private static string Microseconds(long started) =>
        ((Stopwatch.GetTimestamp() - started) * 1_000_000 / Stopwatch.Frequency).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string? Unclaimed(DocMemberKind kind) => kind switch
    {
        DocMemberKind.Indexer => "an indexer",
        DocMemberKind.Event => "an event",
        DocMemberKind.Field => "a field",
        DocMemberKind.Finalizer => "a finalizer",
        _ => null,
    };

    /// <summary>A library member, found by what its declaration says; null when the library has none, or several, like it.</summary>
    internal static ISymbol? Resolve(MemberKey key, Compilation compilation)
    {
        var type = compilation.GetTypeByMetadataName(key.Type);
        var candidates = type?.GetMembers(key.Name).Where(member => Fits(member, key)).ToList() ?? [];
        if (candidates.Count == 0 && type is not null)
        {
            // An explicit interface implementation (int IShape.G()) is named for its interface's member.
            candidates = [.. type.GetMembers().Where(member => Implements(member) == key.Name && Fits(member, key))];
        }

        if (candidates.Count > 1)
        {
            candidates = [.. candidates.OfType<IMethodSymbol>().Where(method => method.Parameters.Zip(key.Nullables, static (parameter, mark) =>
                parameter.Type.IsReferenceType || (parameter.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T) == (mark == '?')).All(static same => same))];
        }

        return candidates.Count == 1 ? candidates[0] : null;
    }

    /// <summary>The name of the interface member <paramref name="member"/> explicitly implements; null when it implements none.</summary>
    private static string? Implements(ISymbol member) => member switch
    {
        IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 } method => method.ExplicitInterfaceImplementations[0].Name,
        IPropertySymbol { ExplicitInterfaceImplementations.Length: > 0 } property => property.ExplicitInterfaceImplementations[0].Name,
        _ => null,
    };

    private static bool Fits(ISymbol member, MemberKey key) => member is IMethodSymbol method
        ? key.Kind != DocMemberKind.Property
            && method.TypeParameters.Length == key.Arity
            && method.Parameters.Length == key.Parameters.Count
            && method.Parameters.Select(p => MemberKey.Normalize(p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat))).SequenceEqual(key.Parameters)
            && (key.Returns.Length == 0 || MemberKey.Normalize(method.ReturnType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)) == key.Returns)
        : key.Kind == DocMemberKind.Property && member is IPropertySymbol;

    private static List<TestCase> Cases(
        DocMember member,
        DocTarget target,
        ISymbol symbol,
        ClaimScope scope,
        List<ClaimDiagnostic> diagnostics,
        Pending pending,
        CancellationToken cancellationToken)
    {
        var cases = new List<TestCase>();
        var ordinal = 0;
        foreach (var block in member.Blocks)
        {
            ordinal++;
            // A block that never closes runs to the comment's end, prose and all, so none of it is read as claims.
            if (block.Unclosed)
            {
                diagnostics.Add(new ClaimDiagnostic(
                    ClaimDiagnostics.UnclosedBlock,
                    "this <code> block has claims but never closes, so they are not run; end it with </code>",
                    block.Lines[0].Spot));
                continue;
            }

            if (block.Lang == DocText.Gherkin)
            {
                diagnostics.Add(new ClaimDiagnostic(
                    ClaimDiagnostics.NotRunYet,
                    "a Gherkin block in a doc comment is not run as a test yet; write its scenarios as claims to run them",
                    block.Lines[0].Spot));
                continue;
            }

            var text = string.Join("\n", block.Lines.Select(line => line.Text));
            var parsed = ClaimParser.ParseBlock(text, new Position(1, 1), cancellationToken);
            var refused = new HashSet<int>();
            foreach (var diagnostic in parsed.Diagnostics)
            {
                _ = refused.Add(diagnostic.Position.Line);
                // A position the message names, the first of two definitions, is the source's too, never the block's.
                var message = diagnostic.MessageWith(place => Spot(block, place).Place);
                diagnostics.Add(new ClaimDiagnostic(diagnostic.Code, message, Spot(block, diagnostic.Position)));
            }

            var all = parsed.Lines.OfType<ClaimDefinition>().ToList();
            var definitions = all
                .Where(definition => definition.Value.Expression is not null)
                .GroupBy(definition => definition.Name.Text, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.Ordinal);
            var defined = new BlockDefinitions(
                definitions,
                [.. all.Where(definition => definition.Value.Expression is null || ClaimSteps.Refusal(definition.Value.Expression) is not null).Select(definition => definition.Name.Text)],
                all.GroupBy(definition => definition.Name.Text, StringComparer.Ordinal).ToDictionary(group => group.Key, group => Spot(block, group.First().Name.Position).Line, StringComparer.Ordinal));
            // Each definition reports its own refusal at its line, once, whatever the claims that use it fail on first.
            foreach (var definition in definitions.Values)
            {
                // A step with a '_' has no value to lower alone; one with a '_' a step can't have is refused at it.
                if (ClaimSteps.Refusal(definition.Expression!) is { } wrong)
                {
                    diagnostics.Add(new ClaimDiagnostic(ClaimDiagnostics.NotRunYet, wrong, Spot(block, text, definition.Span.Start)));
                    continue;
                }

                if (ClaimSteps.Holed(definition.Expression!))
                {
                    continue;
                }

                var alone = new ClaimLowering(scope, target, definitions) { Refused = defined.Refused };
                if (alone.Untyped(definition.Expression!, definition.Span.Start) is null && alone.Failure is { } failure
                    && failure.Offset >= definition.Span.Start && failure.Offset < definition.Span.End)
                {
                    diagnostics.Add(new ClaimDiagnostic(failure.Id, failure.Message, Spot(block, text, failure.Offset)));
                }
            }

            // A claim's key is its source, its block's ordinal and its own, the same wherever the source is built:
            // M:Lib.Calc.Add(System.Int32,System.Int32)#1.2, or claims/lib.claims#3.1, a file's header being its block.
            var source = member.Source.Length > 0 ? member.Source : $"{target.DocId}#{ordinal}";
            for (var index = 0; index < parsed.Claims.Count; index++)
            {
                var claim = parsed.Claims[index];
                if (refused.Contains(claim.Location.Line))
                {
                    continue;
                }

                // A step the operation names is applied: its call, the input at its first place or its '_'.
                var applied = ClaimSteps.Apply(claim, definitions, (call, at) => call.Function == target.Name && at < target.Parameters.Count ? target.Parameters[at] : null, out var step, out var misapplied);
                if (misapplied is not null)
                {
                    diagnostics.Add(new ClaimDiagnostic(ClaimDiagnostics.NotRunYet, misapplied, Spot(block, claim.Location)));
                    continue;
                }

                var started = Stopwatch.GetTimestamp();
                var made = Case(applied, block, text, target, symbol, scope, defined, diagnostics, pending, claim, step, cancellationToken);
                if (pending.Timed)
                {
                    diagnostics.Add(new ClaimDiagnostic(ClaimDiagnostics.Timing, $"bound in {Microseconds(started)} µs (measured when last bound)", Spot(block, claim.Location)));
                }

                if (made is { } test)
                {
                    var place = block.Lines[claim.Location.Line - 1].Ordinal;
                    var key = $"{source}.{(place > 0 ? place : index + 1)}";
                    cases.Add(test with { Traits = EquatableArray.From([.. test.Traits, new TestTrait("Claim", key)]), Timed = key });
                }
            }
        }

        return cases;
    }

    private static TestCase? Case(
        Claim claim,
        DocBlock block,
        string text,
        DocTarget target,
        ISymbol symbol,
        ClaimScope scope,
        BlockDefinitions defined,
        List<ClaimDiagnostic> diagnostics,
        Pending pending,
        Claim written,
        string? step,
        CancellationToken cancellationToken)
    {
        var spot = Spot(block, claim.Location);
        var printed = ClaimPrinter.TryPrintLine(written, out var line) ? line : block.Lines[claim.Location.Line - 1].Text;
        // A claim that applies a step says which call the step is, in what its check reports: (batch3 is Batch(3)).
        var said = step is null ? printed : $"{printed} ({step})";
        string? NotYet(string id, string message)
        {
            diagnostics.Add(new ClaimDiagnostic(id, message, spot));
            return null;
        }

        // A claim that names scenario names is composed from the project's wiring, with fakes from its Givens. Any other
        // Given sets up a stand-in, which nothing generates yet: run without it, the claim would test something else.
        var names = ClaimWiring.Names(claim);
        var wired = names.Count > 0 && pending.Wirings.Count == 1;
        var definitions = defined.Definitions;
        var lowering = new ClaimLowering(scope, target, definitions) { Refused = defined.Refused, Gives = ClaimTyping.ResultOf(symbol), Notes = Prose(claim) };
        var setup = wired
            ? ClaimWiring.Compose(claim, names, pending.Wirings[0], pending.Compilation, lowering, spot, pending.Composed, diagnostics, cancellationToken)
            : null;

        // The stand-ins the claim checks that no fake does: each (f not called) note, and what a 'runs' outcome names.
        var notes = claim.Notes.OfType<NotCalledNote>().Where(note => setup?.Checked.Contains(note) != true).ToList();
        var standIns = notes.Select(note => note.Callee.Text)
            .Concat(claim.Then[0] is ThenRuns named && named.Call.Expression is CallExpr { Target: null } ran ? [ran.Function] : [])
            .ToList();
        lowering.Checked = standIns;
        string? untyped = null;
        string? refused = null;
        var code = claim.Then[0] switch
        {
            _ when names.Count > 0 && pending.Wirings.Count > 1 => NotYet(ClaimDiagnostics.NotRunYet, $"the claim names {names[0]}, and {pending.Wirings.Count} classes are [ProofmarkWiring]; keep one"),
            _ when wired && setup is null => null,
            _ when !wired && claim.Given.Count > 0 => NotYet(ClaimDiagnostics.NotRunYet, $"'given {claim.Given[0].Text.Text}' sets up a stand-in or a fake, which is not run as a test yet"),
            ThenRuns runs => Runs(lowering, claim, runs, said, out refused),
            ThenThrows throws => Throws(lowering, claim, throws, said),
            var outcome when lowering.Completes(outcome.Text) => Completes(lowering, claim, said),
            var outcome => Gives(lowering, claim, outcome.Text, said, target.IsConversion, out untyped),
        };

        // A check on a stand-in that nothing records could never fail, so the claim is not run until one does.
        if (refused is not null)
        {
            code = NotYet(ClaimDiagnostics.StandIn, refused);
        }

        if (code is not null && notes.FirstOrDefault(note => lowering.Recorded(note.Callee.Text) is null) is { } open)
        {
            code = NotYet(ClaimDiagnostics.StandIn, $"'({open.Callee.Text} not called)' checks a stand-in the claim passes no lambda or name for, which is not run as a test yet");
        }

        // The test's call log, and each note's check after the call.
        var before = lowering.Records ? $"var {ClaimLowering.Calls} = new global::Proofmark.Testing.CallLog();\n" : "";
        var after = string.Concat(notes
            .Select(note => lowering.Recorded(note.Callee.Text))
            .Select(key => $"global::Proofmark.Testing.Verdict.NotCalled({ClaimLowering.Calls}, {XunitV3Emitter.Literal(key ?? "")});\n"));
        if (code is not null)
        {
            // The bodies the compile check tries, in order, while C# refuses the claim: as the call's type, compared as
            // any type, then each again with the bare inputs given their places' types.
            var bodies = new List<string> { Wrap(code, setup, before, after) };
            if (untyped is not null)
            {
                bodies.Add(Wrap(untyped, setup, before, after));
            }

            // Then each again with the bare inputs given their places' types, and the tags typed from the claim's typed
            // inputs and outcome (ClaimTyping).
            var typing = new ClaimTyping(pending.Compilation, scope, symbol);
            var cast = new ClaimLowering(scope, target, definitions, typing)
            {
                Notes = Prose(claim),
                CastsBare = true,
                Checked = standIns,
                Outcome = claim.Then[0] is ThenValue value ? value.Text.Expression : null,
            };
            cast.Scenario(names);
            var castUntyped = default(string);
            var castCode = claim.Then[0] switch
            {
                ThenRuns castRuns => Runs(cast, claim, castRuns, said, out _),
                ThenThrows castThrows => Throws(cast, claim, castThrows, said),
                var outcome when cast.Completes(outcome.Text) => Completes(cast, claim, said),
                var outcome => Gives(cast, claim, outcome.Text, said, target.IsConversion, out castUntyped),
            };
            // A claim that never says one of a generic documented member's type parameters can't be pinned to it, and as
            // written C# can bind another overload of the name: it is PM0527, in claim terms, and nothing is invented.
            var unstated = typing.Open;
            if (cast.Pinned && unstated.Count > 0)
            {
                var them = unstated.Count == 1 ? "it" : "them";
                var nor = cast.OpenBare is { } bare ? $", nor does {bare}," : ",";
                diagnostics.Add(new ClaimDiagnostic(
                    ClaimDiagnostics.UnfixedType,
                    $"'{printed}' never says what {string.Join(" or ", unstated)} is{nor} so {target.Display} has nothing to take {them} from; give an input, a lambda's result or the outcome a value of that type",
                    spot));
                return null;
            }

            // A claim on a generic, overloaded or conversion member whose typing names every type parameter (any it
            // didn't is PM0527 above) is pinned to it: only the typed bodies, which write its type arguments, type its
            // tags and cast its arguments, are tried, as the claim as written can bind another overload of the name.
            if (cast.Pinned && !typing.Vague && (typing.Generic || typing.Overloaded || target.IsConversion))
            {
                bodies.Clear();
            }

            // The cast lowering differs only in its bare inputs, so it lowers whenever the first did. A tag it leaves open
            // it can't type either, and the claim is PM0527 when its own bodies fail, so it adds no bodies to try.
            if ((castCode != code || bodies.Count == 0) && cast.OpenBare is null)
            {
                bodies.Add(Wrap(castCode!, setup, before, after));
                if (castUntyped is not null)
                {
                    bodies.Add(Wrap(castUntyped, setup, before, after));
                }
            }

            // A claim C# can bind to another member is checked for the member its call binds once it compiles (PM0531):
            // one on an overloaded member, an extension method a receiver's own member of the name hides, a generic
            // member whose type arguments C# infers, or a conversion a cast may not apply, and any claim on an operator,
            // whose operands pick it.
            var checks = (cast.Pinned && (typing.Overloaded || target.IsExtension || typing.Vague || target.IsConversion))
                || target.Kind is DocMemberKind.Operator or DocMemberKind.Property;
            code = bodies[0];
            var (projected, asks) = scope.Generics.Count == 0 ? ([], false) : Projected(typing, cast.Outcome, scope.Generics);
            pending.Claims[spot] = new ClaimCandidates(bodies, setup?.Fakes ?? [], cast.OpenBare?.ToString())
            {
                Projected = projected,
                Asks = asks,
                Pins = target.DocId,
                Named = target.Name,
                Exact = checks,
            };
            pending.Composed += setup is null ? 0 : 1;
        }

        if (code is null)
        {
            // A claim a definition's refusal failed says so, naming it. The definition reported its own refusal at its line
            // (Cases), once, however many claims use it; lowering stops at its first failure, so that refusal is the claim's.
            if (lowering.RefusedDefinition is { } name)
            {
                diagnostics.Add(new ClaimDiagnostic(
                    ClaimDiagnostics.RefusedDefinition,
                    $"'{printed}' uses {name}, whose definition at line {defined.Lines[name]} is refused, so the claim is not run; fix the definition",
                    spot));
            }
            else if (lowering.Failure is { } failure)
            {
                diagnostics.Add(new ClaimDiagnostic(failure.Id, failure.Message, Spot(block, text, failure.Offset)));
            }

            return null;
        }

        return new TestCase($"Line_{spot.Line}", printed, EquatableArray.Of(new TestTrait("Member", target.DocId)), EquatableArray.Of(new TestStatement(code, spot), new TestStatement("}", spot)), spot)
        {
            IsAsync = true,
        };
    }

    /// <summary>
    /// The check that the call gives the claim's value, as the call's type: <c>Of</c> fixes the type from the call alone.
    /// A claim on a conversion operator with no inputs converts its operand instead (<c>Converts</c>), as the operator
    /// documents. The same check comparing values of any two types (<c>GivesEqual</c>) is kept aside, for when C# can't
    /// give the claim's value the call's type.
    /// </summary>
    private static string? Gives(ClaimLowering lowering, Claim claim, ClaimText expected, string printed, bool conversion, out string? untyped)
    {
        untyped = null;
        if (lowering.Call(claim.When.Inputs, claim.When.Operation) is not { } call || lowering.Expected(expected) is not { } value)
        {
            return null;
        }

        untyped = $"await {Check}GivesEqual({XunitV3Emitter.Literal(printed)}, () => {call}, () => {value});";

        // An outcome with holes is a pattern, of no type the call's can be: it is only matched, as any value.
        if (lowering.Patterned)
        {
            (var patterned, untyped) = (untyped, null);
            return patterned;
        }

        return conversion && claim.When.Inputs.Count == 0
            ? $"await {Check}Converts({XunitV3Emitter.Literal(printed)}, () => {call}, () => {value});"
            : $"await {Check}Of(() => {call}).Gives({XunitV3Emitter.Literal(printed)}, () => {value});";
    }

    /// <summary>
    /// The check in a checked block, after the composition and the call log (<paramref name="before"/>), and before
    /// the checks that end the claim: the fakes' and each note's (<paramref name="after"/>).
    /// </summary>
    private static string Wrap(string check, ClaimSetup? setup, string before, string after) =>
        $"checked\n{{\n{Indent(before + setup?.Before)}    {check}{(setup is null && after.Length == 0 ? "" : "\n" + Indent(setup?.After + after).TrimEnd('\n'))}";

    /// <summary>
    /// The check that the call runs a stand-in with the claim's arguments: <c>f(1) runs</c> passes when the stand-in the
    /// claim passes for <c>f</c> recorded a call with <c>(1)</c>. When the call lowers and the outcome names no recorded
    /// stand-in, a check could never fail, so <c>refused</c> says why the claim is not run.
    /// </summary>
    private static string? Runs(ClaimLowering lowering, Claim claim, ThenRuns runs, string printed, out string? refused)
    {
        refused = null;
        if (lowering.Call(claim.When.Inputs, claim.When.Operation) is not { } call)
        {
            return null;
        }

        if (runs.Call.Expression is not CallExpr { Target: null } ran || ran.Names.Count > 0)
        {
            refused = $"'{runs.Text.Text}' is not a stand-in called with its arguments in order, such as f(1) runs";
            return null;
        }

        if (lowering.Recorded(ran.Function) is not { } key)
        {
            refused = $"'{runs.Text.Text}' checks a stand-in the claim passes no lambda or name for, which is not run as a test yet";
            return null;
        }

        return lowering.RunArguments(ran.Function, ran.Arguments, runs.Call.Span.Start) is { } arguments
            ? $"await {Check}Runs({XunitV3Emitter.Literal(printed)}, {ClaimLowering.Calls}, {XunitV3Emitter.Literal(key)}, {arguments}, () => {call});"
            : null;
    }

    private static string Indent(string lines) =>
        string.Concat(lines.Split('\n').Where(line => line.Length > 0).Select(line => "    " + line + "\n"));

    /// <summary>The check that the call completes, for a bare <c>runs</c> outcome: whatever it gives, a void call too.</summary>
    private static string? Completes(ClaimLowering lowering, Claim claim, string printed) =>
        lowering.Call(claim.When.Inputs, claim.When.Operation) is { } call
            ? $"await {Check}Completes({XunitV3Emitter.Literal(printed)}, () => {call});"
            : null;

    private static string? Throws(ClaimLowering lowering, Claim claim, ThenThrows throws, string printed) =>
        lowering.Call(claim.When.Inputs, claim.When.Operation) is { } call && lowering.ExceptionType(throws.Exception) is { } exception
            ? $"await {Check}Throws({XunitV3Emitter.Literal(printed)}, typeof({exception}), () => {call});"
            : null;

    /// <summary>
    /// Compiles the tests against the compilation, and leaves out each one that does not compile: its claim gets
    /// PM0524 at its line, with what C# said, and every other test is kept. A claim's value is first given the call's
    /// type (<c>ClaimCheck.Of(call).Gives</c>), so a value C# converts implicitly compares as the call's type; a claim whose value
    /// C# can't give that type is checked again comparing any two types (<c>ClaimCheck.GivesEqual</c>).
    /// </summary>
    private static BindResult Compile(
        Compilation compilation,
        List<(TestClass Class, DocTarget Target)> bound,
        List<ClaimDiagnostic> diagnostics,
        Pending pending,
        CancellationToken cancellationToken)
    {
        var emitter = new XunitV3Emitter();
        var options = compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions ?? CSharpParseOptions.Default;
        var classes = bound.Select(b => b.Class).ToList();
        var checks = CompileCheck(compilation, classes, emitter, pending, options, cancellationToken);

        // Each claim's place in its candidates: a claim C# refuses moves to its next body, and only those claims are
        // checked again, each in a class of the retried alone, so a claim that compiled is never checked twice.
        var attempts = new Dictionary<SourceSpot, int>();
        int Attempt(TestCase test) => attempts.TryGetValue(test.Spot, out var attempt) ? attempt : 0;
        bool Retries(TestCase test) => Attempt(test) + 1 < pending.Claims[test.Spot].Bodies.Count;
        TestCase Next(TestCase test)
        {
            var attempt = attempts[test.Spot] = Attempt(test) + 1;
            return test with { Body = EquatableArray.From([test.Body[0] with { Code = pending.Claims[test.Spot].Bodies[attempt] }, .. test.Body.Skip(1)]) };
        }

        for (var retried = Retried(); retried.Count > 0; retried = Retried())
        {
            var again = retried.Select(i => checks[i].Class with
            {
                Cases = EquatableArray.From(checks[i].Class.Cases.Where(c => checks[i].Failures.ContainsKey(c) && Retries(c)).Select(Next).ToList()),
            }).ToList();
            var rechecked = CompileCheck(compilation, again, emitter, pending, options, cancellationToken);
            for (var r = 0; r < retried.Count; r++)
            {
                checks[retried[r]] = Merged(checks[retried[r]], rechecked[r]);
            }
        }

        List<int> Retried() => [.. Enumerable.Range(0, checks.Count).Where(i => checks[i].Failures.Keys.Any(Retries))];

        var sources = new List<GeneratedTest>();
        for (var i = 0; i < classes.Count; i++)
        {
            var (testClass, failed, warned, target) = (checks[i].Class, checks[i].Failures, checks[i].Warnings, bound[i].Target);
            foreach (var test in testClass.Cases.Where(failed.ContainsKey))
            {
                // A tag or [] whose place stays open after the claim's typed inputs and outcome fix what they can can't
                // be written as C#, whatever C# says first, so the claim is refused for that, in claim terms; any other
                // claim's error is C#'s own.
                if (failed[test].Id == ClaimDiagnostics.Unpinned)
                {
                    diagnostics.Add(new ClaimDiagnostic(
                        ClaimDiagnostics.Unpinned,
                        !pending.Claims[test.Spot].Exact
                            ? $"'{test.DisplayName}' {(failed[test].Message.Length == 0 ? "never calls" : $"calls {failed[test].Message}, never")} {target.Display}: a claim exercises its documented member; write it as a call of {target.Name}"
                            : failed[test].Message.Length == 0
                            ? $"'{test.DisplayName}' applies no conversion, not {target.Display}: its value is already what the operator gives; give a value of the type the operator takes"
                            : target.Kind == DocMemberKind.Property
                            ? $"'{test.DisplayName}' reads {failed[test].Message}, never {target.Display}: a claim on a property reads it; write it as the property of a value, such as x -- {target.Name}"
                            : target.Kind == DocMemberKind.Operator
                            ? $"'{test.DisplayName}' runs {failed[test].Message}, not {target.Display}: a claim on an operator runs it; write it as the operator applied to operands of the types it takes"
                            : $"'{test.DisplayName}' calls {failed[test].Message}, not {target.Display}: C# picks that overload for these arguments whatever types the call writes; give arguments only {target.Display} takes",
                        test.Spot));
                    continue;
                }

                diagnostics.Add(pending.Claims[test.Spot].OpenBare is { } bare
                    ? new ClaimDiagnostic(
                        ClaimDiagnostics.UnfixedType,
                        $"'{test.DisplayName}' never says what type {bare} is, so {target.Display} has nothing to take its type arguments from; give the input a value of the type it means, such as [1] or Some(1)",
                        test.Spot)
                    : new ClaimDiagnostic(
                        ClaimDiagnostics.DoesNotBind,
                        $"'{test.DisplayName}' does not compile against {target.Display}: {failed[test].Message}",
                        test.Spot));
            }

            // A claim that compiles with a warning the binder maps is reported once, at the claim, and that warning is
            // disabled around its body alone.
            foreach (var test in testClass.Cases)
            {
                foreach (var projection in failed.ContainsKey(test) ? [] : pending.Claims[test.Spot].Projected)
                {
                    pending.Projected.Add(projection);
                }
            }

            var kept = testClass.Cases.Where(c => !failed.ContainsKey(c)).Select(c => Warned(c, warned, diagnostics)).ToList();
            if (kept.Count > 0)
            {
                var keptClass = testClass with { Cases = EquatableArray.From(kept) };
                sources.Add(new GeneratedTest(Hint(keptClass), failed.Count == 0 && warned.Count == 0 && checks[i].Text is { } checkedText ? checkedText : Text(keptClass, emitter, pending, []).Text));
            }
        }

        return new BindResult(EquatableArray.From(sources), EquatableArray.From(diagnostics));
    }

    /// <summary>
    /// The class with its retried claims, checked alone in <paramref name="retried"/>, in their places: what C# said of
    /// each replaces what it said of that claim before, and the class's source is written again at the end.
    /// </summary>
    private static ClassCheck Merged(ClassCheck check, ClassCheck retried)
    {
        var again = retried.Class.Cases.ToDictionary(test => test.Spot);
        bool Kept(TestCase test) => !again.ContainsKey(test.Spot);
        return new ClassCheck(
            check.Class with { Cases = EquatableArray.From(check.Class.Cases.Select(test => again.TryGetValue(test.Spot, out var next) ? next : test).ToList()) },
            null,
            check.Failures.Where(failure => Kept(failure.Key)).Concat(retried.Failures).ToDictionary(failure => failure.Key, failure => failure.Value),
            check.Warnings.Where(warning => Kept(warning.Key)).Concat(retried.Warnings).ToDictionary(warning => warning.Key, warning => warning.Value));
    }

    /// <summary>
    /// The closed types of the generic projections' types a claim compares, as far as the claim's typing closes them:
    /// the documented member's result, awaited, and the outcome's type, and each type within one (a type argument, an
    /// array's elements).
    /// </summary>
    private static (List<Projection> Projected, bool Asks) Projected(ClaimTyping typing, Expr? outcome, IReadOnlyList<GenericProjection> generics)
    {
        var projected = new List<Projection>();
        var returned = typing.Result is { } result ? ClaimTyping.Awaited(result) ?? result : null;
        var closed = returned is null ? null : typing.Closed(returned);
        foreach (var type in new[] { closed, outcome is null ? null : typing.TypeOf(outcome) }.OfType<ITypeSymbol>())
        {
            Collect(type, generics, projected);
        }

        // A result the typing leaves open that names a projected type is C#'s to close: the compile check asks it.
        var open = new List<Projection>();
        if (returned is not null && closed is null)
        {
            Collect(returned, generics, open);
        }

        return (projected, open.Count > 0);
    }

    /// <summary>
    /// The closed types of the generic projections' types each claim of the class that compiled compares, when its
    /// typing left them open: each type a ClaimCheck call is given (Of's, GivesEqual's two), and each type within one.
    /// </summary>
    private static void Closed(SemanticModel model, TestClass testClass, Dictionary<TestCase, (string Id, string Message)> failed, Pending pending, CancellationToken cancellationToken)
    {
        var asked = testClass.Cases.Where(test => !failed.ContainsKey(test) && pending.Claims[test.Spot].Asks).ToList();
        if (asked.Count == 0)
        {
            return;
        }

        foreach (var call in model.SyntaxTree.GetRoot(cancellationToken).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>())
        {
            var at = call.GetLocation().GetMappedLineSpan();
            if (call.Expression is Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax { Expression: var on } && $"{on}." == Check
                && asked.FirstOrDefault(c => c.Spot.Path == at.Path && c.Spot.Line == at.StartLinePosition.Line + 1) is { } test
                && model.GetSymbolInfo(call, cancellationToken).Symbol is IMethodSymbol check)
            {
                foreach (var argument in check.TypeArguments)
                {
                    Collect(argument, pending.Generics, pending.Projected);
                }
            }
        }
    }

    /// <summary>
    /// Each claim of the class that compiled but never exercises its documented member, failed as PM0531 with what it
    /// calls instead: one that calls another member (Sum under Add), or, where C# can bind another member as written, one
    /// whose checked call binds another overload, whose parameters, its type arguments written, are no less specific
    /// for the arguments, which no cast can make C# pass over.
    /// </summary>
    private static void Unpinned(SemanticModel model, TestClass testClass, Dictionary<TestCase, (string Id, string Message)> failed, Pending pending, CancellationToken cancellationToken)
    {
        var pinned = testClass.Cases.Where(test => !failed.ContainsKey(test)).ToList();
        // A pinned claim's first check is its call's; its body is one expression, the call.
        foreach (var call in model.SyntaxTree.GetRoot(cancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var at = call.GetLocation().GetMappedLineSpan();
            var test = pinned.FirstOrDefault(c => c.Spot.Path == at.Path && c.Spot.Line == at.StartLinePosition.Line + 1);
            if (test is null || call.Expression is not MemberAccessExpressionSyntax { Expression: var on } || $"{on}." != Check)
            {
                continue;
            }

            // The member the call binds, written as a call or a cast (a cast binds the conversion it applies, or none).
            _ = pinned.Remove(test);
            var body = call.ArgumentList.Arguments.Select(argument => argument.Expression).OfType<LambdaExpressionSyntax>().First().ExpressionBody!;
            while (body is ParenthesizedExpressionSyntax parenthesized)
            {
                body = parenthesized.Expression;
            }

            // The bound member as constructed (IComparable<Circle>.CompareTo) finds its implementation; its definition names it.
            var bound = model.GetSymbolInfo(body, cancellationToken).Symbol;
            var called = bound?.OriginalDefinition;
            var pins = pending.Claims[test.Spot].Pins;
            var documented = new Lazy<ISymbol?>(() => Documented(pins, model.Compilation));
            if (pins.StartsWith("P:", StringComparison.Ordinal) || !pending.Claims[test.Spot].Exact)
            {
                // A claim exercises its documented member somewhere in its call (Date.Min.PlusDays(1) reads Min); one that
                // never does (Sum(a, b) under Add, Other.Add(a, b) under Day.Add) passes without it.
                // The call itself is usually the member; otherwise only a name spelled as the member, a construction or an
                // element access can bind it, so only those are bound.
                var named = pending.Claims[test.Spot].Named;
                if (!Exercises(bound, pins, documented) && !body.DescendantNodesAndSelf()
                    .Where(node => node is BaseObjectCreationExpressionSyntax or ElementAccessExpressionSyntax || (node is SimpleNameSyntax name && name.Identifier.ValueText == named))
                    .Any(node => Exercises(model.GetSymbolInfo(node, cancellationToken).Symbol, pins, documented)))
                {
                    failed[test] = (ClaimDiagnostics.Unpinned, called?.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)
                        ?? (pending.Claims[test.Spot].Exact ? body.ToString() : ""));
                }
            }
            else if (called is null)
            {
                failed[test] = (ClaimDiagnostics.Unpinned, "");
            }
            else if (!Exercises(bound, pins, documented))
            {
                failed[test] = (ClaimDiagnostics.Unpinned, called.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat));
            }
        }
    }

    /// <summary>
    /// Whether a call of <paramref name="called"/> exercises the member documented as <paramref name="pins"/>: it is that
    /// member, or one C# dispatches between it and: an override along the chain, or an interface member and its
    /// implementation, either way round (a claim on Base.F calling Derived.F, or on an explicit IShape.G calling IShape.G).
    /// </summary>
    private static bool Exercises(ISymbol? called, string pins, Lazy<ISymbol?> documentedSymbol)
    {
        // Only a member is exercised: a name that binds a type or a namespace (Day in new Day(3)) never is.
        if (called is not (IMethodSymbol or IPropertySymbol or IFieldSymbol))
        {
            return false;
        }

        for (var member = called; member is not null; member = Overridden(member))
        {
            if (member.OriginalDefinition.GetDocumentationCommentId() == pins
                || member.ContainingType.AllInterfaces.SelectMany(face => face.GetMembers())
                    .Any(face => face.OriginalDefinition.GetDocumentationCommentId() == pins
                        && SymbolEqualityComparer.Default.Equals(member.ContainingType.FindImplementationForInterfaceMember(face)?.OriginalDefinition, member.OriginalDefinition)))
            {
                return true;
            }
        }

        // The documented member overrides or implements what the claim calls: a receiver typed as the base or interface.
        var documented = documentedSymbol.Value;
        if (documented is not null && called.ContainingType.TypeKind == Microsoft.CodeAnalysis.TypeKind.Interface)
        {
            return SymbolEqualityComparer.Default.Equals(documented.ContainingType.FindImplementationForInterfaceMember(called), documented);
        }

        for (var member = documented; member is not null; member = Overridden(member))
        {
            if (SymbolEqualityComparer.Default.Equals(member.OriginalDefinition, called.OriginalDefinition))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The member a doc ID names. Roslyn can't read back a generic explicit implementation's ID
    /// (<c>M:Lib.Circle.System#IComparable{Lib#Circle}#CompareTo(Lib.Circle)</c>), so its type's members are searched; the
    /// type's own ID, everything before the member's name, always reads back, as the member came from this compilation.
    /// </summary>
    private static ISymbol? Documented(string pins, Compilation compilation) =>
        DocumentationCommentId.GetFirstSymbolForDeclarationId(pins, compilation)
            ?? ((INamespaceOrTypeSymbol)DocumentationCommentId.GetFirstSymbolForDeclarationId("T:" + pins.Substring(2, pins.Split('(')[0].LastIndexOf('.') - 2), compilation)!)
                .GetMembers().FirstOrDefault(member => member.GetDocumentationCommentId() == pins);

    private static ISymbol? Overridden(ISymbol member) => member switch
    {
        IMethodSymbol method => method.OverriddenMethod,
        IPropertySymbol property => property.OverriddenProperty,
        _ => null,
    };

    private static void Collect(ITypeSymbol type, IReadOnlyList<GenericProjection> generics, List<Projection> into)
    {
        if (type is IArrayTypeSymbol array)
        {
            Collect(array.ElementType, generics, into);
        }
        else if (type is INamedTypeSymbol named)
        {
            if (generics.FirstOrDefault(generic => SymbolEqualityComparer.Default.Equals(generic.Definition, named.OriginalDefinition)) is { } projection)
            {
                // Its type arguments written out: a closed projection of the same name would be C#'s pick for the type.
                into.Add(new Projection(ClaimScope.Display(named), $"{projection.Method}<{string.Join(", ", named.TypeArguments.Select(ClaimScope.Display))}>"));
            }

            foreach (var argument in named.TypeArguments)
            {
                Collect(argument, generics, into);
            }
        }
    }

    /// <summary>The claim, its mapped warnings each reported as a PM0528 at the claim and silenced in its body.</summary>
    private static TestCase Warned(TestCase test, Dictionary<TestCase, List<(string Id, string Message)>> warnings, List<ClaimDiagnostic> diagnostics)
    {
        if (!warnings.TryGetValue(test, out var warned))
        {
            return test;
        }

        foreach (var (id, message) in warned)
        {
            diagnostics.Add(new ClaimDiagnostic(ClaimDiagnostics.CompilesWithWarning, $"'{test.DisplayName}' compiles with C#'s warning {id}: {message}", test.Spot));
        }

        return test with { Silenced = EquatableArray.From(warned.Select(warning => warning.Id).ToList()) };
    }

    /// <summary>
    /// The C# warnings a claim's body can give that the binder maps to the claim: a member marked obsolete (CS0612,
    /// CS0618). Claims are emitted with nullable annotations off, so no CS86xx arises in one. Any other warning is C#'s
    /// own, and reaches the user as it is.
    /// </summary>
    private static readonly HashSet<string> Mapped = new(StringComparer.Ordinal) { "CS0612", "CS0618" };

    /// <summary>
    /// Each class's source, the claims in it that don't compile, each with the first error C# gives, and the claims that
    /// compile with mapped warnings, each code once.
    /// </summary>
    private static List<ClassCheck> CompileCheck(
        Compilation compilation,
        List<TestClass> classes,
        XunitV3Emitter emitter,
        Pending pending,
        CSharpParseOptions options,
        CancellationToken cancellationToken)
    {
        var regions = classes.Select(_ => new List<(int Start, int End, TestCase Case)>()).ToList();
        var texts = classes.Select((c, i) => Text(c, emitter, pending, regions[i]).Text).ToList();
        var trees = classes.Select((c, i) => CSharpSyntaxTree.ParseText(texts[i], options, path: Hint(c), encoding: Encoding.UTF8, cancellationToken: cancellationToken)).ToList();
        var checking = compilation.AddSyntaxTrees(trees);
        var checks = new List<ClassCheck>();
        for (var i = 0; i < classes.Count; i++)
        {
            var failed = new Dictionary<TestCase, (string Id, string Message)>();
            var warned = new Dictionary<TestCase, List<(string Id, string Message)>>();

            // C# reports a claim's errors in no fixed order when they share a place, so the first is chosen by place,
            // code and message: a claim's PM0524 names the same error on every build.
            var model = checking.GetSemanticModel(trees[i]);
            var all = model.GetDiagnostics(cancellationToken: cancellationToken)
                .OrderBy(d => d.Location.SourceSpan.Start)
                .ThenBy(d => d.Id, StringComparer.Ordinal)
                .ThenBy(d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal)
                .ToList();
            foreach (var warning in all.Where(d => d.Severity == DiagnosticSeverity.Warning && Mapped.Contains(d.Id)))
            {
                // Only a warning in a claim's own body, at its doc line; a fake's text is the generator's.
                var at = warning.Location.GetMappedLineSpan();
                if (classes[i].Cases.FirstOrDefault(c => c.Spot.Path == at.Path && c.Spot.Line == at.StartLinePosition.Line + 1) is { } test)
                {
                    var list = warned.TryGetValue(test, out var known) ? known : warned[test] = [];
                    if (!list.Any(seen => seen.Id == warning.Id))
                    {
                        list.Add((warning.Id, warning.GetMessage(System.Globalization.CultureInfo.InvariantCulture)));
                    }
                }
            }

            foreach (var error in all.Where(d => d.Severity == DiagnosticSeverity.Error))
            {
                // An error in a claim's code maps to its doc line; one in a fake it generated is in that fake's text.
                var at = error.Location.GetMappedLineSpan();
                var start = error.Location.SourceSpan.Start;
                var test = classes[i].Cases.FirstOrDefault(c => c.Spot.Path == at.Path && c.Spot.Line == at.StartLinePosition.Line + 1)
                    ?? regions[i].FirstOrDefault(region => start >= region.Start && start < region.End).Case;
                if (test is not null && !failed.ContainsKey(test))
                {
                    failed[test] = (error.Id, error.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
                    Placed(trees[i], error, test, pending);
                }
            }

            if (pending.Generics.Count > 0)
            {
                Closed(model, classes[i], failed, pending, cancellationToken);
            }

            Unpinned(model, classes[i], failed, pending, cancellationToken);

            checks.Add(new ClassCheck(classes[i], texts[i], failed, warned));
        }

        return checks;
    }

    /// <summary>The errors C# gives a double where a place needs another number type: an argument, a conversion, an assignment.</summary>
    private static readonly HashSet<string> Narrowed = new(StringComparer.Ordinal) { "CS1503", "CS0030", "CS0266", "CS0664" };

    /// <summary>A conversion C# refuses to one of .NET's own number types, which takes no fractional literal.</summary>
    private static readonly System.Text.RegularExpressions.Regex BuiltInNumber = new(
        "to '(sbyte|byte|short|ushort|int|uint|long|ulong|char|double|nint|nuint)\\??'", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));

    /// <summary>
    /// A number literal takes its place's type: when C# refuses the one fractional literal an error points at, as a
    /// double where a decimal or a float goes, the claim is tried next with that literal written for the place
    /// (<c>Money(2.5)</c> as <c>Money(2.5m)</c>), from the claim's own digits, one literal at a time. A literal the place
    /// can't hold exactly, out of its range or past its precision, is left as it is, and C#'s error names the place.
    /// </summary>
    private static void Placed(SyntaxTree tree, Microsoft.CodeAnalysis.Diagnostic error, TestCase test, Pending pending)
    {
        var message = error.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        var literals = Narrowed.Contains(error.Id)
            ? tree.GetRoot().FindNode(error.Location.SourceSpan).DescendantNodesAndSelf()
                .OfType<LiteralExpressionSyntax>().Where(literal => literal.Token.Value is double).ToList()
            : [];
        // C# names a decimal or float place; a conversion to a type of the claim's own (Money from 2.5) is tried as a
        // decimal, and one to another of .NET's numbers (5.0 at an int) is not a place a fractional literal fits.
        var suffix = message.Contains("to 'float'") ? "f"
            : message.Contains("to 'decimal'") || (error.Id is "CS0030" or "CS0266" && !BuiltInNumber.IsMatch(message)) ? "m"
            : null;
        if (suffix is null || literals.Count != 1 || !Holds(literals[0].Token.Text, suffix))
        {
            return;
        }

        // The literal's place among the body's literals of the same text, found again in the body's code.
        var literal = literals[0].Token;
        var method = literals[0].Ancestors().OfType<MethodDeclarationSyntax>().First();
        var before = method.DescendantTokens().Count(token => token.Text == literal.Text && token.SpanStart < literal.SpanStart);
        var candidates = pending.Claims[test.Spot];
        var code = test.Body[0].Code;
        var at = System.Text.RegularExpressions.Regex.Matches(code, $@"(?<![\w.]){System.Text.RegularExpressions.Regex.Escape(literal.Text)}(?![\w.])")[before].Index + literal.Text.Length;
        var next = candidates.Bodies.ToList().IndexOf(code) + 1;
        pending.Claims[test.Spot] = candidates with { Bodies = [.. candidates.Bodies.Take(next), code.Insert(at, suffix), .. candidates.Bodies.Skip(next)] };
    }

    /// <summary>
    /// Whether a fractional literal's digits fit a decimal (<c>m</c>: in range, at most 28 significant digits) or a float
    /// (<c>f</c>: its shortest float form the same digits).
    /// </summary>
    private static bool Holds(string digits, string suffix)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var mantissa = digits.Split('e', 'E')[0].Replace(".", "").TrimStart('0');
        return suffix == "m"
            ? decimal.TryParse(digits, System.Globalization.NumberStyles.Float, invariant, out _) && mantissa.Length <= 28
            : float.Parse(digits, invariant).ToString("R", invariant) == double.Parse(digits, invariant).ToString("R", invariant);
    }

    /// <summary>The class's source, then each of its claims' fakes, whose places in the text are added to <paramref name="regions"/>.</summary>
    private static (string Text, int Length) Text(TestClass testClass, XunitV3Emitter emitter, Pending pending, List<(int Start, int End, TestCase Case)> regions)
    {
        var text = new StringBuilder(emitter.Emit(testClass));
        foreach (var test in testClass.Cases)
        {
            foreach (var fake in pending.Claims[test.Spot].Fakes)
            {
                regions.Add((text.Length, text.Length + fake.Length, test));
                _ = text.Append(fake);
            }
        }

        return (text.ToString(), text.Length);
    }

    /// <summary>
    /// Registers each projection when the test assembly loads, before any test compares a value. A lambda, so a
    /// projection that returns a value type is boxed.
    /// </summary>
    private static string Projections(IReadOnlyList<Projection> projections) =>
        "// <auto-generated/>\n#nullable disable\n\nnamespace " + Namespace + "\n{\n    internal static class ClaimProjectionsRegistration\n    {\n"
        + "        [global::System.Runtime.CompilerServices.ModuleInitializer]\n        internal static void Register()\n        {\n"
        + string.Concat(projections.Select(projection =>
            $"            global::Proofmark.Testing.ClaimProjections.Register<{projection.Type}>(value => {projection.Method}(value));\n"))
        + "        }\n    }\n}\n";

    private static string Hint(TestClass testClass) => $"{testClass.Namespace}.{testClass.Name}.g.cs";

    private static IEnumerable<string> Usings(DocTarget target) =>
        target.Namespace.Length == 0 ? ["System"] : ["System", target.Namespace];

    /// <summary>A class name for the member's tests, unique in the run: <c>Calc_Add_Claims</c>, then <c>Calc_Add_Claims2</c>.</summary>
    private static string ClassName(DocTarget target, HashSet<string> taken)
    {
        var type = target.Type.Replace("global::", "");
        type = type.Substring(type.LastIndexOf('.') + 1);
        var stem = Identifier($"{type}_{target.Name}") + "_Claims";
        var name = stem;
        for (var n = 2; !taken.Add(name); n++)
        {
            name = stem + n;
        }

        return name;
    }

    private static string Identifier(string text)
    {
        var name = new StringBuilder();
        foreach (var c in text)
        {
            _ = name.Append(char.IsLetterOrDigit(c) ? c : '_');
        }

        return name.ToString();
    }

    /// <summary>Where a block position is in the source: its doc line, and the column the decoded text maps back to.</summary>
    /// <summary>A claim's prose notes, as written.</summary>
    private static IReadOnlyList<string> Prose(Claim claim) => [.. claim.Notes.OfType<ProseNote>().Select(note => note.Text.Text)];

    private static SourceSpot Spot(DocBlock block, Position position)
    {
        var line = block.Lines[Math.Min(position.Line, block.Lines.Count) - 1];
        return line.Spot with { Column = line.SourceColumn(position.Column - 1) };
    }

    /// <summary>Where an offset into the block's joined text is in the source.</summary>
    private static SourceSpot Spot(DocBlock block, string text, int offset)
    {
        var line = 1;
        var start = 0;
        for (var i = 0; i < offset && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                start = i + 1;
            }
        }

        return Spot(block, new Position(line, offset - start + 1));
    }
}

/// <summary>A generated test file: its hint name and its source.</summary>
/// <param name="Hint">The hint name, unique in the run.</param>
/// <param name="Source">The C# source.</param>
internal sealed record GeneratedTest(string Hint, string Source);

/// <summary>
/// What binding keeps aside for the compile check: the compilation and its wirings, and each claim's candidates, by the
/// claim's place.
/// </summary>
internal sealed class Pending(Compilation compilation, IReadOnlyList<WiringModel> wirings)
{
    public Compilation Compilation { get; } = compilation;

    public IReadOnlyList<WiringModel> Wirings { get; } = wirings;

    /// <summary>Each claim that lowered, by its place: what the compile check tries for it. Every bound test has one.</summary>
    public Dictionary<SourceSpot, ClaimCandidates> Claims { get; } = [];

    /// <summary>The generic projections, each registered for the closed types of it the kept claims compare.</summary>
    public IReadOnlyList<GenericProjection> Generics { get; init; } = [];

    /// <summary>Whether each claim reports how long it took to bind, PM0539: the build set ProofmarkTimings=true.</summary>
    public bool Timed { get; init; }

    /// <summary>Each closed type of a generic projection's type a kept claim compares, with the projection.</summary>
    public List<Projection> Projected { get; } = [];

    /// <summary>How many claims composed a wiring so far, which numbers their fakes.</summary>
    public int Composed { get; set; }
}

/// <summary>A block's definitions: those that parsed, the names of those that did not, and each name's doc line.</summary>
/// <param name="Definitions">The definitions that parsed, by name; the first of a name.</param>
/// <param name="Refused">The names of the definitions that did not parse.</param>
/// <param name="Lines">The doc line of each name's first definition.</param>
internal sealed record BlockDefinitions(IReadOnlyDictionary<string, ClaimText> Definitions, IReadOnlyCollection<string> Refused, IReadOnlyDictionary<string, int> Lines);

/// <summary>
/// What the compile check can try for one claim: the bodies its test can take, in the order they are tried (as the
/// call's type, compared as any type, then each with the bare inputs given their places' types), the fakes it
/// generated, and the bare input in an open place a PM0527 names.
/// </summary>
/// <param name="Bodies">The test's bodies, the first tried first; never empty.</param>
/// <param name="Fakes">Each fake's source.</param>
/// <param name="OpenBare">The bare input whose place has a type argument the claim never fixes; null for none.</param>
internal sealed record ClaimCandidates(IReadOnlyList<string> Bodies, IReadOnlyList<string> Fakes, string? OpenBare)
{
    /// <summary>The closed types of the generic projections' types the claim compares, as its typing closes them.</summary>
    public IReadOnlyList<Projection> Projected { get; init; } = [];

    /// <summary>Whether its typing leaves open a result that names a projected type, for the compile check to ask C#.</summary>
    public bool Asks { get; init; }

    /// <summary>The doc ID of the claim's documented member, which its checked call must exercise.</summary>
    public string Pins { get; init; } = "";

    /// <summary>The member's name in a claim, so the check binds only the names that could call it.</summary>
    public string Named { get; init; } = "";

    /// <summary>
    /// Whether the checked call itself must bind the member (an overload, an extension, a generic member, a conversion or
    /// an operator, which C# can bind to another member as written), rather than only use it somewhere.
    /// </summary>
    public bool Exact { get; init; }
}

/// <summary>
/// One class compiled: its tests as checked, its source (null once some of its claims were checked again alone), the
/// claims C# refused, and those it warned on.
/// </summary>
internal sealed record ClassCheck(
    TestClass Class,
    string? Text,
    Dictionary<TestCase, (string Id, string Message)> Failures,
    Dictionary<TestCase, List<(string Id, string Message)>> Warnings);

/// <summary>What binding a compilation's claims produced: the test files, and a diagnostic for every claim left out.</summary>
/// <param name="Tests">The generated test files.</param>
/// <param name="Diagnostics">Every diagnostic, in member order.</param>
internal sealed record BindResult(EquatableArray<GeneratedTest> Tests, EquatableArray<ClaimDiagnostic> Diagnostics)
{
    /// <summary>Nothing generated, nothing reported.</summary>
    public static BindResult Empty { get; } = new(EquatableArray<GeneratedTest>.Empty, EquatableArray<ClaimDiagnostic>.Empty);
}
