using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A tag is a registered value with no type of its place's own (<c>None</c>), or a registered method whose type
/// parameters only its result names (<c>Fail&lt;T&gt;(params string[])</c>), which C# binds to another overload. The
/// documented member's type parameters are solved from the claim's typed inputs, lambdas' constants and typed outcome;
/// a tag at a place they close is written as that type, and a tag at a place that stays open is PM0527.
/// </summary>
public sealed class TypedTags
{
    private const string Lib = """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Lib;

        public readonly struct Nothing { }

        public readonly struct Plain { }

        public readonly struct Bad<T> { }

        public sealed class Option<T>
        {
            private readonly T _value = default!;

            public Option() { }

            public Option(T value) => (_value, HasValue) = (value, true);

            public bool HasValue { get; }

            public T Value => _value;

            public static implicit operator Option<T>(Nothing nothing) => new();

            /// <summary>Whether it holds nothing.</summary>
            /// <code>
            /// None -- IsNone --> true
            /// </code>
            public bool IsNone => !HasValue;
        }

        public sealed class Result<T>
        {
            public Result(T value) => (Value, Errors) = (value, []);

            public Result(IEnumerable<string> errors) => Errors = [.. errors];

            public T Value { get; } = default!;

            public string[] Errors { get; }

            public override bool Equals(object? other) => other is Result<T> result
                && EqualityComparer<T>.Default.Equals(result.Value, Value) && result.Errors.SequenceEqual(Errors);

            public override int GetHashCode() => Errors.Length;
        }

        public static class Options
        {
            /// <summary>The value, or the fallback.</summary>
            /// <code>
            /// None -- Or("x") --> "x"
            /// None, "x", "y" -- Or() --> "x"
            /// </code>
            public static T Or<T>(this Option<T> option, T fallback) => option.HasValue ? option.Value : fallback;

            /// <summary>The first value either holds.</summary>
            /// <code>
            /// None, Some(2u) -- First() --> 2u
            /// None, Some(1.5) -- First() --> 1.5
            /// None, Some(true) -- First() --> true
            /// None, Some(9999999999) -- First() --> 9999999999
            /// Empty, Some(1) -- First() --> 1
            /// Nil, Some(1) -- First() --> 1
            /// None, Many([1, 2]) -- First() --> [1, 2]
            /// None, Bag([1, 2]) -- First() --> 1
            /// None, Some([1, 1 + 1]) -- First() --> [1, 2]
            /// None, Wrap([1]) -- First() --> 1
            /// </code>
            public static T First<T>(Option<T> first, Option<T> second) => first.HasValue ? first.Value : second.Value;
        }

        public static class Results
        {
            /// <summary>The value, or what the errors give.</summary>
            /// <code>
            /// Fail(["no"]) -- Value(e => 0) --> 0
            /// Fail() -- Value(e => 0) --> 0
            /// </code>
            public static T Value<T>(Result<T> result, Func<IEnumerable<string>, T> orElse) => result.Errors.Length == 0 ? result.Value : orElse(result.Errors);

            /// <summary>How many succeed.</summary>
            /// <code>
            /// [Ok(1), Fail(["no"])] -- Count() --> 1
            /// </code>
            public static int Count<T>(IEnumerable<Result<T>> results) => results.Count(r => r.Errors.Length == 0);

            /// <summary>Each step on the value, until one fails.</summary>
            /// <code>
            /// Ok(2) -- Then(x => Fail(["no"]), x => Ok(x + 1)) --> Fail(["no"])
            /// </code>
            public static Result<T> Then<T>(Result<T> first, params Func<T, Result<T>>[] steps) =>
                steps.Aggregate(first, (result, step) => result.Errors.Length == 0 ? step(result.Value) : result);

            /// <summary>How many there are.</summary>
            /// <code>
            /// Ok(1), Fail(["no"]) -- All() --> 2
            /// [Ok(1), Fail(["no"])] -- All() --> 2
            /// </code>
            public static int All<T>(params Result<T>[] results) => results.Length;

            /// <summary>The value, mapped.</summary>
            /// <code>
            /// Fail(["no"]) -- Map(x => x + 1) --> Fail(["no"])
            /// </code>
            public static Result<U> Map<T, U>(Result<T> result, Func<T, U> map) =>
                result.Errors.Length == 0 ? new Result<U>(map(result.Value)) : new Result<U>(result.Errors);

            /// <summary>The lowest.</summary>
            /// <code>
            /// [1] -- Lowest() --> 1
            /// </code>
            public static int Lowest<T>(IComparable<T> value) => 1;

            /// <summary>The value, or the fallback, once the option comes.</summary>
            /// <code>
            /// None -- OrLater("x") --> "x"
            /// </code>
            public static T OrLater<T>(System.Threading.Tasks.Task<Option<T>> option, T fallback) =>
                option.Result.HasValue ? option.Result.Value : fallback;

            /// <summary>Each step on the value, until one fails.</summary>
            /// <code>
            /// Ok(2) -- Chain(x => Ok(x + 1)) --> Ok(3)
            /// </code>
            public static Result<T> Chain<T>(Result<T> first, params Func<T, Result<T>>[] steps) => Then(first, steps);

            /// <summary>How many there are.</summary>
            /// <code>
            /// [Fail(["no"])] -- Gather() --> 1
            /// </code>
            public static int Gather<T>(params Result<T>[] results) => results.Length;

            /// <summary>The value, or what the errors give, once it comes.</summary>
            /// <code>
            /// Fail(["no"]) -- ValueAsync(e => 0) --> 0
            /// </code>
            public static System.Threading.Tasks.Task<T> ValueAsync<T>(Result<T> result, Func<IEnumerable<string>, System.Threading.Tasks.Task<T>> orElse) =>
                result.Errors.Length == 0 ? System.Threading.Tasks.Task.FromResult(result.Value) : orElse(result.Errors);

            /// <summary>Runs the action on the value.</summary>
            /// <code>
            /// Ok(1) -- Each(x => x + 1) --> 1
            /// </code>
            public static int Each<T>(Result<T> result, Action<T> act) => 1;

            /// <summary>Touches it.</summary>
            /// <code>
            /// None -- Touch() --> 1
            /// </code>
            public static void Touch<T>(Option<T> option) { }

            /// <summary>Whether either holds a value.</summary>
            /// <code>
            /// None, Some(-9999999999) -- Has() --> true
            /// None, Bag([Some(1), None]) -- Has() --> true
            /// None, Wrap(1) -- Has() --> true
            /// None, Bag([1 + 1, 2]) -- Has() --> true
            /// None, Some([1]) -- Has() --> true
            /// </code>
            public static bool Has<T>(Option<T> first, Option<T> second) => first.HasValue || second.HasValue;

            /// <summary>The value given.</summary>
            /// <code>
            /// Some(1) -- Keep(x => 1) --> 1
            /// </code>
            public static T Keep<T>(Option<T> option, T value) => value;

            /// <summary>The label given.</summary>
            /// <code>
            /// Some(1) -- Label(x => 1) --> "x"
            /// </code>
            public static string Label<T>(Option<T> option, string text) => text;
        }
        """;

    private const string Tags = """
        [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tests.Tags))]

        namespace Tests
        {
            public static class Tags
            {
                public static Lib.Nothing None => default;

                public static readonly Lib.Nothing Empty;

                public static Lib.Nothing Nil() => default;

                public static Lib.Option<T> Some<T>(T value) => new(value);

                public static Lib.Option<T> Some<T>(Lib.Option<T> value) => value;

                public static Lib.Option<T[]> Many<T>(T[] items) => new(items);

                public static Lib.Option<T> Bag<T>(System.Collections.Generic.IEnumerable<T> items) => new(System.Linq.Enumerable.First(items));

                public static Lib.Option<T> Wrap<T>(T[] items) => new(items[0]);

                public static Lib.Option<T[]> Wrap<T>(T items) => new([items]);

                public static Lib.Result<T> Ok<T>(T value) => new(value);

                public static Lib.Result<T> Fail<T>(params string[] errors) => new(errors);

                public static Lib.Result<T> Fail<T>(System.Collections.Generic.IEnumerable<string> errors) => new(errors);

                public static Lib.Plain Fail(params string[] errors) => default;

                public static Lib.Bad<System.Collections.Generic.IEnumerable<TError>> Fail<TError>(params TError[] errors) => default;
            }
        }
        """;

    [Fact]
    public async Task A_tag_takes_the_type_its_place_is_solved_to_or_is_PM0527()
    {
        var generated = DocProject.Of(Lib).Generate(Tags);

        Assert.Equal(
            [
                $"PM0527 {DocProject.LibPath}(29,9): '{WalkingSkeleton.Printed("None -- IsNone --> true")}' never says what type None is, so Option<T>.IsNone has nothing to take its type arguments from; give the input a value of the type it means, such as [1] or Some(1)",
                $"PM0524 {DocProject.LibPath}(55,9): '{WalkingSkeleton.Printed("None, \"x\", \"y\" -- Or() --> \"x\"")}' does not compile against Options.Or<T>(Option<T>, T): No overload for method 'Or' takes 3 arguments",
                $"PM0524 {DocProject.LibPath}(80,9): '{WalkingSkeleton.Printed("Fail() -- Value(e => 0) --> 0")}' does not compile against Results.Value<T>(Result<T>, Func<IEnumerable<string>, T>): The call is ambiguous between the following methods or properties: 'Tags.Fail<T>(params string[])' and 'Tags.Fail<TError>(params TError[])'",
                $"PM0527 {DocProject.LibPath}(106,9): '{WalkingSkeleton.Printed("Fail([\"no\"]) -- Map(x => x + 1) --> Fail([\"no\"])")}' never says what type Fail([\"no\"]) is, so Results.Map<T, U>(Result<T>, Func<T, U>) has nothing to take its type arguments from; give the input a value of the type it means, such as [1] or Some(1)",
                $"PM0524 {DocProject.LibPath}(113,9): '{WalkingSkeleton.Printed("[1] -- Lowest() --> 1")}' does not compile against Results.Lowest<T>(IComparable<T>): The type arguments for method 'Results.Lowest<T>(IComparable<T>)' cannot be inferred from the usage. Try specifying the type arguments explicitly.",
                $"PM0527 {DocProject.LibPath}(132,9): '{WalkingSkeleton.Printed("[Fail([\"no\"])] -- Gather() --> 1")}' never says what type Fail([\"no\"]) is, so Results.Gather<T>(params Result<T>[]) has nothing to take its type arguments from; give the input a value of the type it means, such as [1] or Some(1)",
                $"PM0524 {DocProject.LibPath}(145,9): '{WalkingSkeleton.Printed("Ok(1) -- Each(x => x + 1) --> 1")}' does not compile against Results.Each<T>(Result<T>, Action<T>): Only assignment, call, increment, decrement, await, and new object expressions can be used as a statement",
                $"PM0527 {DocProject.LibPath}(151,9): '{WalkingSkeleton.Printed("None -- Touch() --> 1")}' never says what type None is, so Results.Touch<T>(Option<T>) has nothing to take its type arguments from; give the input a value of the type it means, such as [1] or Some(1)",
                $"PM0524 {DocProject.LibPath}(167,9): '{WalkingSkeleton.Printed("Some(1) -- Keep(x => 1) --> 1")}' does not compile against Results.Keep<T>(Option<T>, T): Cannot convert lambda expression to type 'int' because it is not a delegate type",
                $"PM0524 {DocProject.LibPath}(173,9): '{WalkingSkeleton.Printed("Some(1) -- Label(x => 1) --> \"x\"")}' does not compile against Results.Label<T>(Option<T>, string): Cannot convert lambda expression to type 'string' because it is not a delegate type",
            ],
            generated.Diagnostics);
        var sources = string.Concat(generated.Sources.Values);
        Assert.Contains("global::Lib.Results.OrLater(global::System.Threading.Tasks.Task.FromResult(((global::Lib.Option<string>)(global::Tests.Tags.None))), \"x\")", sources, StringComparison.Ordinal);
        Assert.Contains("global::Lib.Results.Value(global::Tests.Tags.Fail<int>(new[] { \"no\" }), e => 0)", sources, StringComparison.Ordinal);
        Assert.Contains("new global::Lib.Result<int>[] { global::Tests.Tags.Ok(1), global::Tests.Tags.Fail<int>(new[] { \"no\" }) }", sources, StringComparison.Ordinal);
        Assert.Contains("async e => { await global::System.Threading.Tasks.Task.CompletedTask; return 0; }", sources, StringComparison.Ordinal);
        Assert.Contains("x => global::Tests.Tags.Fail<int>(new[] { \"no\" }), x => global::Tests.Tags.Ok<int>((x + 1))", sources, StringComparison.Ordinal);
        var outcomes = await generated.RunTests();
        Assert.Equal(24, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }
}
