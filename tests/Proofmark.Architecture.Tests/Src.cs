using System.Reflection;
using System.Runtime.CompilerServices;
using ArchUnitNET.Fluent;
using Mono.Cecil;
using Xunit;
using LoadedArchitecture = ArchUnitNET.Domain.Architecture;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// The src assemblies the layer map names, as the suites run them: loaded once for ArchUnitNET (which reads their IL)
/// and read with reflection, an optional one only when it is built. Under <c>--coverlet</c> they are instrumented, so
/// the types coverlet and the compiler add are left out. <see cref="Builds"/> finds each one's build for every target
/// framework, uninstrumented, for the rules that must hold on netstandard2.0 too.
/// </summary>
internal static class Src
{
    public static readonly Assembly Cel = Assembly.Load("Proofmark.Cel");

    public static readonly Assembly Claims = Assembly.Load("Proofmark.Claims");

    public static readonly Assembly Hosting = Assembly.Load("Proofmark.Hosting");

    public static readonly Assembly Testing = Assembly.Load("Proofmark.Testing");

    public static readonly Assembly Generator = Assembly.Load("Proofmark.Generator");

    public static readonly Assembly[] All = [.. LayerMap.Layers.Select(Load).OfType<Assembly>()];

    public static readonly LoadedArchitecture Loaded = new ArchUnitNET.Loader.ArchLoader().LoadAssemblies(All).Build();

    /// <summary>The repository's root, found from the suite's output.</summary>
    public static readonly string Root = FindRoot(AppContext.BaseDirectory);

    /// <summary>
    /// Each build of a src assembly in the suite's configuration: its target framework (as the assembly states it)
    /// and its path, from <c>src/&lt;name&gt;/bin/&lt;configuration&gt;/&lt;tfm&gt;/</c>.
    /// </summary>
    public static IEnumerable<(string Framework, string Path)> Builds(Assembly assembly)
    {
        var name = assembly.GetName().Name!;
        var configuration = assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        var bin = System.IO.Path.Combine(Root, "src", name, "bin", configuration);
        return Directory.GetDirectories(bin)
            .Select(dir => System.IO.Path.Combine(dir, name + ".dll"))
            .Where(File.Exists)
            .Order(StringComparer.Ordinal)
            .Select(static path => (Framework(path), path));
    }

    /// <summary>The target framework an assembly file states, such as <c>.NETStandard,Version=v2.0</c>.</summary>
    public static string Framework(string path)
    {
        using var module = Mono.Cecil.ModuleDefinition.ReadModule(path);
        return (string)module.Assembly.CustomAttributes
            .Single(static a => a.AttributeType.FullName == typeof(System.Runtime.Versioning.TargetFrameworkAttribute).FullName)
            .ConstructorArguments[0].Value;
    }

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

    private static Assembly? Load(Layer layer)
    {
        try
        {
            return Assembly.Load(layer.Assembly);
        }
        catch (FileNotFoundException) when (layer.Optional)
        {
            return null;
        }
    }

    private static string FindRoot(string dir) =>
        File.Exists(System.IO.Path.Combine(dir, "Proofmark.slnx")) ? dir : FindRoot(Directory.GetParent(dir)!.FullName);

    private static bool Generated(Type type) =>
        type.Name[0] == '<'
        || type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
        || type.Namespace?.StartsWith("Coverlet", StringComparison.Ordinal) == true
        || type.Namespace == "Microsoft.CodeAnalysis" && type.Name == "EmbeddedAttribute"
        || (type.DeclaringType is { } outer && Generated(outer));
}
