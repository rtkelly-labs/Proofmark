using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// A public method on a public value either returns a new value or leaves the receiver untouched: mutation is for
/// local builders and private helpers inside a call. The intentional stateful APIs (the host's fragment builder and
/// the test runtime's recorders/builders) are listed here, each with why, so a new side effect is a decision rather
/// than an accident. Read from the IL of the built assemblies.
/// </summary>
public sealed class SideEffects
{
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["Proofmark.Hosting.FragmentWriter.NewLine"] = "Builds a fragment's text and source map by appending lines.",
        ["Proofmark.Hosting.FragmentWriter.Write"] = "Builds a fragment's text and source map by appending runs.",
        ["Proofmark.Testing.CallLog.Record"] = "Records each call a generated stand-in received.",
        ["Proofmark.Testing.Fakes.FakeRecord.Record"] = "Records each call a generated fake received.",
        ["Proofmark.Testing.Fakes.FakeRecord.RecordGet"] = "Records each property read a generated fake received.",
        ["Proofmark.Testing.Fakes.FakeRecord.RecordSet"] = "Records each property assignment a generated fake received.",
        ["Proofmark.Testing.Fakes.FakeRecord.Uncovered"] = "Remembers the first uncovered call for Verify.",
        ["Proofmark.Testing.ClaimProjections.Register"] = "Registers projections for generated test assemblies.",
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
            faults = [.. faults, .. Faults(module, module.GetTypes().Where(static type => Src.IsPublic(type) && !Generated(type)).ToList())];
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
        _ = new Shapes.Effects.Setter();
        _ = new Shapes.Effects.Lambda();
        _ = new Shapes.Effects.Async();
        _ = new Shapes.Effects.ArrayMutable();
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

    [Fact]
    public void The_check_allows_fresh_objects_but_finds_setters_lambdas_async_and_array_increments()
    {
        using var module = ModuleDefinition.ReadModule(typeof(SideEffects).Assembly.Location);
        TypeDefinition Type(string name) => module.GetType($"{typeof(Shapes.Effects).FullName!.Replace('+', '/')}/{name}")!;

        Assert.Empty(Faults(module, [Type("FreshCopy")]));
        Assert.Equal(
            [$"{typeof(Shapes.Effects.Setter).FullName!.Replace('+', '.')}.Bump mutates state; return a new value or add it to SideEffects.Allowed with a reason"],
            Faults(module, [Type("Setter")]));
        Assert.Equal(
            [$"{typeof(Shapes.Effects.Lambda).FullName!.Replace('+', '.')}.Bump mutates state; return a new value or add it to SideEffects.Allowed with a reason"],
            Faults(module, [Type("Lambda")]));
        Assert.Equal(
            [$"{typeof(Shapes.Effects.Async).FullName!.Replace('+', '.')}.BumpAsync mutates state; return a new value or add it to SideEffects.Allowed with a reason"],
            Faults(module, [Type("Async")]));
        Assert.Equal(
            [$"{typeof(Shapes.Effects.ArrayMutable).FullName!.Replace('+', '.')}.Increment mutates state; return a new value or add it to SideEffects.Allowed with a reason"],
            Faults(module, [Type("ArrayMutable")]));
    }

    private static string Key(string fault) => fault[..fault.IndexOf(' ', StringComparison.Ordinal)];

    private static List<string> Faults(ModuleDefinition module, IReadOnlyList<TypeDefinition> types)
    {
        var allTypes = types.SelectMany(Owned).Distinct().ToList();
        var methods = allTypes.SelectMany(static type => type.Methods).Where(static method => method.HasBody && !method.IsConstructor).ToList();
        var analyses = methods.ToDictionary(static method => method, method => Analyze(module, method));
        var mutating = analyses.Where(static pair => pair.Value.Mutates).Select(static pair => pair.Key).ToHashSet();
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var method in methods)
            {
                if (mutating.Contains(method) || !CallsOwnMutator(method, analyses, mutating))
                {
                    continue;
                }

                _ = mutating.Add(method);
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

    private static IEnumerable<TypeDefinition> Owned(TypeDefinition type)
    {
        yield return type;
        foreach (var nested in type.NestedTypes)
        {
            foreach (var inner in Owned(nested))
            {
                yield return inner;
            }
        }
    }

    private static bool CallsOwnMutator(MethodDefinition method, Dictionary<MethodDefinition, MethodAnalysis> analyses, HashSet<MethodDefinition> mutating)
    {
        if (analyses[method].Calls.Any(edge =>
            !edge.ReceiverFresh
            && mutating.Contains(edge.Called)
            && OwnCall(method, edge.Called)))
        {
            return true;
        }

        return method.DeclaringType.NestedTypes
            .Where(type => type.Name.StartsWith($"<{method.Name}>", StringComparison.Ordinal))
            .SelectMany(static type => type.Methods)
            .Any(mutating.Contains);
    }

    private static bool OwnCall(MethodDefinition method, MethodDefinition called) =>
        called.DeclaringType == method.DeclaringType
        || called.Name.StartsWith($"<{method.Name}>", StringComparison.Ordinal)
        || (called.DeclaringType.DeclaringType == method.DeclaringType
            && called.DeclaringType.Name.StartsWith($"<{method.Name}>", StringComparison.Ordinal));

    private static MethodAnalysis Analyze(ModuleDefinition module, MethodDefinition method)
    {
        var analysis = new MethodAnalysis();
        var stack = new List<bool>();
        var locals = new Dictionary<int, bool>();
        var code = method.Body.Instructions;
        for (var i = 0; i < code.Count; i++)
        {
            var instruction = code[i];
            var kind = instruction.OpCode.Code;
            if (LoadLocal(instruction) is { } loadLocal)
            {
                stack.Add(locals.TryGetValue(loadLocal, out var fresh) && fresh);
                continue;
            }

            if (StoreLocal(instruction) is { } storeLocal)
            {
                locals[storeLocal] = Take(stack);
                continue;
            }

            switch (kind)
            {
                case Code.Dup:
                    stack.Add(stack.Count > 0 && stack[^1]);
                    continue;
                case Code.Newobj:
                    _ = Pop(stack, Il.Pops(instruction) ?? 0);
                    stack.Add(true);
                    continue;
                case Code.Stfld:
                    var storeValues = Pop(stack, 2);
                    if (instruction.Operand is FieldReference stored
                        && stored.Resolve() is { } storedField
                        && storedField.Module == module
                        && IsUserField(storedField)
                        && !storeValues[1])
                    {
                        analysis.Mutates = true;
                    }

                    continue;
                case Code.Stsfld:
                    _ = Pop(stack, 1);
                    if (instruction.Operand is FieldReference staticStored
                        && staticStored.Resolve() is { } staticField
                        && staticField.Module == module
                        && IsUserField(staticField))
                    {
                        analysis.Mutates = true;
                    }

                    continue;
                case Code.Ldfld:
                    var objectFresh = Take(stack);
                    if (instruction.Operand is FieldReference loaded
                        && loaded.Resolve() is { } loadedField
                        && loadedField.Module == module
                        && IsUserField(loadedField)
                        && !objectFresh
                        && Il.WritesInto(code, i, loadedField.FieldType, Mutators))
                    {
                        analysis.Mutates = true;
                    }

                    stack.Add(false);
                    continue;
                case Code.Ldsfld:
                    if (instruction.Operand is FieldReference staticLoaded
                        && staticLoaded.Resolve() is { } staticLoadedField
                        && staticLoadedField.Module == module
                        && IsUserField(staticLoadedField)
                        && Il.WritesInto(code, i, staticLoadedField.FieldType, Mutators))
                    {
                        analysis.Mutates = true;
                    }

                    stack.Add(false);
                    continue;
                case Code.Ldftn or Code.Ldvirtftn:
                    if (instruction.Operand is MethodReference pointed && pointed.Resolve() is { } target && target.Module == module)
                    {
                        analysis.Calls.Add(new CallEdge(target, ReceiverFresh: false));
                    }

                    stack.Add(false);
                    continue;
                case Code.Call or Code.Callvirt:
                    var pops = Il.Pops(instruction) ?? 0;
                    var receiverFresh = instruction.Operand is MethodReference instance && instance.HasThis
                        && pops > 0 && stack.Count >= pops && stack[stack.Count - pops];
                    _ = Pop(stack, pops);
                    if (instruction.Operand is MethodReference call && call.Resolve() is { } called && called.Module == module)
                    {
                        analysis.Calls.Add(new CallEdge(called, receiverFresh));
                    }

                    if (Il.Pushes(instruction) > 0)
                    {
                        stack.Add(false);
                    }

                    continue;
            }

            _ = Pop(stack, Il.Pops(instruction) ?? 0);
            for (var pushed = 0; pushed < Il.Pushes(instruction); pushed++)
            {
                stack.Add(false);
            }
        }

        return analysis;
    }

    private static bool Take(List<bool> stack)
    {
        if (stack.Count == 0)
        {
            return false;
        }

        var value = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        return value;
    }

    private static List<bool> Pop(List<bool> stack, int count)
    {
        var values = new List<bool>(count);
        for (var i = 0; i < count; i++)
        {
            values.Add(Take(stack));
        }

        return values;
    }

    private static int? LoadLocal(Instruction instruction) => LocalIndex(instruction, loading: true);

    private static int? StoreLocal(Instruction instruction) => LocalIndex(instruction, loading: false);

    private static int? LocalIndex(Instruction instruction, bool loading)
    {
        if (instruction.Operand is VariableDefinition variable)
        {
            return variable.Index;
        }

        return instruction.OpCode.Code switch
        {
            Code.Ldloc_0 when loading => 0,
            Code.Ldloc_1 when loading => 1,
            Code.Ldloc_2 when loading => 2,
            Code.Ldloc_3 when loading => 3,
            Code.Stloc_0 when !loading => 0,
            Code.Stloc_1 when !loading => 1,
            Code.Stloc_2 when !loading => 2,
            Code.Stloc_3 when !loading => 3,
            _ => null,
        };
    }

    private static bool IsSetter(MethodDefinition method) => method.IsSpecialName && method.Name.StartsWith("set_", StringComparison.Ordinal);

    private static bool IsUserField(FieldDefinition field) =>
        !Generated(field.DeclaringType)
        && (field.Name[0] != '<' || field.Name.EndsWith(">k__BackingField", StringComparison.Ordinal));

    private static bool Generated(TypeDefinition type) =>
        type.Name[0] == '<'
        || type.CustomAttributes.Any(static a => a.AttributeType.FullName == typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute).FullName)
        || type.Namespace.StartsWith("Coverlet", StringComparison.Ordinal)
        || (type.Namespace == "Microsoft.CodeAnalysis" && type.Name == "EmbeddedAttribute")
        || (type.DeclaringType is { } outer && Generated(outer));

    private sealed record CallEdge(MethodDefinition Called, bool ReceiverFresh);

    private sealed class MethodAnalysis
    {
        public bool Mutates { get; set; }

        public List<CallEdge> Calls { get; } = [];
    }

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

            public sealed class FreshCopy
            {
                private int _count;

                public static FreshCopy With(int count)
                {
                    var copy = new FreshCopy();
                    copy.BumpTo(count);
                    return copy;
                }

                public int Read() => _count;

                private void BumpTo(int count) => _count = count;
            }

            public sealed class Setter
            {
                private int _count;

                private int Count
                {
                    get => _count;
                    set => _count = value;
                }

                public void Bump() => Count++;

                public int Read() => Count;
            }

            public sealed class Lambda
            {
                private int _count;

                public void Bump()
                {
                    Action bump = () => _count++;
                    bump();
                }

                public int Read() => _count;
            }

            public sealed class Async
            {
                private int _count;

                public async Task BumpAsync()
                {
                    await Task.CompletedTask;
                    _count++;
                }

                public int Read() => _count;
            }

            public sealed class ArrayMutable
            {
                private static readonly int[] Table = [1];

                public static void Increment() => Table[0]++;

                public static int Read() => Table[0];
            }
        }
    }
}
