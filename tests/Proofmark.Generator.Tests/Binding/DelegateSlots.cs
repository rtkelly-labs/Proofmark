using Microsoft.CodeAnalysis;
using Proofmark.Generator.Binding;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// What a stand-in can stand in for at each delegate parameter: its arity, how it returns (nothing, a value, a task, a
/// task of a value; only System.Threading.Tasks' tasks count), whether its result's type is settled without it, and its
/// parameters' types where generated code can name them.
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
                public static void Deferred<T>(Func<int, ValueTask<T>> f) { }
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
    [InlineData("Shapes", "Void", "2 Void [int, string]")]
    [InlineData("Shapes", "Value", "1 Value [?]")]
    [InlineData("Shapes", "Inferred", "1 Value, unsettled [int]")]
    [InlineData("Shapes", "InferredArray", "1 Value, unsettled [int]")]
    [InlineData("Shapes", "Array", "1 Value [int]")]
    [InlineData("Shapes", "Dynamic", "0 Value []")]
    [InlineData("Shapes", "Done", "0 Task []")]
    [InlineData("Shapes", "Valued", "0 TaskOfValue []")]
    [InlineData("Shapes", "Pending", "0 Task []")]
    [InlineData("Shapes", "Deferred", "1 TaskOfValue, unsettled [int]")]
    [InlineData("Shapes", "OwnTask", "0 Value []")]
    [InlineData("Shapes", "OwnGenericTask", "0 Value []")]
    [InlineData("Box`1", "Later", "0 TaskOfValue []")]
    [InlineData("Box`1", "Now", "0 Value []")]
    public void A_delegate_parameter_is_a_slot(string type, string method, string slot)
    {
        var library = DocProject.Of(Source).Library;
        var symbol = library.GetTypeByMetadataName("Lib." + type)!.GetMembers(method).OfType<IMethodSymbol>().Single();

        Assert.Equal(slot, Text(DelegateSlot.Of(symbol.Parameters[0].Type, symbol)));
    }

    private static string Text(DelegateSlot? slot) => slot is null
        ? "none"
        : $"{slot.Arity} {slot.Returns}{(slot.Settled ? "" : ", unsettled")} [{string.Join(", ", slot.Types.Select(t => t ?? "?"))}]";
}
