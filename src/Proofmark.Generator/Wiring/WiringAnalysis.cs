using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.Wiring;

/// <summary>
/// Reads a <c>[ProofmarkWiring]</c> class into a <see cref="WiringModel"/>: which interfaces it wires, and what is
/// wrong with it whatever scenario uses it. Never throws for bad input; every problem is a diagnostic.
/// </summary>
/// <remarks>
/// <code>
/// [ProofmarkWiring] partial class OrdersWiring { IOrders Orders(IPayments payments) … }
///   ──▶ Orders wires IOrders as _orders, taking _payments
/// [ProofmarkWiring] class OrdersWiring { … }
///   ──▶ PM0805 OrdersWiring must be partial, so Proofmark can add to it
/// </code>
/// </remarks>
internal static class WiringAnalysis
{
    public const string AttributeName = "Proofmark.Testing.Wiring.ProofmarkWiringAttribute";

    public static WiringModel Analyze(INamedTypeSymbol wiring, CancellationToken cancellationToken)
    {
        var name = WiringText.Display(wiring);
        var diagnostics = new List<WiringDiagnostic>();
        CheckClass(wiring, name, diagnostics);

        var methods = new List<WiringMethod>();
        foreach (var method in wiring.GetMembers().OfType<IMethodSymbol>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (method.MethodKind == MethodKind.Ordinary && method.ReturnType.TypeKind == TypeKind.Interface
                && Read(method, name, diagnostics) is { } wired)
            {
                methods.Add(wired);
            }
        }

        methods = KeepFirstOfEachService(methods, name, diagnostics);
        methods = WithoutCircles(methods, name, diagnostics, cancellationToken);
        methods = WithOneMeaningPerName(methods, diagnostics);

        return new WiringModel(
            name,
            WiringText.Code(wiring),
            EquatableArray.From(methods),
            EquatableArray.From(diagnostics));
    }

    private static void CheckClass(INamedTypeSymbol wiring, string name, List<WiringDiagnostic> diagnostics)
    {
        var spot = Spots.Of(wiring);
        var isPartial = wiring.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax())
            .OfType<TypeDeclarationSyntax>()
            .Any(declaration => declaration.Modifiers.Any(SyntaxKind.PartialKeyword));
        if (!isPartial)
        {
            diagnostics.Add(new(WiringDiagnostics.NotPartial, $"{name} must be partial, so Proofmark can add to it", spot));
        }

        var reason = wiring.IsStatic ? "it is static"
            : wiring.IsAbstract ? "it is abstract"
            : wiring.IsGenericType ? "it is generic"
            : !wiring.InstanceConstructors.Any(constructor => constructor.Parameters.Length == 0 && Reachable(constructor))
                ? "it has no constructor without parameters"
            : null;
        if (reason is not null)
        {
            diagnostics.Add(new(
                WiringDiagnostics.CantConstruct,
                $"a scenario can't make {name}: {reason}; a wiring class needs a constructor without parameters",
                spot));
        }
    }

    private static WiringMethod? Read(IMethodSymbol method, string wiring, List<WiringDiagnostic> diagnostics)
    {
        var spot = Spots.Of(method);
        var service = WiringText.Display(method.ReturnType);
        var reason = method.IsGenericMethod ? "it is generic"
            : !Reachable(method) ? "a test can't reach it; make it internal or public"
            : null;
        if (reason is not null)
        {
            diagnostics.Add(new(WiringDiagnostics.CantWire, $"{wiring}.{method.Name} can't wire {service}: {reason}", spot));
            return null;
        }

        var parameters = new List<WiringParameter>();
        foreach (var parameter in method.Parameters)
        {
            var problem = parameter.RefKind != RefKind.None ? $"takes '{parameter.Name}' by reference"
                : parameter.Type.TypeKind != TypeKind.Interface
                    ? $"takes '{parameter.Name}' as {WiringText.WithArticle(WiringText.Display(parameter.Type))}"
                : null;
            if (problem is not null)
            {
                diagnostics.Add(new(
                    WiringDiagnostics.BadParameter,
                    $"{wiring}.{method.Name} {problem}; a wiring method takes interfaces, each wired or faked",
                    spot));
                continue;
            }

            parameters.Add(new(
                WiringText.ScenarioName(parameter.Name),
                WiringText.Service(parameter.Type),
                WiringText.Display(parameter.Type)));
        }

        return parameters.Count == method.Parameters.Length
            ? new WiringMethod(
                method.Name,
                WiringText.ScenarioName(method.Name),
                WiringText.Service(method.ReturnType),
                service,
                method.IsStatic,
                EquatableArray.From(parameters),
                spot)
            : null;
    }

    private static bool Reachable(IMethodSymbol method) =>
        method.DeclaredAccessibility is not (Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal);

    private static List<WiringMethod> KeepFirstOfEachService(List<WiringMethod> methods, string wiring, List<WiringDiagnostic> diagnostics)
    {
        var first = new Dictionary<string, WiringMethod>(System.StringComparer.Ordinal);
        var kept = new List<WiringMethod>();
        foreach (var method in methods)
        {
            if (first.TryGetValue(method.Service, out var earlier))
            {
                diagnostics.Add(new(
                    WiringDiagnostics.WiredTwice,
                    $"{wiring}.{earlier.Method} and {wiring}.{method.Method} both wire {method.ServiceDisplay}; keep one",
                    method.Spot));
                continue;
            }

            first[method.Service] = method;
            kept.Add(method);
        }

        return kept;
    }

    /// <summary>
    /// Leaves out each method on a circle, reporting the circle. Each search from a method visits every method at most
    /// once, so methods sharing collaborators cost no more than the edges between them.
    /// </summary>
    private static List<WiringMethod> WithoutCircles(
        List<WiringMethod> methods,
        string wiring,
        List<WiringDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        var byService = methods.ToDictionary(method => method.Service, System.StringComparer.Ordinal);
        var inCircle = new HashSet<WiringMethod>();
        foreach (var start in methods)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (inCircle.Contains(start) || FindCircle(start, start, byService, [], []) is not { } circle)
            {
                continue;
            }

            inCircle.UnionWith(circle);
            var needs = circle
                .Select((method, index) => $"{method.Method} needs {circle[(index + 1) % circle.Count].ServiceDisplay}")
                .ToList();
            diagnostics.Add(new(
                WiringDiagnostics.Circle,
                $"{wiring} wires in a circle: {WiringText.List(needs)}; fake one of them by removing its wiring method",
                start.Spot));
        }

        return methods.Where(method => !inCircle.Contains(method)).ToList();
    }

    private static List<WiringMethod>? FindCircle(
        WiringMethod start,
        WiringMethod current,
        Dictionary<string, WiringMethod> byService,
        List<WiringMethod> path,
        HashSet<WiringMethod> visited)
    {
        if (!visited.Add(current))
        {
            return current == start ? path : null;
        }

        path.Add(current);
        foreach (var parameter in current.Parameters)
        {
            if (byService.TryGetValue(parameter.Service, out var next) && FindCircle(start, next, byService, path, visited) is { } circle)
            {
                return circle;
            }
        }

        path.RemoveAt(path.Count - 1);
        return null;
    }

    /// <summary>
    /// Keeps each scenario name to one interface: a method whose name, or a parameter's, already means another
    /// interface is reported and left out, so a plan never meets a name twice.
    /// </summary>
    private static List<WiringMethod> WithOneMeaningPerName(List<WiringMethod> methods, List<WiringDiagnostic> diagnostics)
    {
        var meaning = new Dictionary<string, (string Service, string Display, string Where)>(System.StringComparer.Ordinal);
        var kept = new List<WiringMethod>();
        foreach (var method in methods)
        {
            var names = new[] { (method.Name, method.Service, method.ServiceDisplay) }
                .Concat(method.Parameters.Select(parameter => (parameter.Name, parameter.Service, parameter.ServiceDisplay)));
            var own = new Dictionary<string, (string Service, string Display, string Where)>(System.StringComparer.Ordinal);
            var clashes = 0;
            foreach (var (name, service, display) in names)
            {
                if (!meaning.TryGetValue(name, out var earlier) && !own.TryGetValue(name, out earlier))
                {
                    own[name] = (service, display, method.Method);
                }
                else if (!string.Equals(earlier.Service, service, System.StringComparison.Ordinal))
                {
                    clashes++;
                    diagnostics.Add(new(
                        WiringDiagnostics.NameMeansTwo,
                        $"{name} means {earlier.Display} in {earlier.Where} and {display} in {method.Method}; rename one",
                        method.Spot));
                }
            }

            if (clashes == 0)
            {
                foreach (var entry in own)
                {
                    meaning[entry.Key] = entry.Value;
                }

                kept.Add(method);
            }
        }

        return kept;
    }
}
