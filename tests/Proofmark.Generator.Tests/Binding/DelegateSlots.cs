using Microsoft.CodeAnalysis;
using Proofmark.Generator.Binding;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// What a stand-in can stand in for at each delegate parameter: its arity, whether it returns nothing, what it returns
/// (a default, a completed task; nothing when the call infers a type argument from it), and its parameters' types where
/// generated code can name them.
/// </summary>
public sealed class DelegateSlots
{
    private const string Source = """
        using System;
        using System.Threading.Tasks;

        namespace Lib
        {
            public class Task { }

            public class Task<T> { }

            public static class Shapes
            {
                public static void NotDelegate(int x) { }
                public static void Void(Action<int, string> f) { }
                public static void Value<T>(Func<T, int> f) { }
                public static void Inferred<T>(Func<int, T> f) { }
                public static void InferredArray<T>(Func<int, T[]> f) { }
                public static void Array(Func<int, int[]> f) { }
                public static void Dynamic(Func<dynamic> f) { }
                public static void Done(Func<System.Threading.Tasks.Task> f) { }
                public static void Valued(Func<System.Threading.Tasks.Task<int>> f) { }
                public static void Pending(Func<ValueTask> f) { }
                public static void OwnTask(Func<Lib.Task> f) { }
                public static void OwnGenericTask(Func<Lib.Task<int>> f) { }
            }

            public class Box<T>
            {
                public void Later(Func<System.Threading.Tasks.Task<T>> f) { }
                public void Now(Func<T> f) { }
            }
        }
        """;

    [Theory]
    [InlineData("Shapes", "NotDelegate", "none")]
    [InlineData("Shapes", "Void", "2 void [int, string]")]
    [InlineData("Shapes", "Value", "1 default [?]")]
    [InlineData("Shapes", "Inferred", "1 defined by the claim [int]")]
    [InlineData("Shapes", "InferredArray", "1 defined by the claim [int]")]
    [InlineData("Shapes", "Array", "1 default [int]")]
    [InlineData("Shapes", "Dynamic", "0 default []")]
    [InlineData("Shapes", "Done", "0 global::System.Threading.Tasks.Task.CompletedTask []")]
    [InlineData("Shapes", "Valued", "0 global::System.Threading.Tasks.Task.FromResult<int>(default) []")]
    [InlineData("Shapes", "Pending", "0 default []")]
    [InlineData("Shapes", "OwnTask", "0 default []")]
    [InlineData("Shapes", "OwnGenericTask", "0 default []")]
    [InlineData("Box`1", "Later", "0 defined by the claim []")]
    [InlineData("Box`1", "Now", "0 default []")]
    public void A_delegate_parameter_is_a_slot(string type, string method, string slot)
    {
        var library = DocProject.Of(Source).Library;
        var symbol = library.GetTypeByMetadataName("Lib." + type)!.GetMembers(method).OfType<IMethodSymbol>().Single();

        Assert.Equal(slot, Text(DelegateSlot.Of(symbol.Parameters[0].Type, symbol)));
    }

    private static string Text(DelegateSlot? slot) => slot is null
        ? "none"
        : $"{slot.Arity} {(slot.ReturnsVoid ? "void" : slot.Result ?? "defined by the claim")} [{string.Join(", ", slot.Types.Select(t => t ?? "?"))}]";
}
