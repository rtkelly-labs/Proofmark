using System.Reflection;
using Microsoft.CodeAnalysis;
using Mono.Cecil;
using Mono.Cecil.Rocks;
using Xunit;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// What Roslyn caches between compilations must compare by value, or every edit re-runs every step after it: strings,
/// numbers, enums, value-equal records and the generator's <c>EquatableArray</c>, and Roslyn structs of numbers alone
/// (<c>TextSpan</c>). Never a symbol, a node, a location or a compilation (they compare by reference and keep a whole
/// compilation alive), and never a list or an array. The models are read from the generator's IL: every type it hands
/// Roslyn's incremental API as a type argument, so a step added to the pipeline is checked without a list to keep.
/// </summary>
public sealed class PipelineModels
{
    /// <summary>
    /// The one step allowed to hold syntax: Roslyn re-runs it in every compilation, and the next step turns it into a
    /// value (TrackingNames.DocSites).
    /// </summary>
    private static readonly string[] HoldsSyntax = ["DocSite.Node is a Roslyn SyntaxNode"];

    /// <summary>
    /// The outputs of the stages not yet in the pipeline: when one joins it, it is read from the IL and leaves this list.
    /// The Gherkin plan's classes are not here: they are values inside the binding step, never a step's output, and
    /// would be read from the IL if Gherkin generation ever made them one.
    /// </summary>
    private static readonly string[] NextStages =
    [
        "Proofmark.Generator.Emit.TestClass", "Proofmark.Generator.Wiring.WiringPlan", "Proofmark.Generator.Fakes.FakeSpec",
        "Proofmark.Generator.Fakes.FakeOutput",
    ];

    [Fact]
    public void The_pipeline_s_models_are_read_from_the_generator()
    {
        Assert.Equal(
            ["Proofmark.Generator.Binding.BindResult", "Proofmark.Generator.DocClaims.ClaimsFileRead", "Proofmark.Generator.DocClaims.DocMember", "Proofmark.Generator.DocClaims.DocSite",
             "Proofmark.Generator.DocClaims.LibraryMember", "Proofmark.Generator.Wiring.WiringModel"],
            FromPipeline());
        Assert.Empty(NextStages.Intersect(FromPipeline()));
    }

    [Fact]
    public void Every_model_holds_only_values()
    {
        var faults = new List<string>();
        var seen = new HashSet<Type>();
        foreach (var name in FromPipeline().Concat(NextStages))
        {
            var model = Src.Generator.GetType(name, throwOnError: true)!;
            Walk(model, model.Name, seen, faults);
        }

        Assert.True(faults.SequenceEqual(HoldsSyntax), "Fields that break Roslyn's caching:\n" + string.Join("\n", faults.Except(HoldsSyntax)));
    }

    [Fact]
    public void The_check_names_each_field_that_breaks_caching()
    {
        var faults = new List<string>();
        var unfit = new Unfit([], Location.None, new Holder(), default, default);
        Walk(unfit.GetType(), nameof(Unfit), [], faults);

        Assert.Equal(
            [
                "Unfit.Lines is a List`1, which compares by reference",
                "Unfit.Where is a Roslyn Location",
                "Unfit.Holder is Holder, which is not a value-equal record",
                "Unfit.Holder.Items is a String[], which compares by reference",
                "Unfit.Token is a Roslyn SyntaxToken",
            ],
            faults);
    }

    [Fact]
    public void The_check_looks_inside_the_generator_s_equatable_array()
    {
        var seen = new HashSet<Type>();
        var faults = new List<string>();
        Walk(Src.Generator.GetType("Proofmark.Generator.Binding.BindResult", throwOnError: true)!, "BindResult", seen, faults);

        Assert.Empty(faults);
        Assert.Contains(seen, static t => t.Name == "GeneratedTest");
        Assert.Contains(seen, static t => t.Name == "ClaimDiagnostic");
    }

    private sealed record Unfit(List<string> Lines, Location Where, Holder Holder, SyntaxToken Token, Microsoft.CodeAnalysis.Text.TextSpan Span);

    private sealed class Holder
    {
        public string[] Items { get; } = [];
    }

    /// <summary>
    /// The generator's types that it passes as a type argument to Roslyn's incremental API (a provider, its extension
    /// methods, the syntax provider or a registered output), looking through tuples and collections.
    /// </summary>
    private static List<string> FromPipeline()
    {
        using var module = ModuleDefinition.ReadModule(Src.Generator.Location);
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var method in module.GetTypes().SelectMany(static t => t.Methods))
        {
            Collect(method.ReturnType, module, found);
            foreach (var operand in method.HasBody ? method.Body.Instructions.Select(static i => i.Operand) : [])
            {
                if (operand is GenericInstanceMethod call && Incremental(call.DeclaringType))
                {
                    foreach (var argument in call.GenericArguments)
                    {
                        Models(argument, module, found);
                    }
                }

                if (operand is MemberReference member)
                {
                    Collect(member.DeclaringType, module, found);
                }
            }
        }

        return [.. found];
    }

    private static void Collect(TypeReference? type, ModuleDefinition module, SortedSet<string> found)
    {
        if (type is GenericInstanceType generic && Incremental(generic))
        {
            foreach (var argument in generic.GenericArguments)
            {
                Models(argument, module, found);
            }
        }
    }

    private static bool Incremental(TypeReference type) =>
        type.Namespace == "Microsoft.CodeAnalysis" && (type.Name.StartsWith("Incremental", StringComparison.Ordinal) || type.Name == "SyntaxValueProvider");

    private static void Models(TypeReference type, ModuleDefinition module, SortedSet<string> found)
    {
        if (type is GenericInstanceType generic)
        {
            foreach (var argument in generic.GenericArguments)
            {
                Models(argument, module, found);
            }
        }
        else if (type.Scope == module && !type.IsGenericParameter)
        {
            _ = found.Add(type.FullName);
        }
    }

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
        else if (type.Assembly == typeof(SyntaxNode).Assembly || type.Assembly == typeof(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxNode).Assembly)
        {
            if (!PlainValue(type))
            {
                faults.Add($"{path} is a Roslyn {type.Name}");
            }
        }
        else if ((type.Assembly == Src.Scenarios || type.Assembly == Src.Cel) && Record(type))
        {
            // A claim's records hold their lists as EquatableList behind IReadOnlyList; Proofmark.Scenarios.Tests'
            // ValueEquality pins that they compare by value, so they are values here.
        }
        else if (type.IsGenericType && type.GetGenericTypeDefinition().FullName == "Proofmark.Generator.Model.EquatableArray`1")
        {
            Walk(type.GetGenericArguments()[0], path + "[]", seen, faults);
        }
        else if (type.IsArray || typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
        {
            faults.Add($"{path} is a {type.Name}, which compares by reference");
            foreach (var element in Elements(type))
            {
                Walk(element, path + "[]", seen, faults);
            }
        }
        else
        {
            if (!Record(type))
            {
                faults.Add($"{path} is {type.Name}, which is not a value-equal record");
            }

            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Walk(field.FieldType, $"{path}.{Name(field)}", seen, faults);
            }
        }
    }

    private static bool Record(Type type) =>
        typeof(IEquatable<>).MakeGenericType(type).IsAssignableFrom(type) && (type.IsValueType || type.GetMethod("<Clone>$") is not null);

    // What a collection holds, so a model built from lists names its element types too.
    private static Type[] Elements(Type type) =>
        type.IsArray ? [type.GetElementType()!] : type.IsGenericType ? type.GetGenericArguments() : [];

    // A Roslyn struct made of numbers alone, such as TextSpan or LinePositionSpan, compares by value and holds nothing
    // alive; a struct such as SyntaxToken holds a node, so it is not one.
    private static bool PlainValue(Type type) =>
        type.IsValueType
        && typeof(IEquatable<>).MakeGenericType(type).IsAssignableFrom(type)
        && type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .All(static field => field.FieldType.IsPrimitive || field.FieldType.IsEnum || PlainValue(field.FieldType));

    // A positional record's field is its property's backing field: <Node>k__BackingField -> Node.
    private static string Name(FieldInfo field) =>
        field.Name[0] == '<' ? field.Name[1..field.Name.IndexOf('>', StringComparison.Ordinal)] : field.Name;
}
