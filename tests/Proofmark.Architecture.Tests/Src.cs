using System.Reflection;
using System.Runtime.CompilerServices;
using ArchUnitNET.Fluent;
using Xunit;
using ArchLoader = ArchUnitNET.Loader.ArchLoader;
using LoadedArchitecture = ArchUnitNET.Domain.Architecture;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// The five src assemblies, as the suites run them: loaded once for ArchUnitNET (which reads their IL) and read with
/// reflection. Under <c>--coverlet</c> they are instrumented, so the types coverlet and the compiler add are left out.
/// </summary>
internal static class Src
{
    public static readonly Assembly Cel = typeof(Proofmark.Expressions.Parser).Assembly;

    public static readonly Assembly Scenarios = typeof(Proofmark.Scenarios.ClaimParser).Assembly;

    public static readonly Assembly Hosting = typeof(Proofmark.Hosting.HostCatalog).Assembly;

    public static readonly Assembly Testing = typeof(Proofmark.Testing.ClaimCheck).Assembly;

    public static readonly Assembly Generator = typeof(Proofmark.Generator.ClaimGenerator).Assembly;

    // The tool has no public type to name; it is loaded by name, from the ProjectReference beside this suite.
    public static readonly Assembly Tool = Assembly.Load(new AssemblyName("Proofmark.Tool"));

    public static readonly Assembly[] All = [Cel, Scenarios, Hosting, Testing, Generator, Tool];

    public static readonly LoadedArchitecture Loaded = new ArchLoader().LoadAssemblies(All).Build();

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

    private static bool Generated(Type type) =>
        type.Name[0] == '<'
        || type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
        || type.Namespace?.StartsWith("Coverlet", StringComparison.Ordinal) == true
        || type.Namespace == "Microsoft.CodeAnalysis" && type.Name == "EmbeddedAttribute"
        || (type.DeclaringType is { } outer && Generated(outer));
}
