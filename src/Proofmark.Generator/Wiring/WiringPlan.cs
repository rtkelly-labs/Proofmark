using System.Text;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.Wiring;

/// <summary>One step of a scenario's composition: make a fake, or call a wiring method.</summary>
/// <param name="Name">The scenario name the step defines: <c>_orders</c>.</param>
/// <param name="Service">The interface it provides: <c>global::Shop.IOrders</c>.</param>
/// <param name="Method">The wiring method to call, or <see langword="null"/> for a fake.</param>
/// <param name="IsStatic">Whether the wiring method is static.</param>
/// <param name="Arguments">The scenario names passed to the wiring method, in order.</param>
internal sealed record WiringStep(string Name, string Service, string? Method, bool IsStatic, EquatableArray<string> Arguments);

/// <summary>
/// How one scenario is composed from a wiring: fakes for the unwired interfaces it names, then the wiring methods
/// it needs, each after what it takes.
/// </summary>
/// <remarks>
/// <code>
/// OrdersWiring { IOrders Orders(IPayments payments) } and a scenario naming _orders and _payments
///   ──▶ var _payments = new PaymentsFake(); var _orders = wiring.Orders(_payments);
/// OrdersWiring { IOrders Orders(IClock clock) } and a scenario naming only _orders
///   ──▶ PM0803 OrdersWiring.Orders needs an IClock; wire one, or name it in a Given so it is faked
/// </code>
/// </remarks>
internal sealed record WiringPlan(EquatableArray<WiringStep> Steps, EquatableArray<WiringDiagnostic> Diagnostics)
{
    /// <summary>Resolves the names a scenario mentions against a wiring.</summary>
    /// <param name="wiring">The wiring class's model.</param>
    /// <param name="mentioned">Every scenario name the scenario uses, in order of first use.</param>
    /// <param name="conditioned">The names its exact <c>Given</c> conditions build fakes for.</param>
    /// <param name="spot">Where the scenario is, for diagnostics about it.</param>
    public static WiringPlan Resolve(
        WiringModel wiring,
        IReadOnlyList<string> mentioned,
        IReadOnlyCollection<string> conditioned,
        SourceSpot? spot)
    {
        var byService = FirstOfEach(wiring.Methods, method => method.Service);
        var unwired = wiring.Methods
            .SelectMany(method => method.Parameters)
            .Where(parameter => !byService.ContainsKey(parameter.Service))
            .GroupBy(parameter => parameter.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var byName = FirstOfEach(wiring.Methods, method => method.Name);

        var scenario = SourceRange.At(spot);
        var diagnostics = new List<WiringDiagnostic>();
        foreach (var name in conditioned.Where(byName.ContainsKey))
        {
            diagnostics.Add(new(
                WiringDiagnostics.GivenOnWired,
                $"{name} is wired by {wiring.Name}.{byName[name].Method}, so a Given can't fake it; "
                + "remove the Given, or the wiring method so it is faked",
                scenario));
        }

        foreach (var name in mentioned)
        {
            if (byName.ContainsKey(name) || unwired.ContainsKey(name))
            {
                continue;
            }

            var known = byName.Keys.Concat(unwired.Keys).ToList();
            diagnostics.Add(new(
                WiringDiagnostics.UnknownName,
                $"{name} is not in {wiring.Name}; " + (known.Count == 0 ? "it wires nothing" : "its names are " + WiringText.List(known)),
                scenario));
        }

        var fakes = mentioned.Where(unwired.ContainsKey).Distinct(StringComparer.Ordinal).ToList();
        var faked = new HashSet<string>(fakes, StringComparer.Ordinal);
        var steps = fakes
            .Select(name => new WiringStep(name, unwired[name].Service, null, false, EquatableArray<string>.Empty))
            .ToList();

        var placed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in mentioned.Where(byName.ContainsKey))
        {
            Place(byName[name]);
        }

        return new WiringPlan(EquatableArray.From(steps), EquatableArray.From(diagnostics));

        void Place(WiringMethod method)
        {
            if (!placed.Add(method.Name))
            {
                return;
            }

            var arguments = new List<string>();
            foreach (var parameter in method.Parameters)
            {
                if (byService.TryGetValue(parameter.Service, out var provider))
                {
                    Place(provider);
                    arguments.Add(provider.Name);
                }
                else if (faked.Contains(parameter.Name))
                {
                    arguments.Add(parameter.Name);
                }
                else
                {
                    diagnostics.Add(new(
                        WiringDiagnostics.NeedsCollaborator,
                        $"{wiring.Name}.{method.Method} needs {WiringText.WithArticle(parameter.ServiceDisplay)}; "
                        + $"wire one, or name {parameter.Name} in a Given so it is faked",
                        scenario ?? method.Spot));
                }
            }

            if (arguments.Count == method.Parameters.Count)
            {
                steps.Add(new(method.Name, method.Service, method.Method, method.IsStatic, EquatableArray.From(arguments)));
            }
        }
    }

    /// <summary>The first method for each key; analysis leaves no repeats, but a plan never throws on one.</summary>
    private static Dictionary<string, WiringMethod> FirstOfEach(EquatableArray<WiringMethod> methods, Func<WiringMethod, string> key) =>
        methods.GroupBy(key, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

    /// <summary>
    /// The composition as C# statements: one local per scenario name, fakes first.
    /// </summary>
    /// <param name="wiring">The wiring class's model.</param>
    /// <param name="fakeType">The generated fake class for each faked name.</param>
    /// <returns>
    /// <c>var wiring = new global::Shop.OrdersWiring();</c>, <c>var _payments = new PaymentsFake();</c>,
    /// <c>var _orders = wiring.Orders(_payments);</c>
    /// </returns>
    public string Emit(WiringModel wiring, Func<string, string> fakeType)
    {
        var code = new StringBuilder();
        if (Steps.Any(step => step.Method is not null && !step.IsStatic))
        {
            _ = code.Append("var wiring = new ").Append(wiring.TypeName).AppendLine("();");
        }

        foreach (var step in Steps)
        {
            _ = step.Method is null
                ? code.Append("var ").Append(step.Name).Append(" = new ").Append(fakeType(step.Name)).AppendLine("();")
                : code.Append("var ").Append(step.Name).Append(" = ")
                    .Append(step.IsStatic ? wiring.TypeName : "wiring").Append('.').Append(step.Method)
                    .Append('(').Append(string.Join(", ", step.Arguments)).AppendLine(");");
        }

        return code.ToString();
    }

    /// <summary>
    /// The checks that end a scenario: each fake fails if a call went uncovered, even one the code under test caught.
    /// </summary>
    /// <returns><c>_inventory.Calls.Verify();</c>, one line per fake</returns>
    public string EmitVerify() => string.Concat(Steps.Where(step => step.Method is null).Select(step => step.Name + ".Calls.Verify();\n"));
}
