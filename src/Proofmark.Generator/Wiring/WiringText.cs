using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Proofmark.Generator.Wiring;

/// <summary>How wiring names types, scenario names and lists in its messages and generated code.</summary>
internal static class WiringText
{
    private const int MaxListed = 10;

    private static readonly SymbolDisplayFormat CodeFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary><c>Shop.IOrders</c> ──▶ <c>global::Shop.IOrders</c></summary>
    public static string Code(ITypeSymbol type) => type.ToDisplayString(CodeFormat);

    /// <summary>
    /// An interface as wiring matches it, whatever its top-level nullability: <c>Shop.IPayments?</c> ──▶
    /// <c>global::Shop.IPayments</c>
    /// </summary>
    public static string Service(ITypeSymbol type) => Code(type.WithNullableAnnotation(NullableAnnotation.NotAnnotated));

    /// <summary>Text over 60 characters ──▶ its first 59 and <c>…</c></summary>
    public static string Bounded(string text) => text.Length <= 60 ? text : text.Substring(0, 59) + "…";

    /// <summary><c>Shop.IRepository&lt;Shop.Order&gt;</c> ──▶ <c>IRepository&lt;Order&gt;</c></summary>
    public static string Display(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);

    /// <summary><c>IClock</c> ──▶ <c>an IClock</c>; <c>TimeSpan</c> ──▶ <c>a TimeSpan</c></summary>
    public static string WithArticle(string noun) => ("AEIOUaeiou".IndexOf(noun[0]) >= 0 ? "an " : "a ") + noun;

    /// <summary>Method <c>Orders</c> ──▶ <c>_orders</c>; parameter <c>inventory</c> ──▶ <c>_inventory</c></summary>
    public static string ScenarioName(string member) => "_" + char.ToLowerInvariant(member[0]) + member.Substring(1);

    /// <summary><c>[a]</c> ──▶ <c>a</c>; <c>[a, b, c]</c> ──▶ <c>a, b and c</c>; 12 items ──▶ the first 10 and <c>and 2 more</c></summary>
    public static string List(IReadOnlyList<string> items)
    {
        if (items.Count > MaxListed)
        {
            return string.Join(", ", items.Take(MaxListed)) + " and " + (items.Count - MaxListed) + " more";
        }

        return items.Count == 1
            ? items[0]
            : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[items.Count - 1];
    }
}
