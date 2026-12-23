using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Xunit;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// State that outlives a call is shared by every compilation the generator sees and every test running in the process,
/// so src keeps none that changes: a static field is assigned only by its type's initializer, and a static table is
/// filled only there. Read from the IL, so a table built once and only read passes, and one a method adds to fails.
/// </summary>
public sealed class StaticState
{
    /// <summary>The static fields that change after start-up, each with why; remove an entry when its field stops.</summary>
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["Proofmark.Testing.ClaimProjections.Projections"] = "the projections generated tests register, keyed by type",
        ["Proofmark.Generator.Binding.ClaimDiagnostics.Descriptors"] = "caches diagnostic descriptors by code",
    };

    private static readonly HashSet<string> Mutators = new(StringComparer.Ordinal)
    {
        "Add", "AddOrUpdate", "AddRange", "Clear", "Dequeue", "Enqueue", "ExceptWith", "GetOrAdd", "Insert", "IntersectWith",
        "Pop", "Push", "Remove", "RemoveAll", "RemoveAt", "Reverse", "set_Item", "Sort", "SymmetricExceptWith", "TryAdd",
        "TryDequeue", "TryPop", "TryRemove", "TryUpdate", "UnionWith", "Fill", "Resize", "GetValueRefOrAddDefault",
    };

    [Fact]
    public void Src_holds_no_static_state_that_changes()
    {
        var found = Src.All.SelectMany(static assembly => Changing(assembly)).ToList();

        var unlisted = found.Where(static f => !Allowed.ContainsKey(Field(f))).ToList();
        var stale = Allowed.Keys.Where(k => !found.Exists(f => Field(f) == k)).ToList();

        Assert.True(unlisted.Count == 0, "Static state that changes:\n" + string.Join("\n", unlisted));
        Assert.True(stale.Count == 0, "Listed, but no longer changing or gone:\n" + string.Join("\n", stale));
    }

    [Fact]
    public void The_check_names_each_static_field_that_changes() =>
        Assert.Equal(
            [
                "Proofmark.Architecture.Tests.StaticState.Statics.Assignable is assignable",
                "Proofmark.Architecture.Tests.StaticState.Statics.Cache is changed by Statics.Remember",
                "Proofmark.Architecture.Tests.StaticState.Statics.Counter is assignable",
                "Proofmark.Architecture.Tests.StaticState.Statics.MutableTable is changed by Statics.Increment",
                "Proofmark.Architecture.Tests.StaticState.Statics.Table is changed by Statics.Overwrite",
            ],
            Changing(typeof(StaticState).Assembly).Where(static f => f.Contains(".Statics.", StringComparison.Ordinal)));

    /// <summary>
    /// Each static field of an assembly's own types that changes after its type's initializer: one that isn't read-only,
    /// or a read-only array or collection that a method other than the initializer writes into.
    /// </summary>
    private static List<string> Changing(Assembly assembly)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        var changedBy = new Dictionary<FieldDefinition, string>();
        foreach (var method in module.GetTypes().SelectMany(static t => t.Methods).Where(static m => m.HasBody))
        {
            var code = method.Body.Instructions;
            for (var i = 0; i < code.Count; i++)
            {
                if (code[i].OpCode == OpCodes.Ldsfld
                    && code[i].Operand is FieldReference { DeclaringType.Scope: var scope } loaded && scope == module
                    && loaded.Resolve() is { IsInitOnly: true } field
                    && !(method.IsConstructor && method.IsStatic && method.DeclaringType == field.DeclaringType)
                    && Il.WritesInto(code, i, field.FieldType, Mutators))
                {
                    _ = changedBy.TryAdd(field, $"{Owner(method).Name}.{method.Name}");
                }
            }
        }

        return
        [
            .. module.GetTypes().Where(static t => !Generated(t))
                .SelectMany(static t => t.Fields)
                .Where(static f => f.IsStatic && !f.IsLiteral)
                .Select(f => !f.IsInitOnly ? $"{Display(f)} is assignable"
                    : changedBy.TryGetValue(f, out var by) ? $"{Display(f)} is changed by {by}" : null)
                .OfType<string>()
                .Order(StringComparer.Ordinal),
        ];
    }

    private static TypeDefinition Owner(MethodDefinition method)
    {
        var type = method.DeclaringType;
        while (Generated(type) && type.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type;
    }

    private static bool Generated(TypeDefinition type) =>
        type.Name[0] == '<'
        || type.CustomAttributes.Any(static a => a.AttributeType.FullName == typeof(CompilerGeneratedAttribute).FullName)
        || type.Namespace.StartsWith("Coverlet", StringComparison.Ordinal)
        || (type.Namespace == "Microsoft.CodeAnalysis" && type.Name == "EmbeddedAttribute")
        || (type.DeclaringType is { } outer && Generated(outer));

    // An auto-property's backing field is named for its property: <Cache>k__BackingField -> Cache.
    private static string Display(FieldDefinition field) =>
        $"{field.DeclaringType.FullName.Replace('/', '.')}.{(field.Name[0] == '<' ? field.Name[1..field.Name.IndexOf('>', StringComparison.Ordinal)] : field.Name)}";

    private static string Field(string fault) => fault[..fault.IndexOf(' ', StringComparison.Ordinal)];

    private static class Statics
    {
        public const int Constant = 1;

        public static readonly Version Version = new(1, 0);

        public static readonly int[] Lookup = [1, 2];

        public static readonly Dictionary<int, int> Built = new() { [1] = 1 };

        public static readonly int[] Table = [1];

        public static readonly int[] MutableTable = [1];

        public static readonly ConcurrentDictionary<int, int> Cache = new();

        public static int Counter = 1;

        public static string Assignable { get; set; } = "";

        public static int Read(int key) => Built.TryGetValue(key, out var value) ? value + Lookup[0] : Lookup.Length;

        public static void Overwrite(int value) => Table[0] = value;

        public static void Increment() => MutableTable[0]++;

        public static int Remember(int key) => Cache.GetOrAdd(key, static k => k + 1);
    }
}
