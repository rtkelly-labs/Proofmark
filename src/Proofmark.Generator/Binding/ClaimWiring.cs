using System.Text;
using Microsoft.CodeAnalysis;
using Proofmark.Claims;
using Proofmark.Expressions;
using Proofmark.Generator.Emit;
using Proofmark.Generator.Fakes;
using Proofmark.Generator.Model;
using Proofmark.Generator.Wiring;

namespace Proofmark.Generator.Binding;

/// <summary>
/// What a claim that names scenario names runs before and after its check: the project's <c>[ProofmarkWiring]</c>
/// class makes the real collaborators, a fake is generated for each unwired one from the claim's exact Givens, and a
/// <c>(_payments.Charge not called)</c> note checks the fake's calls.
/// </summary>
/// <remarks>
/// <code>
/// _orders.Place("tea", "card") --> "out of stock"    given _inventory.Stock("tea") == 0    (_payments.Charge not called)
///   ──▶ var _inventory = new Fake0_inventory(); var _payments = new Fake0_payments();
///       var _orders = wiring.Orders(_payments, _inventory);
///       await ClaimCheck.Of(() => _orders.Place("tea", "card")).Gives(…, () => "out of stock");
///       _payments.Calls.NotCalled("Charge"); _inventory.Calls.Verify(); _payments.Calls.Verify();
/// </code>
/// </remarks>
internal static class ClaimWiring
{
    /// <summary>The scenario names the claim uses (identifiers that start with <c>_</c>), in order of first use.</summary>
    public static List<string> Names(Claim claim)
    {
        var names = new List<string>();
        foreach (var input in claim.When.Inputs)
        {
            Collect(input.Value.Expression, names);
        }

        Collect(claim.When.Operation.Expression, names);
        Collect(claim.Then[0].Text.Expression, names);
        foreach (var given in claim.Given)
        {
            Collect(given.Text.Expression, names);
        }

        foreach (var note in claim.Notes.OfType<NotCalledNote>())
        {
            Collect(note.Callee.Expression, names);
        }

        return names;
    }

    /// <summary>
    /// Composes the claim from <paramref name="wiring"/>; null when it can't be, with why in
    /// <paramref name="diagnostics"/> (or the lowering's failure, for the caller to report).
    /// </summary>
    public static ClaimSetup? Compose(
        Claim claim,
        IReadOnlyList<string> names,
        WiringModel wiring,
        Compilation compilation,
        ClaimLowering lowering,
        SourceSpot spot,
        int index,
        List<ClaimDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        var conditions = new List<Condition>();
        foreach (var given in claim.Given)
        {
            if (given is not GivenCondition { Name: null } condition || Exact(condition) is not { } exact)
            {
                diagnostics.Add(new ClaimDiagnostic(
                    ClaimDiagnostics.NotRunYet,
                    $"'given {given.Text.Text}' is not an exact condition on a fake, such as given _inventory.Stock(\"tea\") == 0",
                    spot));
                return null;
            }

            conditions.Add(exact);
        }

        var plan = WiringPlan.Resolve(wiring, names, [.. conditions.Select(condition => condition.Name).Distinct(StringComparer.Ordinal)], spot);
        if (plan.Diagnostics.Count > 0)
        {
            diagnostics.Add(From(plan.Diagnostics[0]));
            return null;
        }

        lowering.Scenario(names);
        var fakeTypes = new Dictionary<string, string>(StringComparer.Ordinal);
        var fakes = new List<string>();
        // Each unwired collaborator's interface, from the wiring class's own parameters: its text names a generic
        // (IRepo<int>) or a nested (Outer.IClock) interface, which no metadata name could.
        var simple = wiring.TypeName.Substring(wiring.TypeName.LastIndexOf('.') + 1);
        var parameters = compilation.GetSymbolsWithName(simple, SymbolFilter.Type, cancellationToken)
            .OfType<INamedTypeSymbol>()
            .Where(type => WiringText.Code(type) == wiring.TypeName)
            .SelectMany(type => type.GetMembers().OfType<IMethodSymbol>())
            .SelectMany(method => method.Parameters)
            .ToList();
        foreach (var step in plan.Steps.Where(step => step.Method is null))
        {
            if (parameters.Select(parameter => parameter.Type).FirstOrDefault(type => WiringText.Service(type) == step.Service) is not INamedTypeSymbol service)
            {
                diagnostics.Add(new ClaimDiagnostic(
                    WiringDiagnostics.Unresolved,
                    $"{wiring.Name} takes {step.Name} as {step.Service.Substring("global::".Length)}, which this test project can't find; build the wiring class in it",
                    spot));
                return null;
            }

            var shape = FakeShape.Read(service, step.Name, cancellationToken);
            var answers = new List<FakeAnswer>();
            foreach (var condition in conditions.Where(condition => condition.Name == step.Name))
            {
                var member = shape.Members.FirstOrDefault(member => member.Name == condition.Member
                    && (condition.Arguments is null
                        ? member.Accessor == FakeAccessor.Get
                        : member.Accessor == FakeAccessor.Method && member.Parameters.Count == condition.Arguments.Count));
                if (member is null)
                {
                    diagnostics.Add(new ClaimDiagnostic(
                        ClaimDiagnostics.UnknownName,
                        $"'{condition.Member}' is not a member of {WiringText.Display(service)} that takes {Count(condition.Arguments?.Count ?? 0, "argument")}",
                        spot));
                    return null;
                }

                var arguments = (condition.Arguments ?? []).Select(argument => lowering.Untyped(argument, condition.Offset) ?? "").ToList();
                if (lowering.Untyped(condition.Value, condition.Offset) is not { } value || lowering.Failure is not null)
                {
                    return null;
                }

                answers.Add(new FakeAnswer(member, EquatableArray.From(arguments), value, condition.Call, condition.Value.ToString(), spot));
            }

            var type = $"Fake{index}{step.Name}";
            var output = FakeEmitter.Emit(new FakeSpec(ClaimBinder.Namespace, type, step.Name, shape, EquatableArray.From(answers)));
            if (output.Source is null)
            {
                diagnostics.Add(From(output.Diagnostics[0], spot));
                return null;
            }

            fakes.Add(output.Source);
            fakeTypes[step.Name] = type;
        }

        var after = new StringBuilder();
        var checkedNotes = new HashSet<NotCalledNote>();
        foreach (var note in claim.Notes.OfType<NotCalledNote>())
        {
            if (note.Callee.Expression is SelectExpr { IsTest: false, Operand: IdentifierExpr { Name: var name }, Field: var member } && fakeTypes.ContainsKey(name))
            {
                _ = after.Append(name).Append(".Calls.NotCalled(").Append(XunitV3Emitter.Literal(member)).Append(");\n");
                _ = checkedNotes.Add(note);
            }
        }

        _ = after.Append(plan.EmitVerify());
        return new ClaimSetup(plan.Emit(wiring, name => fakeTypes[name]).Replace("\r\n", "\n"), after.ToString(), fakes, checkedNotes);
    }

    /// <summary>A fake member in a referenced assembly has no source. Point at the claim that needs the fake.</summary>
    public static ClaimDiagnostic From(WiringDiagnostic diagnostic, SourceSpot? claim = null) =>
        new(diagnostic.Id, diagnostic.Message, diagnostic.Spot is { } spot
            ? new SourceSpot(spot.Path, spot.Lines.Start.Line + 1, spot.Lines.Start.Character + 1)
            : claim!);

    /// <summary><c>_inventory.Stock("tea") == 0</c>, or <c>_clock.Now == noon</c>; null for any other Given.</summary>
    private static Condition? Exact(GivenCondition given)
    {
        if (given.Text.Expression is not CallExpr { Target: null, Function: Operators.Equal } equal)
        {
            return null;
        }

        var (subject, value) = (equal.Arguments[0], equal.Arguments[1]);
        return subject switch
        {
            CallExpr { Target: IdentifierExpr fake, Names.Count: 0 } call when IsScenarioName(fake.Name)
                => new Condition(fake.Name, call.Function, call.Arguments, value, $"{call.Function}({string.Join(", ", call.Arguments)})", given.Text.Span.Start),
            SelectExpr { IsTest: false, Operand: IdentifierExpr fake } select when IsScenarioName(fake.Name)
                => new Condition(fake.Name, select.Field, null, value, select.Field, given.Text.Span.Start),
            _ => null,
        };
    }

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    private static bool IsScenarioName(string name) => name.Length > 1 && name[0] == '_';

    private static void Collect(Expr? expression, List<string> names)
    {
        switch (expression)
        {
            case IdentifierExpr identifier when IsScenarioName(identifier.Name) && !names.Contains(identifier.Name):
                names.Add(identifier.Name);
                break;
            case SelectExpr select:
                Collect(select.Operand, names);
                break;
            case CallExpr call:
                Collect(call.Target, names);
                call.Arguments.ToList().ForEach(argument => Collect(argument, names));
                break;
            case ListExpr list:
                list.Elements.ToList().ForEach(element => Collect(element, names));
                break;
            case MapExpr map:
                map.Entries.ToList().ForEach(entry =>
                {
                    Collect(entry.Key, names);
                    Collect(entry.Value, names);
                });
                break;
            case ComprehensionExpr comprehension:
                Collect(comprehension.Macro, names);
                break;
            case LambdaExpr lambda:
                Collect(lambda.Body, names);
                break;
        }
    }

    /// <summary>An exact Given: the fake, its member, the arguments (null for a property) and the value it gives.</summary>
    private sealed record Condition(string Name, string Member, IReadOnlyList<Expr>? Arguments, Expr Value, string Call, int Offset);
}

/// <summary>What a wired claim runs before its check and after it, the fakes it needs, and the notes it checks.</summary>
/// <param name="Before">The composition: <c>var _orders = wiring.Orders(_payments);</c>.</param>
/// <param name="After">The not-called checks and each fake's verification.</param>
/// <param name="Fakes">Each generated fake's source.</param>
/// <param name="Checked">The not-called notes the fakes check.</param>
internal sealed record ClaimSetup(string Before, string After, IReadOnlyList<string> Fakes, IReadOnlyCollection<NotCalledNote> Checked);
