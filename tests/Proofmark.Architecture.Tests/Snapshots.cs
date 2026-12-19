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
    public void The_check_names_direct_collection_stores_and_allows_a_copy()
    {
        _ = new Shapes.Bad([1]);
        _ = new Shapes.Good([1]);

        using var module = ModuleDefinition.ReadModule(typeof(Snapshots).Assembly.Location);
        var bad = module.GetType(typeof(Shapes.Bad).FullName!.Replace('+', '/'));
        var good = module.GetType(typeof(Shapes.Good).FullName!.Replace('+', '/'));

        Assert.Equal(
            [$"{typeof(Shapes.Bad).FullName!.Replace('+', '.')} constructor stores collection parameter 'Items' in '<Items>k__BackingField' without copying it"],
            Faults(module, bad));
        Assert.Empty(Faults(module, good));
    }

    private static IEnumerable<TypeDefinition> PublicTypes(ModuleDefinition module) =>
        module.GetTypes().Where(static type =>
            !Generated(type)
            && (type.IsPublic
                || (type.IsNestedPublic
                    && type.DeclaringType is { } outer
                    && (outer.IsPublic || (outer.IsNestedPublic && outer.DeclaringType is null or { IsPublic: true })))));

    private static List<string> Faults(ModuleDefinition module, TypeDefinition type)
    {
        var faults = new List<string>();
        foreach (var constructor in type.Methods.Where(static method => method.IsConstructor && !method.IsStatic && !method.IsPrivate && method.HasBody))
        {
            var code = constructor.Body.Instructions;
            for (var i = 0; i < code.Count; i++)
            {
                if (code[i].OpCode != OpCodes.Stfld || code[i].Operand is not FieldReference field)
                {
                    continue;
                }

                var source = Previous(code, i);
                if (source is not { } load || Parameter(constructor, load) is not { } parameter)
                {
                    continue;
                }

                if (!IsCollection(parameter.ParameterType))
                {
                    continue;
                }

                faults.Add($"{Display(type)} constructor stores collection parameter '{parameter.Name}' in '{field.Name}' without copying it");
            }
        }

        return faults;
    }

    private static Instruction? Previous(Mono.Collections.Generic.Collection<Instruction> code, int at)
    {
        for (var i = at - 1; i >= 0; i--)
        {
            if (code[i].OpCode is not { Code: Code.Nop or Code.Castclass or Code.Box or Code.Unbox_Any })
            {
                return code[i];
            }
        }

        return null;
    }

    private static ParameterDefinition? Parameter(MethodDefinition method, Instruction instruction)
    {
        if (instruction.Operand is ParameterDefinition direct)
        {
            return direct;
        }

        var slot = instruction.OpCode.Code switch
        {
            Code.Ldarg_0 => 0,
            Code.Ldarg_1 => 1,
            Code.Ldarg_2 => 2,
            Code.Ldarg_3 => 3,
            _ => (int?)null,
        };
        if (slot is null)
        {
            return null;
        }

        var at = slot.Value - (method.HasThis ? 1 : 0);
        return at >= 0 && at < method.Parameters.Count ? method.Parameters[at] : null;
    }

    private static bool IsCollection(TypeReference type)
    {
        if (type.IsArray)
        {
            return true;
        }

        var name = type.GetElementType().FullName;
        if (name == "System.String")
        {
            return false;
        }

        return name is "System.Collections.IEnumerable" or "System.Collections.IList" or "System.Collections.ICollection"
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
            || name.StartsWith("System.Collections.Generic.HashSet`", StringComparison.Ordinal);
    }

    private static string Display(TypeDefinition type) => type.FullName.Replace('/', '.').Replace('+', '.');

    private static bool Generated(TypeDefinition type) =>
        type.Name[0] == '<'
        || type.CustomAttributes.Any(static a => a.AttributeType.FullName == typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute).FullName)
        || type.Namespace.StartsWith("Coverlet", StringComparison.Ordinal)
        || (type.Namespace == "Microsoft.CodeAnalysis" && type.Name == "EmbeddedAttribute");

    private static class Shapes
    {
        public sealed record Bad(IReadOnlyList<int> Items);

        public sealed class Good
        {
            public Good(IReadOnlyList<int> items) => Items = new System.Collections.ObjectModel.ReadOnlyCollection<int>([.. items]);

            public IReadOnlyList<int> Items { get; }
        }
    }
}
