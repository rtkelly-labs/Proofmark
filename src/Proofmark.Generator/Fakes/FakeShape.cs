using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.Model;
using Proofmark.Generator.Wiring;

namespace Proofmark.Generator.Fakes;

/// <summary>How a faked method gives back its answer.</summary>
internal enum FakeReturn
{
    /// <summary>A value: <c>int Stock(string item)</c>.</summary>
    Value,

    /// <summary>Nothing: <c>void Log(string entry)</c>.</summary>
    Void,

    /// <summary>A finished task: <c>Task Send(Mail mail)</c>.</summary>
    Task,

    /// <summary>A task of a value: <c>Task&lt;int&gt; StockAsync(string item)</c>.</summary>
    TaskOf,

    /// <summary>A finished value task: <c>ValueTask Send(Mail mail)</c>.</summary>
    ValueTask,

    /// <summary>A value task of a value: <c>ValueTask&lt;int&gt; StockAsync(string item)</c>.</summary>
    ValueTaskOf,
}

/// <summary>What kind of member a fake implements: a method, or one accessor of a property.</summary>
internal enum FakeAccessor
{
    /// <summary>A method: <c>int Stock(string item)</c>.</summary>
    Method,

    /// <summary>A property's getter, answered as a call without arguments: <c>DateTime Now { get; }</c> ──▶ <c>Now</c>.</summary>
    Get,

    /// <summary>A property's setter, recorded as its assignment: <c>Zone = "UTC"</c>.</summary>
    Set,

    /// <summary>A property's init accessor, recorded as its setter is.</summary>
    Init,
}

/// <summary>A parameter of a faked method, as generated code writes it.</summary>
internal sealed record FakeParameter(string Name, string Type);

/// <summary>
/// A method a fake implements: <c>int IInventory.Stock(string item)</c>, keyed by its documentation id so a bound
/// condition can name it. A property is one member per accessor: its getter is a method without parameters named
/// for the property, and its setter one taking <c>value</c>, keyed <c>set_</c> and the property; both record calls
/// under the property's name.
/// </summary>
/// <param name="Key">The method's documentation id: <c>M:Shop.IInventory.Stock(System.String)</c>.</param>
/// <param name="Interface">The interface that declares it, as code: <c>global::Shop.IInventory</c>.</param>
/// <param name="Name">The member's name, as a condition names it: <c>Stock</c>, <c>Now</c>, <c>set_Zone</c>.</param>
/// <param name="ReturnType">Its return type, as code: <c>int</c>.</param>
/// <param name="Return">How it gives back an answer.</param>
/// <param name="AnswerType">The type of a condition's value: <c>int</c> for both <c>int</c> and <c>Task&lt;int&gt;</c>.</param>
/// <param name="Parameters">Its parameters, in order.</param>
/// <param name="Accessor">A method, or which accessor of a property.</param>
/// <param name="Property">The property an accessor belongs to, or <see langword="null"/> for a method.</param>
internal sealed record FakeMember(
    string Key,
    string Interface,
    string Name,
    string ReturnType,
    FakeReturn Return,
    string AnswerType,
    EquatableArray<FakeParameter> Parameters,
    FakeAccessor Accessor = FakeAccessor.Method,
    string? Property = null);

/// <summary>
/// The shape of an interface a fake implements: every abstract method and property, its own and inherited, and a
/// diagnostic for each member a fake can't implement.
/// </summary>
/// <remarks>
/// <code>
/// interface IInventory { int Stock(string item); }   ──▶ Stock(string) returning int
/// interface IClock { DateTime Now { get; } }        ──▶ Now returning DateTime
/// interface IClock { int this[int i] { get; } }     ──▶ PM0814 a fake can't implement IClock.this[]: it is an indexer; …
/// </code>
/// </remarks>
internal sealed record FakeShape(
    string Service,
    string ServiceDisplay,
    EquatableArray<FakeMember> Members,
    EquatableArray<WiringDiagnostic> Diagnostics)
{
    public static FakeShape Read(INamedTypeSymbol service, string name, CancellationToken cancellationToken)
    {
        var members = new List<FakeMember>();
        var diagnostics = new List<WiringDiagnostic>();
        foreach (var member in new[] { service }.Concat(service.AllInterfaces).SelectMany(type => type.GetMembers()))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!member.IsAbstract || member is IMethodSymbol { MethodKind: not MethodKind.Ordinary })
            {
                continue;
            }

            var reason = Refusal(member);
            if (reason is not null)
            {
                diagnostics.Add(new(
                    WiringDiagnostics.CantFakeMember,
                    $"a fake for {name} can't implement {WiringText.Display(member.ContainingType)}.{member.Name}: {reason}; "
                    + $"wire {WiringText.Display(service)} instead",
                    Spots.Of(member)));
                continue;
            }

            if (member is IPropertySymbol property)
            {
                foreach (var accessor in Accessors(property))
                {
                    members.Add(accessor);
                }

                continue;
            }

            members.Add(Read((IMethodSymbol)member));
        }

        return new FakeShape(WiringText.Code(service), WiringText.Display(service), EquatableArray.From(members), EquatableArray.From(diagnostics));
    }

    private static string? Refusal(ISymbol member) => member switch
    {
        IPropertySymbol { IsIndexer: true } => "it is an indexer",
        IEventSymbol => "it is an event",
        { IsStatic: true } => "it is static",
        IPropertySymbol { ReturnsByRef: true } or IPropertySymbol { ReturnsByRefReadonly: true } => "it returns by reference",
        IPropertySymbol property when CantHold(property.Type)
            => $"it returns {WiringText.WithArticle(WiringText.Display(property.Type))}, which a fake can't hold",
        IMethodSymbol { IsGenericMethod: true } => "it is generic",
        IMethodSymbol method when method.Parameters.FirstOrDefault(parameter => parameter.RefKind != RefKind.None) is { } byReference
            => $"it takes '{byReference.Name}' by reference",
        IMethodSymbol { ReturnsByRef: true } or IMethodSymbol { ReturnsByRefReadonly: true } => "it returns by reference",
        IMethodSymbol method when method.Parameters.FirstOrDefault(parameter => CantHold(parameter.Type)) is { } unheld
            => $"'{unheld.Name}' is {WiringText.WithArticle(WiringText.Display(unheld.Type))}, which a fake can't record",
        IMethodSymbol method when CantHold(method.ReturnType)
            => $"it returns {WiringText.WithArticle(WiringText.Display(method.ReturnType))}, which a fake can't hold",
        _ => null,
    };

    /// <summary>A ref struct or a pointer can't be boxed, compared or kept.</summary>
    private static bool CantHold(ITypeSymbol type) =>
        type.IsRefLikeType || type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer;

    /// <summary><c>string Zone { get; set; }</c> ──▶ <c>Zone</c> and <c>set_Zone</c></summary>
    private static IEnumerable<FakeMember> Accessors(IPropertySymbol property)
    {
        if (property.GetMethod is { } getter)
        {
            yield return Read(getter) with { Name = property.Name, Accessor = FakeAccessor.Get, Property = property.Name };
        }

        if (property.SetMethod is { } setter)
        {
            yield return Read(setter) with
            {
                Name = "set_" + property.Name,
                Accessor = setter.IsInitOnly ? FakeAccessor.Init : FakeAccessor.Set,
                Property = property.Name,
            };
        }
    }

    private static FakeMember Read(IMethodSymbol method)
    {
        var returns = method.ReturnType;
        var (kind, answer) = returns switch
        {
            { SpecialType: SpecialType.System_Void } => (FakeReturn.Void, "void"),
            INamedTypeSymbol { IsGenericType: true } generic when Is(generic, "Task") => (FakeReturn.TaskOf, Code(generic.TypeArguments[0])),
            INamedTypeSymbol { IsGenericType: true } generic when Is(generic, "ValueTask") => (FakeReturn.ValueTaskOf, Code(generic.TypeArguments[0])),
            INamedTypeSymbol task when Is(task, "Task") => (FakeReturn.Task, "void"),
            INamedTypeSymbol task when Is(task, "ValueTask") => (FakeReturn.ValueTask, "void"),
            _ => (FakeReturn.Value, Code(returns)),
        };

        return new FakeMember(
            method.GetDocumentationCommentId()!,
            Code(method.ContainingType),
            method.Name,
            Code(returns),
            kind,
            answer,
            EquatableArray.From(method.Parameters.Select(parameter => new FakeParameter(Identifier(parameter.Name), Code(parameter.Type)))));
    }

    private static bool Is(INamedTypeSymbol type, string name) =>
        type.Name == name && type.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks";

    private static string Code(ITypeSymbol type) => WiringText.Code(type);

    private static string Identifier(string name) =>
        SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
}
