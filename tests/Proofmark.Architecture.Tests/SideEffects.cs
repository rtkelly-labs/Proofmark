using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Xunit;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// A public method on a public value either returns a new value or leaves the receiver untouched: mutation is for
/// local builders and private helpers inside a call. The intentional stateful APIs (lazy caches and the test runtime's
/// recorders/builders) are listed here, each with why, so a new side effect is a decision rather than an accident.
/// Read from the IL of the built assemblies.
/// </summary>
public sealed class SideEffects
{
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["Proofmark.Expressions.Source.Locate"] = "memoizes line starts; racing threads build equal tables",
        ["Proofmark.Expressions.OperatorRules.Resolve"] = "may grow the shared identity-order cache allowed in StaticState",
        ["Proofmark.Hosting.FragmentWriter.Write"] = "the mutable fragment builder",
        ["Proofmark.Hosting.FragmentWriter.NewLine"] = "the mutable fragment builder",
        ["Proofmark.Testing.CallLog.Record"] = "the thread-safe call recorder",
        ["Proofmark.Testing.Fakes.FakeRecord.Record"] = "the thread-safe fake call recorder",
        ["Proofmark.Testing.Fakes.FakeRecord.RecordGet"] = "the thread-safe fake call recorder",
        ["Proofmark.Testing.Fakes.FakeRecord.RecordSet"] = "the thread-safe fake call recorder",
        ["Proofmark.Testing.Fakes.FakeRecord.Uncovered"] = "the fake's first uncovered call",
        ["Proofmark.Testing.ClaimProjections.Register"] = "the process-wide projection registry",
    };

    private static readonly HashSet<string> Mutators = new(StringComparer.Ordinal)
    {
        "Add", "AddOrUpdate", "AddRange", "Append", "AppendLine", "Clear", "Dequeue", "Enqueue", "ExceptWith",
        "GetOrAdd", "Insert", "IntersectWith", "Pop", "Push", "Remove", "RemoveAll", "RemoveAt", "Reverse",
        "set_Item", "Sort", "SymmetricExceptWith", "TryAdd", "TryDequeue", "TryPop", "TryRemove", "TryUpdate",
        "UnionWith", "Fill", "Resize", "GetValueRefOrAddDefault",
    };

    [Fact]
    public void Public_methods_on_values_do_not_mutate_state()
    {
        var faults = new List<string>();
        foreach (var assembly in Src.All)
        {
            using var module = ModuleDefinition.ReadModule(assembly.Location);
            faults = [.. faults, .. Faults(module, module.GetTypes().Where(IsPublic).ToList())];
        }

        var unlisted = faults.Where(fault => !Allowed.ContainsKey(Key(fault))).ToList();
        var stale = Allowed.Keys.Where(key => !faults.Any(fault => Key(fault) == key)).ToList();

        Assert.True(unlisted.Count == 0, "Public methods that mutate state:\n" + string.Join("\n", unlisted));
        Assert.True(stale.Count == 0, "Listed side effects, but no longer found:\n" + string.Join("\n", stale));
    }

    [Fact]
    public void The_check_names_public_mutations_and_ignores_local_work()
    {
        _ = new Shapes.Effects.Mutable();
        _ = new Shapes.Effects.Local();
        using var module = ModuleDefinition.ReadModule(typeof(SideEffects).Assembly.Location);
        var mutable = module.GetType(typeof(Shapes.Effects.Mutable).FullName!.Replace('+', '/'));
        var local = module.GetType(typeof(Shapes.Effects.Local).FullName!.Replace('+', '/'));

        Assert.Equal(
            [
                $"{typeof(Shapes.Effects.Mutable).FullName!.Replace('+', '.')}.Add mutates state; return a new value or add it to SideEffects.Allowed with a reason",
                $"{typeof(Shapes.Effects.Mutable).FullName!.Replace('+', '.')}.Bump mutates state; return a new value or add it to SideEffects.Allowed with a reason",
            ],
            Faults(module, [mutable]));
        Assert.Empty(Faults(module, [local]));
    }

    private static string Key(string fault) => fault[..fault.IndexOf(' ', StringComparison.Ordinal)];

    private static bool IsPublic(TypeDefinition type) =>
        !Generated(type)
        && (type.IsPublic || (type.IsNestedPublic && type.DeclaringType is { } outer && (outer.IsPublic || (outer.IsNestedPublic && outer.DeclaringType is null or { IsPublic: true }))));

    private static List<string> Faults(ModuleDefinition module, IReadOnlyList<TypeDefinition> types)
    {
        var direct = new HashSet<MethodDefinition>();
        foreach (var method in types.SelectMany(static type => type.Methods).Where(static method => method.HasBody && !method.IsConstructor && !IsSetter(method) && method.Name[0] != '<'))
        {
            if (Mutates(module, method))
            {
                direct.Add(method);
            }
        }

        var mutating = new HashSet<MethodDefinition>(direct);
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var method in types.SelectMany(static type => type.Methods).Where(static method => method.HasBody && !method.IsConstructor && !IsSetter(method) && method.Name[0] != '<'))
            {
                if (mutating.Contains(method) || !CallsOwnMutator(module, method, mutating))
                {
                    continue;
                }

                mutating.Add(method);
                changed = true;
            }
        }

        return
        [
            .. types
                .SelectMany(static type => type.Methods)
                .Where(static method => (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly) && !method.IsConstructor && !IsSetter(method))
                .Where(mutating.Contains)
                .Select(static method => $"{method.DeclaringType.FullName.Replace('/', '.')}.{method.Name} mutates state; return a new value or add it to SideEffects.Allowed with a reason")
                .Order(StringComparer.Ordinal),
        ];
    }

    private static bool IsSetter(MethodDefinition method) => method.IsSpecialName && method.Name.StartsWith("set_", StringComparison.Ordinal);

    private static bool CallsOwnMutator(ModuleDefinition module, MethodDefinition method, HashSet<MethodDefinition> mutating)
    {
        foreach (var instruction in method.Body.Instructions)
        {
            if (instruction.Operand is not MethodReference reference || reference.DeclaringType.Scope != module
                || reference.Resolve() is not { } called || called.DeclaringType != method.DeclaringType)
            {
                continue;
            }

            _ = module;
            if (mutating.Contains(called))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Mutates(ModuleDefinition module, MethodDefinition method)
    {
        var code = method.Body.Instructions;
        for (var i = 0; i < code.Count; i++)
        {
            var instruction = code[i];
            if (instruction.OpCode is { Code: Code.Stfld or Code.Stsfld }
                && instruction.Operand is FieldReference stored
                && stored.Resolve() is { } field
                && field.Module == module
                && IsUserField(field))
            {
                return true;
            }

            if (instruction.OpCode is { Code: Code.Ldfld or Code.Ldsfld }
                && instruction.Operand is FieldReference loaded
                && loaded.Resolve() is { } target
                && target.Module == module
                && IsUserField(target)
                && WritesInto(code, i, target.FieldType))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the field just loaded is written into by a mutating call or element store before it is consumed another
    /// way. Follows the stack along the fall-through path, as StaticState does for static tables.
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

    private static bool IsUserField(FieldDefinition field) =>
        field.Name[0] != '<' && !Generated(field.DeclaringType);

    private static bool Generated(TypeDefinition type) =>
        type.Name[0] == '<'
        || type.CustomAttributes.Any(static a => a.AttributeType.FullName == typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute).FullName)
        || type.Namespace.StartsWith("Coverlet", StringComparison.Ordinal)
        || (type.Namespace == "Microsoft.CodeAnalysis" && type.Name == "EmbeddedAttribute");

    private static class Shapes
    {
        public static class Effects
        {
            public sealed class Mutable
            {
                private readonly List<int> _values = [];
                private int _count;

                public void Add(int value) => _values.Add(value);

                public void Bump() => _count++;

                public int Read() => _count;
            }

            public sealed class Local
            {
                public static int Compute(int value)
                {
                    List<int> values = [value];
                    values.Add(value + 1);
                    return values.Count;
                }
            }
        }
    }
}
