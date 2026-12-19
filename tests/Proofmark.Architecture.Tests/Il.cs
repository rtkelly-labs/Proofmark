using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Proofmark.Architecture.Tests;

/// <summary>Small IL stack helpers shared by the static-state and side-effect guardrails.</summary>
internal static class Il
{
    /// <summary>
    /// Whether the collection loaded at <paramref name="load"/> is written into before it is consumed another way.
    /// Follows the value on the evaluation stack along the fall-through path, including array element addresses
    /// produced by <c>ldelema</c> and indirect stores. Reading it, returning it or copying it out is no change.
    /// </summary>
    public static bool WritesInto(
        Mono.Collections.Generic.Collection<Instruction> code,
        int load,
        TypeReference table,
        HashSet<string> mutators)
    {
        var stack = new List<bool> { true };
        for (var i = load + 1; i < code.Count; i++)
        {
            var instruction = code[i];
            if (instruction.OpCode.FlowControl is FlowControl.Branch or FlowControl.Return or FlowControl.Throw)
            {
                return false;
            }

            if (instruction.OpCode.Code == Code.Dup)
            {
                if (stack.Count == 0)
                {
                    return false;
                }

                stack.Add(stack[^1]);
                continue;
            }

            if (Pops(instruction) is not { } pops)
            {
                return false;
            }

            var values = Pop(stack, pops);
            var deepest = values.Count > 0 && values[^1];
            switch (instruction.OpCode.Code)
            {
                case Code.Stelem_Any or Code.Stelem_I or Code.Stelem_I1 or Code.Stelem_I2 or Code.Stelem_I4 or Code.Stelem_I8
                    or Code.Stelem_R4 or Code.Stelem_R8 or Code.Stelem_Ref:
                    return deepest;
                case Code.Ldelema:
                    stack.Add(deepest);
                    continue;
                case Code.Stind_I or Code.Stind_I1 or Code.Stind_I2 or Code.Stind_I4 or Code.Stind_I8
                    or Code.Stind_R4 or Code.Stind_R8 or Code.Stind_Ref or Code.Stobj or Code.Initobj:
                    return deepest;
                case Code.Call or Code.Callvirt:
                    if (instruction.Operand is MethodReference call
                        && mutators.Contains(call.Name)
                        && (Same(call.DeclaringType, table) || call.DeclaringType.FullName is "System.Array" or "System.Runtime.InteropServices.CollectionsMarshal")
                        && values.Exists(static value => value))
                    {
                        return true;
                    }

                    break;
            }

            var pushes = Pushes(instruction);
            for (var pushed = 0; pushed < pushes; pushed++)
            {
                stack.Add(false);
            }
        }

        return false;
    }

    /// <summary>The values popped by an instruction, top first; populates missing values conservatively as false.</summary>
    public static List<bool> Pop(List<bool> stack, int count)
    {
        var values = new List<bool>(count);
        for (var i = 0; i < count; i++)
        {
            values.Add(stack.Count > 0 ? Take(stack) : false);
        }

        return values;
    }

    public static int? Pops(Instruction instruction) => instruction.OpCode.StackBehaviourPop switch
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

    public static int Pushes(Instruction instruction) => instruction.OpCode.StackBehaviourPush switch
    {
        StackBehaviour.Push0 => 0,
        StackBehaviour.Push1_push1 => 2,
        StackBehaviour.Varpush => instruction.OpCode.Code == Code.Newobj
            || (instruction.Operand is MethodReference method && method.ReturnType.MetadataType != MetadataType.Void) ? 1 : 0,
        _ => 1,
    };

    public static bool Same(TypeReference a, TypeReference b) => a.GetElementType().FullName == b.GetElementType().FullName;

    private static bool Take(List<bool> stack)
    {
        var value = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        return value;
    }
}
