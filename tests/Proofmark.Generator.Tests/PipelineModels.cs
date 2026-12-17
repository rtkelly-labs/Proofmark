using System.Reflection;
using Microsoft.CodeAnalysis;
using Proofmark.Generator.Binding;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Emit;
using Proofmark.Generator.Fakes;
using Proofmark.Generator.Model;
using Proofmark.Generator.Wiring;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>
/// What a pipeline model may hold, so Roslyn can cache it: strings, numbers, enums, value-equal records and
/// <see cref="EquatableArray{T}"/>, and Roslyn structs of numbers alone (<c>TextSpan</c>). Never a symbol, a node, a tree, a location or a compilation (they compare by
/// reference and keep a whole compilation alive), and never a list or array (they compare by reference too).
/// </summary>
public sealed class PipelineModels
{
    /// <summary>
    /// The models the pipeline carries: each step's output (a library's doc member, the bound tests and their
    /// diagnostics) and the values they are built from. The Gherkin plan's classes live inside the binding step alone.
    /// </summary>
    public static TheoryData<Type> Models() =>
    [
        typeof(DocMember), typeof(LibraryMember), typeof(BindResult), typeof(TestClass), typeof(WiringModel), typeof(WiringPlan), typeof(FakeSpec), typeof(FakeOutput),
    ];

    [Theory]
    [MemberData(nameof(Models))]
    public void A_model_holds_only_values(Type model)
    {
        var faults = new List<string>();
        var seen = new HashSet<Type>();
        Walk(model, model.Name, seen, faults);

        Assert.Empty(faults);
        Assert.True(seen.Count > 1, $"{model.Name} has no fields to check");
    }

    [Fact]
    public void The_bound_site_is_the_only_step_that_holds_syntax()
    {
        var faults = new List<string>();
        Walk(typeof(DocSite), nameof(DocSite), [], faults);

        Assert.Equal(["DocSite.Node is a Roslyn SyntaxNode"], faults);
    }

    [Fact]
    public void The_check_names_each_field_that_breaks_caching()
    {
        var unfit = new Unfit([], Location.None, new Holder(), EquatableArray.Of(new SpotHolder(new SourceSpot("a.cs", 1, 1))), default, default);
        var faults = new List<string>();
        Walk(unfit.GetType(), nameof(Unfit), [], faults);

        Assert.Equal(
            ["Unfit.Lines is a List`1, which compares by reference", "Unfit.Where is a Roslyn Location", "Unfit.Holder is Holder, which is not a value-equal record", "Unfit.Token is a Roslyn SyntaxToken"],
            faults);
    }

    private sealed record Unfit(List<string> Lines, Location Where, Holder Holder, EquatableArray<SpotHolder> Spots, SyntaxToken Token, Microsoft.CodeAnalysis.Text.TextSpan Span);

    private sealed class Holder;

    private sealed record SpotHolder(SourceSpot Spot);

    private static void Walk(Type type, string path, HashSet<Type> seen, List<string> faults)
    {
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || !seen.Add(type))
        {
            return;
        }

        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            Walk(underlying, path, seen, faults);
        }
        else if ((type.Assembly == typeof(SyntaxNode).Assembly || type.Assembly == typeof(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxNode).Assembly)
            && !PlainValue(type))
        {
            faults.Add($"{path} is a Roslyn {type.Name}");
        }
        else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(EquatableArray<>))
        {
            Walk(type.GetGenericArguments()[0], path + "[]", seen, faults);
        }
        else if (type.IsArray || typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
        {
            faults.Add($"{path} is a {type.Name}, which compares by reference");
        }
        else if (!typeof(IEquatable<>).MakeGenericType(type).IsAssignableFrom(type) || (type.GetMethod("<Clone>$") is null && !type.IsValueType))
        {
            faults.Add($"{path} is {type.Name}, which is not a value-equal record");
        }
        else
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Walk(field.FieldType, $"{path}.{Name(field)}", seen, faults);
            }
        }
    }

    // A Roslyn struct made of numbers alone, such as TextSpan or LinePositionSpan, compares by value and holds nothing
    // alive; a struct such as SyntaxToken holds a node, so it is not one.
    private static bool PlainValue(Type type) =>
        type.IsValueType
        && typeof(IEquatable<>).MakeGenericType(type).IsAssignableFrom(type)
        && type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .All(field => field.FieldType.IsPrimitive || field.FieldType.IsEnum || PlainValue(field.FieldType));

    // A positional record's field is its property's backing field: <Node>k__BackingField ──▶ Node.
    private static string Name(FieldInfo field) =>
        field.Name[0] == '<' ? field.Name[1..field.Name.IndexOf('>', StringComparison.Ordinal)] : field.Name;
}
