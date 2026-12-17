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
        // A memo that only grows; a racing thread builds an equal table, so any reader sees a correct one.
        ["Proofmark.Expressions.OperatorRules._identity"] = "the identity argument order, shared by every call without names",
        // Each generated test assembly registers its projections from a module initializer, keyed by type, so two
        // registrations of one type agree; a process holds one registry, as it holds one set of loaded types.
        ["Proofmark.Testing.ClaimProjections.Projections"] = "the projections generated tests register, keyed by type",
        // A memo under a lock: each code's descriptor is built once, equal however many compilations ask (pm-18's file).
        ["Proofmark.Generator.Binding.ClaimDiagnostics.Descriptors"] = "each diagnostic code's descriptor, built once under a lock",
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
                    && WritesInto(code, i, field.FieldType))
                {
                    changedBy.TryAdd(field, $"{Owner(method).Name}.{method.Name}");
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

    /// <summary>
    /// Whether the table just loaded is written into: followed on the evaluation stack, along the fall-through path (past
    /// a lambda cache's test, say), to the instruction that consumes it, which changes it if it stores an element into it or calls one of its own methods
    /// that adds, removes or overwrites (or Array's or CollectionsMarshal's, given it first). Reading it is no change,
    /// nor is storing it, passing it on or copying it out of (<c>[x, .. Table]</c>).
    /// </summary>
    private static bool WritesInto(Mono.Collections.Generic.Collection<Instruction> code, int load, TypeReference table)
    {
        var above = 0;
        for (var i = load + 1; i < code.Count; i++)
        {
            var instruction = code[i];
            if (instruction.OpCode.FlowControl is FlowControl.Branch or FlowControl.Return or FlowControl.Throw
                || Pops(instruction) is not { } pops)
            {
                return false;
            }

            if (pops > above)
            {
                // The table is consumed here, as the deepest operand when pops == above + 1.
                var first = pops == above + 1;
                return instruction.OpCode.Code switch
                {
                    Code.Stelem_Any or Code.Stelem_I or Code.Stelem_I1 or Code.Stelem_I2 or Code.Stelem_I4 or Code.Stelem_I8
                        or Code.Stelem_R4 or Code.Stelem_R8 or Code.Stelem_Ref => first,
                    Code.Call or Code.Callvirt => first && instruction.Operand is MethodReference call && Mutators.Contains(call.Name)
                        && (Same(call.DeclaringType, table) || call.DeclaringType.FullName is "System.Array" or "System.Runtime.InteropServices.CollectionsMarshal"),
                    Code.Dup => WritesInto(code, i, table),
                    _ => false,
                };
            }

            above += Pushes(instruction) - pops;
        }

        return false;
    }

    private static int? Pops(Instruction instruction) => instruction.OpCode.StackBehaviourPop switch
    {
        StackBehaviour.Pop0 => 0,
        StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
        StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi or StackBehaviour.Popi_popi8
            or StackBehaviour.Popi_popr4 or StackBehaviour.Popi_popr8 or StackBehaviour.Popref_pop1 or StackBehaviour.Popref_popi => 2,
        StackBehaviour.Popi_popi_popi or StackBehaviour.Popref_popi_popi or StackBehaviour.Popref_popi_popi8
            or StackBehaviour.Popref_popi_popr4 or StackBehaviour.Popref_popi_popr8 or StackBehaviour.Popref_popi_popref => 3,
        StackBehaviour.Varpop when instruction.Operand is MethodReference method =>
            method.Parameters.Count + (method.HasThis && instruction.OpCode.Code != Code.Newobj ? 1 : 0),
        _ => null,
    };

    private static int Pushes(Instruction instruction) => instruction.OpCode.StackBehaviourPush switch
    {
        StackBehaviour.Push0 => 0,
        StackBehaviour.Push1_push1 => 2,
        StackBehaviour.Varpush => instruction.OpCode.Code == Code.Newobj
            || (instruction.Operand is MethodReference method && method.ReturnType.MetadataType != MetadataType.Void) ? 1 : 0,
        _ => 1,
    };

    private static bool Same(TypeReference a, TypeReference b) => a.GetElementType().FullName == b.GetElementType().FullName;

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

        public static readonly ConcurrentDictionary<int, int> Cache = new();

        public static int Counter = 1;

        public static string Assignable { get; set; } = "";

        public static int Read(int key) => Built.TryGetValue(key, out var value) ? value + Lookup[0] : Lookup.Length;

        public static void Overwrite(int value) => Table[0] = value;

        public static int Remember(int key) => Cache.GetOrAdd(key, static k => k + 1);
    }
}
