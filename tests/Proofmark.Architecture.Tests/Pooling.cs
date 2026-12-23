using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace Proofmark.Architecture.Tests;

/// <summary>
/// Pooling and span-passing safety: only the two shared ref-struct helpers may touch <c>System.Buffers.ArrayPool</c>,
/// and no method or constructor may take either helper by value (they must be passed by <c>ref</c>).
/// </summary>
public sealed class Pooling
{
    private const string StateStack = "Proofmark.Oracle.StateStack";
    private const string PooledBuffer = "Proofmark.Expressions.PooledBuffer`1";

    private static readonly HashSet<string> Pooled = new(StringComparer.Ordinal) { StateStack, PooledBuffer };

    [Fact]
    public void Only_the_pooling_helpers_touch_ArrayPool()
    {
        var faults = Sources().SelectMany(static path => ArrayPoolFaults(path)).Distinct().Order(StringComparer.Ordinal).ToList();

        Assert.True(faults.Count == 0, "ArrayPool used outside StateStack/PooledBuffer:\n" + string.Join("\n", faults));
    }

    [Fact]
    public void Pooling_helpers_are_never_taken_by_value()
    {
        var faults = Sources().SelectMany(static path => ByValueFaults(path)).Distinct().Order(StringComparer.Ordinal).ToList();

        Assert.True(faults.Count == 0, "StateStack/PooledBuffer taken by value instead of by ref:\n" + string.Join("\n", faults));
    }

    private static IEnumerable<string> Sources() =>
        Src.All.SelectMany(static assembly => Src.Builds(assembly)).Select(static build => build.Path);

    private static IEnumerable<string> ArrayPoolFaults(string path)
    {
        using var module = ModuleDefinition.ReadModule(path);
        foreach (var type in module.GetTypes())
        {
            if (IsPooled(type))
            {
                continue;
            }

            foreach (var field in type.Fields)
            {
                if (ReferencesArrayPool(field.FieldType))
                {
                    yield return $"{type.FullName}.{field.Name} uses System.Buffers.ArrayPool";
                }
            }

            foreach (var method in type.Methods)
            {
                if (ReferencesArrayPool(method.ReturnType) || method.Parameters.Any(static parameter => ReferencesArrayPool(parameter.ParameterType)))
                {
                    yield return $"{method.FullName} signature uses System.Buffers.ArrayPool";
                    continue;
                }

                if (!method.HasBody)
                {
                    continue;
                }

                if (method.Body.Variables.Any(static variable => ReferencesArrayPool(variable.VariableType))
                    || method.Body.ExceptionHandlers.Any(static handler => ReferencesArrayPool(handler.CatchType)))
                {
                    yield return $"{method.FullName} locals or handlers use System.Buffers.ArrayPool";
                    continue;
                }

                if (method.Body.Instructions.Any(static instruction => InstructionUsesArrayPool(instruction)))
                {
                    yield return $"{method.FullName} uses System.Buffers.ArrayPool";
                }
            }
        }
    }

    private static IEnumerable<string> ByValueFaults(string path)
    {
        using var module = ModuleDefinition.ReadModule(path);
        foreach (var type in module.GetTypes())
        {
            foreach (var method in type.Methods)
            {
                foreach (var parameter in method.Parameters)
                {
                    var name = DefinitionName(parameter.ParameterType);
                    if (Pooled.Contains(name) && !parameter.ParameterType.IsByReference)
                    {
                        yield return $"{method.FullName} takes {name} by value; use ref";
                    }
                }
            }
        }
    }

    private static bool InstructionUsesArrayPool(Instruction instruction) => instruction.Operand switch
    {
        MethodReference method => ReferencesArrayPool(method.DeclaringType)
            || ReferencesArrayPool(method.ReturnType)
            || method.Parameters.Any(static parameter => ReferencesArrayPool(parameter.ParameterType))
            || (method is GenericInstanceMethod generic && generic.GenericArguments.Any(ReferencesArrayPool)),
        FieldReference field => ReferencesArrayPool(field.DeclaringType) || ReferencesArrayPool(field.FieldType),
        TypeReference type => ReferencesArrayPool(type),
        _ => false,
    };

    private static bool ReferencesArrayPool(TypeReference? type) => type switch
    {
        null => false,
        GenericInstanceType generic => ReferencesArrayPool(generic.ElementType) || generic.GenericArguments.Any(ReferencesArrayPool),
        TypeSpecification specification => ReferencesArrayPool(specification.ElementType),
        _ => IsArrayPool(type),
    };

    private static bool IsArrayPool(TypeReference type) =>
        DefinitionName(type) is "System.Buffers.ArrayPool`1" or "System.Buffers.ArrayPool";

    private static bool IsPooled(TypeDefinition type) => Pooled.Contains(TopName(type));

    private static string TopName(TypeReference type)
    {
        while (type.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type.FullName;
    }

    private static string DefinitionName(TypeReference type)
    {
        while (type is TypeSpecification specification && type is not GenericInstanceType)
        {
            type = specification.ElementType;
        }

        if (type is GenericInstanceType generic)
        {
            type = generic.ElementType;
        }

        return type.DeclaringType is { } declaring ? TopName(declaring) + "/" + type.Name : type.FullName;
    }
}
