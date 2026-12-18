using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A claim exercises its documented member through any member C# dispatches between it and: an override along the
/// chain, or an interface member and its implementation, implicit or explicit, either way round. Another member stays
/// PM0531.
/// </summary>
public sealed class DispatchedMembers
{
    [Fact]
    public async Task An_override_or_an_implementation_exercises_the_documented_member()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public abstract class Base
            {
                /// <summary>F.</summary>
                /// <code>
                /// Derived() -- F() --> 2
                /// Base.Make() -- F() --> 2
                /// Derived() -- H() --> 9
                /// Derived() -- Count --> 1
                /// </code>
                public abstract int F();

                public int H() => 9;

                public int Count = 1;

                /// <summary>Size.</summary>
                /// <code>
                /// Derived() -- Size --> 7
                /// </code>
                public abstract int Size { get; }

                public static Base Make() => new Derived();
            }

            public sealed class Derived : Base
            {
                public override int F() => 2;

                public override int Size => 7;
            }

            public sealed class Other : Base
            {
                /// <summary>F, five.</summary>
                /// <code>
                /// Other.MakeOther() -- F() --> 5
                /// </code>
                public override int F() => 5;

                public override int Size => 5;

                public static Base MakeOther() => new Other();
            }

            public interface IShape
            {
                /// <summary>G.</summary>
                /// <code>
                /// Square() -- G() --> 3
                /// </code>
                int G();
            }

            public sealed class Square : IShape
            {
                public int G() => 3;
            }

            public sealed class Circle : IShape
            {
                /// <summary>G, four.</summary>
                /// <code>
                /// Circle.Make() -- G() --> 4
                /// </code>
                int IShape.G() => 4;

                public static IShape Make() => new Circle();
            }
            """).Generate("[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Derived), typeof(Lib.Square))]");

        Assert.Equal(
            [
                $"PM0531 /lib/Lib.cs(9,9): '{WalkingSkeleton.Printed("Derived() -- H() --> 9")}' calls Base.H(), never Base.F(): a claim exercises its documented member; write it as a call of F",
                $"PM0531 /lib/Lib.cs(10,9): '{WalkingSkeleton.Printed("Derived() -- Count --> 1")}' calls Base.Count, never Base.F(): a claim exercises its documented member; write it as a call of F",
            ],
            generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(6, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }
}
