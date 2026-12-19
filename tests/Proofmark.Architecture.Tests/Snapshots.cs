using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// A public value never shares a collection a caller passed to its constructor: the constructor copies it into a
/// snapshot, so changing the caller's list or array afterwards cannot change the value. Mutation inside a call scope
/// is still fine; what crosses the boundary must be frozen. Read from the IL of the built assemblies.
/// </summary>
public sealed class Snapshots
{
    private const int Copied = -2;
    private const int Existing = -1;

    [Fact]
    public void Constructors_of_public_types_copy_collection_arguments_before_storing_them()
    {
        var faults = new List<string>();
        foreach (var assembly in Src.All)
        {
            using var module = ModuleDefinition.ReadModule(assembly.Location);
            faults = [.. faults, .. PublicTypes(module).SelectMany(type => Faults(module, type))];
        }

        Assert.True(faults.Count == 0, "Public constructors that store a caller's collection directly:\n" + string.Join("\n", faults));
    }

    [Fact]
    public void The_check_names_direct_collection_stores_and_allows_copies_and_validation()
    {
        _ = new Shapes.Bad([1]);
        _ = new Shapes.Good([1]);
        _ = new Shapes.InitBad([1]);
        _ = new Shapes.NullChecked([1]);
        _ = new Shapes.CopiedThenStored([1]);
        _ = new Shapes.BadCustom(new Shapes.CallerList([1]));
        _ = new SnapshotOuter.Deep([1]);
        _ = new SnapshotHidden.Nested([1]);

        using var module = ModuleDefinition.ReadModule(typeof(Snapshots).Assembly.Location);
        var bad = module.GetType(typeof(Shapes.Bad).FullName!.Replace('+', '/'));
        var good = module.GetType(typeof(Shapes.Good).FullName!.Replace('+', '/'));
        var initBad = module.GetType(typeof(Shapes.InitBad).FullName!.Replace('+', '/'));
        var nullChecked = module.GetType(typeof(Shapes.NullChecked).FullName!.Replace('+', '/'));
        var copied = module.GetType(typeof(Shapes.CopiedThenStored).FullName!.Replace('+', '/'));
        var customBad = module.GetType(typeof(Shapes.BadCustom).FullName!.Replace('+', '/'));

        Assert.Equal(
            [$"{typeof(Shapes.Bad).FullName!.Replace('+', '.')} constructor stores collection parameter 'Items' in '<Items>k__BackingField' without copying it"],
            Faults(module, bad));
        Assert.Empty(Faults(module, good));
        Assert.Equal(
            [$"{typeof(Shapes.InitBad).FullName!.Replace('+', '.')} constructor stores collection parameter 'items' in property 'Items' without copying it"],
            Faults(module, initBad));
        Assert.Equal(
            [$"{typeof(Shapes.NullChecked).FullName!.Replace('+', '.')} constructor stores collection parameter 'items' in '<Items>k__BackingField' without copying it"],
            Faults(module, nullChecked));
        Assert.Empty(Faults(module, copied));
        Assert.Equal(
            [$"{typeof(Shapes.BadCustom).FullName!.Replace('+', '.')} constructor stores collection parameter 'items' in '<Items>k__BackingField' without copying it"],
            Faults(module, customBad));
        Assert.Contains(PublicTypes(module), type => type.FullName == typeof(SnapshotOuter.Deep).FullName!.Replace('+', '/'));
        Assert.DoesNotContain(PublicTypes(module), type => type.FullName == typeof(SnapshotHidden.Nested).FullName!.Replace('+', '/'));
    }

    private static IEnumerable<TypeDefinition> PublicTypes(ModuleDefinition module) =>
        module.GetTypes().Where(static type => Src.IsPublic(type) && !Generated(type));

    private static List<string> Faults(ModuleDefinition module, TypeDefinition type)
    {
        var faults = new List<string>();
        foreach (var constructor in type.Methods.Where(static method => method.IsConstructor && !method.IsStatic && !method.IsPrivate && method.HasBody))
        {
            foreach (var fault in DirectStores(module, constructor, type))
            {
                if (!faults.Contains(fault))
                {
                    faults.Add(fault);
                }
            }
        }

        return faults;
    }

    private static IEnumerable<string> DirectStores(ModuleDefinition module, MethodDefinition constructor, TypeDefinition type)
    {
        var code = constructor.Body.Instructions;
        if (code.Count == 0)
        {
            yield break;
        }

        var start = new FlowState();
        for (var i = 0; i < constructor.Parameters.Count; i++)
        {
            start.Arguments[i] = i;
        }

        var seen = new Dictionary<Instruction, FlowState>();
        var pending = new Queue<Instruction>();

        void Continue(Instruction? next, FlowState nextState) => Enqueue(next, nextState);

        void Enqueue(Instruction? target, FlowState nextState)
        {
            if (target is null)
            {
                return;
            }

            if (seen.TryGetValue(target, out var existing))
            {
                if (Merge(existing, nextState))
                {
                    pending.Enqueue(target);
                }
            }
            else
            {
                seen[target] = nextState.Clone();
                pending.Enqueue(target);
            }
        }

        Enqueue(code[0], start);
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            var state = seen[current].Clone();
            var kind = current.OpCode.Code;
            if (kind is Code.Nop or Code.Break)
            {
                Continue(current.Next, state);
                continue;
            }

            if (LoadArgument(constructor, current) is { } argument)
            {
                state.Stack.Add(state.Arguments.TryGetValue(argument, out var value) ? value : argument);
                Continue(current.Next, state);
                continue;
            }

            if (StoreArgument(constructor, current) is { } storedArgument)
            {
                state.Arguments[storedArgument] = Take(state.Stack);
                Continue(current.Next, state);
                continue;
            }

            if (LoadLocal(current) is { } loadedLocal)
            {
                state.Stack.Add(state.Locals.TryGetValue(loadedLocal, out var value) ? value : Copied);
                Continue(current.Next, state);
                continue;
            }

            if (StoreLocal(current) is { } storedLocal)
            {
                state.Locals[storedLocal] = Take(state.Stack);
                Continue(current.Next, state);
                continue;
            }

            switch (kind)
            {
                case Code.Dup when state.Stack.Count > 0:
                    state.Stack.Add(state.Stack[^1]);
                    Continue(current.Next, state);
                    continue;
                case Code.Stfld:
                    var fieldValues = Pop(state.Stack, 2);
                    if (fieldValues[0] >= 0 && IsParameterCollection(constructor, fieldValues[0])
                        && current.Operand is FieldReference field)
                    {
                        yield return Stored(constructor, type, fieldValues[0], field.Name);
                    }

                    Continue(current.Next, state);
                    continue;
                case Code.Stsfld:
                    _ = Pop(state.Stack, 1);
                    Continue(current.Next, state);
                    continue;
                case Code.Call or Code.Callvirt when current.Operand is MethodReference call:
                    var callValues = Pop(state.Stack, Il.Pops(current) ?? 0);
                    if (call.Name.StartsWith("set_", StringComparison.Ordinal)
                        && Same(call.DeclaringType, type)
                        && callValues[0] >= 0 && IsParameterCollection(constructor, callValues[0]))
                    {
                        yield return Stored(constructor, type, callValues[0], call.Name[4..]);
                    }

                    PushResult(current, state);
                    Continue(current.Next, state);
                    continue;
                case Code.Br or Code.Br_S:
                    Enqueue((Instruction?)current.Operand, state);
                    continue;
                case Code.Switch:
                    _ = Pop(state.Stack, 1);
                    if (current.Operand is Instruction[] targets)
                    {
                        foreach (var target in targets)
                        {
                            Enqueue(target, state);
                        }
                    }

                    Continue(current.Next, state);
                    continue;
                case Code.Ret or Code.Throw or Code.Rethrow or Code.Endfinally or Code.Endfilter:
                    continue;
            }

            if (current.OpCode.FlowControl is FlowControl.Cond_Branch)
            {
                _ = Pop(state.Stack, Il.Pops(current) ?? 0);
                Enqueue((Instruction?)current.Operand, state);
                Continue(current.Next, state);
                continue;
            }

            _ = Pop(state.Stack, Il.Pops(current) ?? 0);
            if (kind == Code.Newobj)
            {
                state.Stack.Add(Copied);
            }
            else
            {
                PushResult(current, state);
            }

            Continue(current.Next, state);
        }
    }

    private static string Stored(MethodDefinition constructor, TypeDefinition type, int parameterIndex, string target) =>
        $"{Display(type)} constructor stores collection parameter '{constructor.Parameters[parameterIndex].Name}' in "
        + (target.Length > 0 && target[0] == '<' ? $"'{target}'" : $"property '{target}'")
        + " without copying it";

    private static bool IsParameterCollection(MethodDefinition constructor, int parameterIndex) =>
        parameterIndex >= 0 && parameterIndex < constructor.Parameters.Count
        && IsCollection(constructor.Parameters[parameterIndex].ParameterType);

    private static void PushResult(Instruction instruction, FlowState state)
    {
        var pushes = Il.Pushes(instruction);
        for (var i = 0; i < pushes; i++)
        {
            state.Stack.Add(Copied);
        }
    }

    private static int Take(List<int> stack)
    {
        if (stack.Count == 0)
        {
            return Copied;
        }

        var value = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        return value;
    }

    private static List<int> Pop(List<int> stack, int count)
    {
        var values = new List<int>(count);
        for (var i = 0; i < count; i++)
        {
            values.Add(Take(stack));
        }

        return values;
    }

    private static bool Merge(FlowState existing, FlowState incoming)
    {
        var changed = false;
        if (existing.Stack.Count == incoming.Stack.Count)
        {
            for (var i = 0; i < existing.Stack.Count; i++)
            {
                var value = existing.Stack[i];
                changed |= MergeValue(ref value, incoming.Stack[i]);
                existing.Stack[i] = value;
            }
        }

        changed |= MergeMap(existing.Arguments, incoming.Arguments);
        changed |= MergeMap(existing.Locals, incoming.Locals);
        return changed;
    }

    private static bool MergeMap(Dictionary<int, int> existing, Dictionary<int, int> incoming)
    {
        var changed = false;
        foreach (var (key, value) in incoming)
        {
            if (!existing.TryGetValue(key, out var old))
            {
                existing[key] = value;
                changed = true;
            }
            else
            {
                changed |= MergeValue(ref old, value);
                existing[key] = old;
            }
        }

        return changed;
    }

    private static bool MergeValue(ref int existing, int incoming)
    {
        if (existing == incoming)
        {
            return false;
        }

        var merged = existing >= 0 ? existing : incoming >= 0 ? incoming : Existing;
        if (existing == merged)
        {
            return false;
        }

        existing = merged;
        return true;
    }

    private static int? LoadArgument(MethodDefinition method, Instruction instruction) =>
        ParameterIndex(method, instruction, loading: true);

    private static int? StoreArgument(MethodDefinition method, Instruction instruction) =>
        ParameterIndex(method, instruction, loading: false);

    private static int? ParameterIndex(MethodDefinition method, Instruction instruction, bool loading)
    {
        var code = instruction.OpCode.Code;
        if (loading && code is (Code.Ldarg_S or Code.Ldarg) && instruction.Operand is ParameterDefinition loaded)
        {
            return method.Parameters.IndexOf(loaded);
        }

        if (!loading && code is (Code.Starg_S or Code.Starg) && instruction.Operand is ParameterDefinition stored)
        {
            return method.Parameters.IndexOf(stored);
        }

        var slot = code switch
        {
            Code.Ldarg_0 when loading => 0,
            Code.Ldarg_1 when loading => 1,
            Code.Ldarg_2 when loading => 2,
            Code.Ldarg_3 when loading => 3,
            _ => (int?)null,
        };
        if (slot is null)
        {
            return null;
        }

        var at = slot.Value - (method.HasThis ? 1 : 0);
        return at >= 0 && at < method.Parameters.Count ? at : null;
    }

    private static int? LoadLocal(Instruction instruction) => LocalIndex(instruction, loading: true);

    private static int? StoreLocal(Instruction instruction) => LocalIndex(instruction, loading: false);

    private static int? LocalIndex(Instruction instruction, bool loading)
    {
        if (instruction.Operand is VariableDefinition variable)
        {
            return variable.Index;
        }

        var code = instruction.OpCode.Code;
        return code switch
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

    private static bool Same(TypeReference left, TypeReference right) =>
        left.GetElementType().FullName == right.GetElementType().FullName;

    private static bool IsCollection(TypeReference type) => IsCollection(type, []);

    private static bool IsCollection(TypeReference type, HashSet<string> seen)
    {
        if (type.IsArray)
        {
            return true;
        }

        var element = type.GetElementType();
        if (element.FullName == "System.String" || !seen.Add(element.FullName))
        {
            return false;
        }

        var name = element.FullName;
        if (name is "System.Collections.IEnumerable" or "System.Collections.IList" or "System.Collections.ICollection"
            or "System.Collections.IDictionary" or "System.Collections.ArrayList" or "System.Collections.Hashtable"
            || name.StartsWith("System.Collections.Generic.IEnumerable`", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.IReadOnlyList`", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.IReadOnlyCollection`", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.IReadOnlyDictionary`", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.IList`", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.ICollection`", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.IDictionary`", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.List`", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.Dictionary`", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.HashSet`", StringComparison.Ordinal))
        {
            return true;
        }

        TypeDefinition? definition;
        try
        {
            definition = element.Resolve();
        }
        catch (AssemblyResolutionException)
        {
            return false;
        }

        if (definition is null)
        {
            return false;
        }

        return definition.Interfaces.Any(interfaceType => IsCollection(interfaceType.InterfaceType, seen))
            || definition.BaseType is { } baseType && IsCollection(baseType, seen);
    }

    private static string Display(TypeDefinition type) => type.FullName.Replace('/', '.').Replace('+', '.');

    private static bool Generated(TypeDefinition type) =>
        type.Name[0] == '<'
        || type.CustomAttributes.Any(static a => a.AttributeType.FullName == typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute).FullName)
        || type.Namespace.StartsWith("Coverlet", StringComparison.Ordinal)
        || (type.Namespace == "Microsoft.CodeAnalysis" && type.Name == "EmbeddedAttribute");

    private sealed class FlowState
    {
        public List<int> Stack { get; } = [];

        public Dictionary<int, int> Arguments { get; } = [];

        public Dictionary<int, int> Locals { get; } = [];

        public FlowState Clone()
        {
            var copy = new FlowState();
            foreach (var item in Stack)
            {
                copy.Stack.Add(item);
            }
            foreach (var (key, value) in Arguments)
            {
                copy.Arguments[key] = value;
            }

            foreach (var (key, value) in Locals)
            {
                copy.Locals[key] = value;
            }

            return copy;
        }
    }

    private static class Shapes
    {
        public sealed record Bad(IReadOnlyList<int> Items);

        public sealed class Good
        {
            public Good(IReadOnlyList<int> items) => Items = new System.Collections.ObjectModel.ReadOnlyCollection<int>([.. items]);

            public IReadOnlyList<int> Items { get; }
        }

        public sealed class InitBad
        {
            public InitBad(IReadOnlyList<int> items) => Items = items;

            public IReadOnlyList<int> Items { get; init; } = [];
        }

        public sealed class NullChecked
        {
            public NullChecked(IReadOnlyList<int> items) => Items = items ?? throw new ArgumentNullException(nameof(items));

            public IReadOnlyList<int> Items { get; }
        }

        public sealed class CopiedThenStored
        {
            public CopiedThenStored(IReadOnlyList<int> items)
            {
                items = [.. items];
                Items = items;
            }

            public IReadOnlyList<int> Items { get; }
        }

        public sealed class BadCustom
        {
            public BadCustom(CallerList items) => Items = items;

            public IReadOnlyList<int> Items { get; }
        }

        public sealed class CallerList(IEnumerable<int> items) : IReadOnlyList<int>
        {
            private readonly int[] _items = [.. items];

            public int Count => _items.Length;

            public int this[int index] => _items[index];

            public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)_items).GetEnumerator();

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

    }
}

public static class SnapshotOuter
{
    public sealed class Deep
    {
        public Deep(IReadOnlyList<int> items) => Items = items;

        public IReadOnlyList<int> Items { get; }
    }
}

internal static class SnapshotHidden
{
    public sealed class Nested
    {
        public Nested(IReadOnlyList<int> items) => Items = items;

        public IReadOnlyList<int> Items { get; }
    }
}
