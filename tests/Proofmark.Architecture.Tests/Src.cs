using System.Reflection;
using System.Runtime.CompilerServices;
using ArchUnitNET.Fluent;
using Mono.Cecil;
using Xunit;
using LoadedArchitecture = ArchUnitNET.Domain.Architecture;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// The compiled src assemblies the suite guards, loaded once for ArchUnitNET (which reads their IL) and read with
/// reflection. Add each new src assembly here as the engine grows. Under <c>--coverlet</c> they are instrumented, so
/// the types coverlet and the compiler add are left out.
/// </summary>
internal static class Src
{
    public static readonly Assembly Cel = Assembly.Load("Proofmark.Cel");

    public static readonly Assembly Scenarios = Assembly.Load("Proofmark.Scenarios");

    public static readonly Assembly Hosting = Assembly.Load("Proofmark.Hosting");

    public static readonly Assembly Testing = Assembly.Load("Proofmark.Testing");

    public static readonly Assembly Generator = Assembly.Load("Proofmark.Generator");

    public static readonly Assembly[] All = [Cel, Scenarios, Hosting, Testing, Generator];

    public static readonly LoadedArchitecture Loaded = new ArchUnitNET.Loader.ArchLoader().LoadAssemblies(All).Build();

    /// <summary>Asserts a rule holds, naming each type that breaks it.</summary>
    public static void Check(IArchRule rule)
    {
        var violations = Violations(rule);
        Assert.True(violations.Count == 0, $"{rule.Description}:\n{string.Join("\n", violations)}");
    }

    /// <summary>Each type that breaks a rule, as ArchUnitNET describes it.</summary>
    public static List<string> Violations(IArchRule rule) =>
        [.. rule.Evaluate(Loaded).Where(static result => !result.Passed).Select(static result => result.Description).Order(StringComparer.Ordinal)];

    /// <summary>The types an assembly's source declares: not those the compiler writes (closures, lambda caches,
    /// <c>&lt;PrivateImplementationDetails&gt;</c>, embedded attributes) nor coverlet's hit trackers.</summary>
    public static IEnumerable<Type> Declared(Assembly assembly) => assembly.GetTypes().Where(static type => !Generated(type));

    /// <summary>Whether a reflection type is visible to package callers through its complete declaring-type chain.</summary>
    public static bool IsPublic(Type type) =>
        (type.IsPublic || type.IsNestedPublic) && (type.DeclaringType is not { } outer || IsPublic(outer));

    /// <summary>Whether a Cecil type is visible to package callers through its complete declaring-type chain.</summary>
    public static bool IsPublic(TypeDefinition type) =>
        (type.IsPublic || type.IsNestedPublic) && (type.DeclaringType is not { } outer || IsPublic(outer));

    private static bool Generated(Type type) =>
        type.Name[0] == '<'
        || type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
        || type.Namespace?.StartsWith("Coverlet", StringComparison.Ordinal) == true
        || type.Namespace == "Microsoft.CodeAnalysis" && type.Name == "EmbeddedAttribute"
        || (type.DeclaringType is { } outer && Generated(outer));
}
