namespace Proofmark.Generator.Tests.Oracle;

/// <summary>
/// Miniature C# target libraries paired with valid .claims files and controlled single-fault mutations. Each mutation changes one thing about a valid claim
/// or header (or one wiring class) and expects one PM code.
/// </summary>
internal static class CompilerCases
{
    private const string CalcLib = """
        namespace Lib;

        public static class Calc
        {
            public static int Add(int a, int b) => a + b;
            public static int Add(int a, int b, int c) => a + b + c;
            public static int Less(int a, int b) => a - b;
            public static string Show(int value) => "int";
            public static string Show(long value) => "long";
            public static int Count<T>(System.Collections.Generic.IEnumerable<T> items) => 0;
            public static int Count<T>(System.Collections.Generic.IEnumerable<T> items, System.Func<T, bool> keep) => 1;
        }
        """;

    private const string MoneyLib = """
        using System;

        namespace Lib;

        public readonly record struct Money(decimal Amount)
        {
            public decimal Cents => Amount * 100m;
            public Money Twice() => new(Amount * 2m);
            public static Money operator +(Money a, Money b) => new(a.Amount + b.Amount);
            public static Money operator -(Money a, Money b) => new(a.Amount - b.Amount);
            public static Money operator -(Money a) => new(-a.Amount);
            public static implicit operator Money(decimal amount) => new(amount);
            public static explicit operator decimal(Money money) => money.Amount;
        }

        public readonly record struct Box(int Value)
        {
            public Box(int a, int b) : this(a + b) { }
            public Box(string a) : this(int.Parse(a)) { }
            public static implicit operator Box(int value) => new(value);
            public static implicit operator Box(string value) => new(int.Parse(value));
            public static explicit operator int(Box box) => box.Value;
            public static Box operator +(Box a, Box b) => new(a.Value + b.Value);
            public static Box operator -(Box a) => new(-a.Value);
        }
        """;

    private const string GenericLib = """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Lib;

        public sealed class Boxed<T>(T value)
        {
            public T Value => value;
        }

        public static class Seq
        {
            public static bool Any<T>(IEnumerable<T> items) => items.Any();
            public static Boxed<T> Wrap<T>(T value) => new(value);
            public static int Pick<T>(IEnumerable<T> items, Func<T, bool> keep) => items.Count(keep);
            public static T First<T>(IEnumerable<T> items) => items.First();
        }
        """;

    private const string OutcomeLib = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;

        namespace Lib;

        public sealed record Failure(string Message);

        public sealed class EmptyText() : Exception("no text");

        public sealed class Result(object? value, string message)
        {
            public object? Value => value;
            public string Message => message;
        }

        public sealed class Boxed<T>(T value)
        {
            public T Value => value;
        }

        public static class Text
        {
            public static Result Parse(string text) => int.TryParse(text, out var n) ? new(n, "") : new(null, "not a number");
            public static List<int> Split(string text) => [.. text.Split(',').Select(int.Parse)];
            public static Dictionary<string, int> Tally(string text) => text.Split(' ').GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());
            public static int Length(string text) => text.Length == 0 ? throw new EmptyText() : text.Length;
            public static int OrElse(int? value, Func<int> fallback) => value ?? fallback();
            public static void Each(int[] items, Action<int> visit) => Array.ForEach(items, visit);
            public static Boxed<T> Wrap<T>(T value) => new(value);
            public static int Apply(int x, Func<int, int> f) => f(x);
            public static int Apply2(int n, Func<int, int> f) => n == 0 ? 0 : f(n);
            public static async Task<int> SumAsync(int a, Task<int> b) => a + await b;
            public static async ValueTask<int> HalfAsync(ValueTask<int> n) => await n / 2;
            public static async Task<int> MapAsync(int x, Func<int, Task<int>> f) => await f(x);
        }
        """;

    private const string OutcomeRegistration = """
        using Proofmark.Testing;

        [assembly: ProofmarkFunctions(typeof(Tags))]

        public static class Tags
        {
            public static Lib.Result Ok(object? value) => new(value, "");
            public static Lib.Failure Fail(string message) => new(message);
            public static Lib.Boxed<T> Box<T>(T value) => new(value);

            [ProofmarkProjection]
            public static object CompareAs(Lib.Result result) => result.Value is { } value ? ("Ok", value) : new Lib.Failure(result.Message);

            [ProofmarkProjection]
            public static object CompareAs<T>(Lib.Boxed<T> boxed) => ("Box", boxed.Value);
        }
        """;

    private const string ShopLib = """
        using System.Threading.Tasks;

        namespace Shop;

        public interface IPayments { Task<string> Charge(string card, decimal amount); }

        public interface IInventory { int Stock(string item); int Level { get; } void Ping(); }

        public interface IOrders { Task<string> Place(string item, string card); }

        public sealed class Orders(IPayments payments, IInventory inventory) : IOrders
        {
            public async Task<string> Place(string item, string card)
            {
                if (inventory.Stock(item) == 0)
                {
                    return "out of stock";
                }

                return await payments.Charge(card, 120m) == "declined" ? "payment required" : "placed";
            }
        }
        """;

    private const string ShopWiring = """
        using Proofmark.Testing.Wiring;

        namespace Shop.Tests;

        [ProofmarkWiring]
        public partial class OrdersWiring
        {
            public Shop.IOrders Orders(Shop.IPayments payments, Shop.IInventory inventory) => new Shop.Orders(payments, inventory);
        }
        """;

    private static WalkCase Valid(string id, string feature, string library, string claims, string? test = null, bool doc = false, string? mutation = null) =>
        new(id, feature, library, test, claims, doc, Mutation: mutation);

    private static WalkCase Diag(string id, string feature, string library, string claims, string code, string? test = null, bool doc = false, bool referenced = true, string? mutation = "single-fault", bool timings = false) =>
        new(id, feature, library, test, claims, doc, referenced, timings, ExpectedDiagnostic: code, Mutation: mutation);

    private static WalkCase Runtime(string id, string feature, string library, string claims, string code, string? test = null, bool doc = false, string? mutation = "single-fault") =>
        new(id, feature, library, test, claims, doc, ExpectedRuntime: code, Mutation: mutation);

    public static List<WalkCase> All()
    {
        var cases = new List<WalkCase>();
        AddMethodMatrix(cases);
        AddOverloads(cases);
        AddGenerics(cases);
        AddRecordsAndConversions(cases);
        AddOutcomesTagsLambdasAsync(cases);
        AddWiring(cases);
        AddDiagnosticMutations(cases);
        AddDocClaims(cases);
        return cases;
    }

    // 1. Synthesized method matrix: arity 0..3 x return type int/long, each with valid claim and single-fault mutations.
    private static void AddMethodMatrix(List<WalkCase> cases)
    {
        foreach (var type in new[] { "int", "long" })
        {
            foreach (var arity in Enumerable.Range(0, 4))
            {
                var name = $"M_{type}_{arity}";
                var parameters = string.Join(", ", Enumerable.Range(1, arity).Select(i => $"{type} x{i}"));
                var sum = arity == 0 ? "0" : string.Join(" + ", Enumerable.Range(1, arity).Select(i => $"x{i}"));
                var library = $$"""
                    namespace Lib;
                    public static class {{name}}
                    {
                        public static {{type}} Op({{parameters}}) => {{sum}};
                    }
                    """;
                var inputValues = string.Join(", ", Enumerable.Range(1, arity));
                var expected = arity * (arity + 1) / 2;
                var header = $"Lib.{name}.Op";
                var validLine = arity == 0 ? $"Op() --> 0" : $"{inputValues} -- Op() --> {expected}";
                cases.Add(Valid($"method.{type}.arity{arity}.valid", $"method/{type}/arity-{arity}", library, $"{header}\n    {validLine}\n"));

                var wrongArity = arity == 1 ? "1, 2 -- Op() --> 1" : "1 -- Op() --> 1";
                cases.Add(Diag($"method.{type}.arity{arity}.wrong-arity", $"method/{type}/arity-{arity}", library, $"{header}\n    {wrongArity}\n", "PM0524", mutation: "wrong arity"));

                var wrongType = arity == 0 ? null : $"{string.Join(", ", Enumerable.Repeat("\"x\"", 1).Concat(Enumerable.Range(2, Math.Max(0, arity - 1)).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))))} -- Op() --> {expected}";
                if (wrongType is not null)
                {
                    cases.Add(Diag($"method.{type}.arity{arity}.wrong-type", $"method/{type}/arity-{arity}", library, $"{header}\n    {wrongType}\n", "PM0524", mutation: "argument type"));
                }

                var wrongOutcome = arity == 0 ? "Op() --> 1" : $"{inputValues} -- Op() --> {expected + 1}";
                cases.Add(Runtime($"method.{type}.arity{arity}.wrong-outcome", $"method/{type}/arity-{arity}", library, $"{header}\n    {wrongOutcome}\n", "PM0501", mutation: "outcome value"));
            }
        }

        // Compile-time overflow in a placed CEL input literal (docs 07-binding / PlacedInputs).
        cases.Add(Diag(
            "method.int.overflow",
            "method/int/overflow",
            """
            namespace Lib;
            public static class Calc { public static int Add(int a, int b) => a + b; }
            """,
            """
            Lib.Calc.Add
                2147483647 + 1 - 1, 0 -- Add() --> 2147483647
            """,
            "PM0524",
            mutation: "compile-time overflow"));
    }

    // 2. Overloads, params, holes, generic headers.
    private static void AddOverloads(List<WalkCase> cases)
    {
        cases.Add(Valid(
            "overloads.valid.header-narrows",
            "overloads/holes-and-arity",
            CalcLib,
            """
            Lib.Calc.Add
                2, 3 -- Add() --> 5
                2, 3, 4 -- Add() --> 9
            Lib.Calc.Show(int)
                1 -- Show() --> "int"
            Lib.Calc.Show(long)
                1 -- Show() --> "long"
            Lib.Calc.Count[_]
                [1, 2] -- Count() --> 0
            Lib.Calc.Count[_](IEnumerable[_], Func[_, bool])
                [1, 2] -- Count(x => x > 1) --> 1
            """));
        cases.Add(Diag(
            "overloads.ambiguous-header",
            "overloads/ambiguous-header",
            CalcLib,
            """
            Lib.Calc.Show
                1 -- Show() --> "int"
            """,
            "PM0521",
            mutation: "header names two overloads with no holes"));
        cases.Add(Diag(
            "overloads.no-member-fits",
            "overloads/none-of-header",
            CalcLib,
            """
            Lib.Calc.Add
                1 -- Add() --> 1
            """,
            "PM0531",
            mutation: "claim calls none of the overloads the header names"));
        cases.Add(Diag(
            "overloads.wrong-type",
            "overloads/type-mismatch",
            CalcLib,
            """
            Lib.Calc.Add
                2, "three" -- Add() --> 5
            """,
            "PM0524",
            mutation: "argument type"));
        cases.Add(Diag(
            "overloads.unpinned-params",
            "overloads/generic-params",
            """
            namespace Lib;
            public static class Errors
            {
                public static int Count<TError>(params TError[] errors) => errors.Length;
                public static int Count<T>(params string[] errors) => 0;
            }
            """,
            """
            M:Lib.Errors.Count``1(``0[])
                "a", "b" -- Count() --> 2
            """,
            "PM0531",
            mutation: "C# picks another overload than the documented one"));
        cases.Add(Valid(
            "overloads.params-valid",
            "overloads/params",
            """
            namespace Lib;
            public static class Joiner
            {
                public static string Join(params int[] values) => string.Join(",", values);
                public static string Join(string separator, int a, int b) => $"{a}{separator}{b}";
            }
            """,
            """
            Lib.Joiner.Join(_)
                Join(1, 2, 3, 4) --> "1,2,3,4"
            Lib.Joiner.Join(_, _, _)
                Join("-", 1, 2) --> "1-2"
            """));
    }

    // 3. Generics: inference, open type parameters, lambdas, type mismatch.
    private static void AddGenerics(List<WalkCase> cases)
    {
        cases.Add(Valid(
            "generics.valid",
            "generics/inference",
            GenericLib,
            """
            using Lib
            Seq.Any
                [1, 2] -- Any() --> true
            Lib.Seq.Pick
                [1, 2, 3] -- Pick(x => x > 1) --> 2
            Lib.Seq.First
                [1] -- First() --> 1
            Lib.Seq.Wrap
                1 -- Wrap() --> Box(1)
            """,
            """
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tags))]
            public static class Tags
            {
                public static Lib.Boxed<T> Box<T>(T value) => new(value);

                [Proofmark.Testing.ProofmarkProjection]
                public static object CompareAs<T>(Lib.Boxed<T> boxed) => ("Box", boxed.Value);
            }
            """));
        cases.Add(Diag(
            "generics.unfixed-type",
            "generics/untyped-hole",
            GenericLib,
            """
            using Lib
            Seq.Any
                [] -- Any() --> false
            """,
            "PM0527",
            mutation: "empty list fixes no T"));
        cases.Add(Diag(
            "generics.lambda-wrong-type",
            "generics/lambda-type",
            GenericLib,
            """
            Lib.Seq.Pick
                [1, 2] -- Pick(x => x) --> 2
            """,
            "PM0524",
            mutation: "lambda result not bool"));
        cases.Add(Diag(
            "generics.wrong-input",
            "generics/input-type",
            GenericLib,
            """
            Lib.Seq.First
                1, 2 -- First() --> 1
            """,
            "PM0524",
            mutation: "wrong arity for generic member"));
        cases.Add(Diag(
            "generics.nested-untyped",
            "generics/nested-projection",
            """
            using System.Collections.Generic;
            namespace Lib;
            public sealed class Boxed<T>(T value) { public T Value => value; }
            public static class P {
                public static Boxed<T> Wrap<T>(T value) => new(value);
                public static int Pick<T>(IEnumerable<T> items, System.Func<T, bool> keep) => 0;
            }
            """,
            """
            Lib.P.Pick
                [] -- Pick(x => true) --> 0
            """,
            "PM0527",
            mutation: "list and lambda fix no T"));
    }

    // 4. Records, constructors, properties, operators, conversions.
    private static void AddRecordsAndConversions(List<WalkCase> cases)
    {
        cases.Add(Valid(
            "records.valid",
            "records/structs-operators-conversions",
            MoneyLib,
            """
            using Lib
            Money.Twice
                Money(2) -- Twice() --> Money(4)
            Money.Cents
                Money(2) -- Cents --> 200
            Money.operator +
                Money(1) + Money(2) --> Money(3)
            Money.operator -(_, _)
                Money(3) - Money(1) --> Money(2)
            Money.operator -(_)
                -Money(1) --> Money(-1)
            Money.implicit operator Money(decimal)
                2.5 --> Money(2.5)
            Money.explicit operator decimal
                Money(2.5) --> 2.5
            Box(_, _)
                Box(1, 2) -- Value --> 3
            Box(string)
                Box("3") -- Value --> 3
            Box.Value
                Box(3) -- Value --> 3
            Box.implicit operator Box(int)
                3 --> Box(3)
            Box.explicit operator int
                Box(3) --> 3
            Box.operator +
                Box(1) + Box(2) --> Box(3)
            Box.operator -(_)
                -Box(1) --> Box(-1)
            """));
        cases.Add(Diag(
            "records.property-not-read",
            "records/property-unused",
            MoneyLib,
            """
            Lib.Money.Cents
                Money(2) --> Money(2)
            """,
            "PM0531",
            mutation: "claim never reads documented property"));
        cases.Add(Runtime(
            "records.wrong-outcome",
            "records/outcome-value",
            MoneyLib,
            """
            Lib.Money.Twice
                Money(2) -- Twice() --> Money(5)
            """,
            "PM0501",
            mutation: "outcome value"));
        cases.Add(Diag(
            "records.ambiguous-conversion",
            "records/conversion-overload",
            MoneyLib,
            """
            Lib.Box.implicit operator Box
                3 --> Box(3)
            """,
            "PM0521",
            mutation: "two implicit conversions with no holes"));
        cases.Add(Diag(
            "records.bad-constructor-arity",
            "records/constructor-overload",
            MoneyLib,
            """
            Lib.Box(_)
                Box(1, 2) -- Value --> 3
            """,
            "PM0531",
            mutation: "constructor header narrows to one argument"));
        cases.Add(Diag(
            "records.bad-input",
            "records/input-type",
            MoneyLib,
            """
            Lib.Box.Value
                Box(true) -- Value --> 1
            """,
            "PM0524",
            mutation: "argument type"));
        cases.Add(Diag(
            "records.operator-not-run",
            "records/operator-mismatch",
            """
            namespace Lib;
            public readonly record struct Money(long Cents)
            {
                public static Money operator +(Money a, Money b) => new(a.Cents + b.Cents);
                public static Money operator +(Money a, long b) => new(a.Cents + b);
            }
            """,
            """
            Lib.Money.operator +(Lib.Money, long)
                Money(1) + Money(2) --> Money(3)
            """,
            "PM0531",
            mutation: "operator claim runs another overload"));
    }

    // 5. Outcomes, Result-like tags, projections, holes, lambdas, stand-ins, async.
    private static void AddOutcomesTagsLambdasAsync(List<WalkCase> cases)
    {
        cases.Add(Valid(
            "outcomes.valid.tags-holes-lambdas",
            "outcomes/tags-holes-lambdas",
            OutcomeLib,
            """
            using Lib
            Text.Parse
                "1" -- Parse() --> Ok(1)
                "x" -- Parse() --> Fail(_)
            Text.Split
                "1,2,3" -- Split() --> [_, 2, _]
                "1,x" -- Split() --> throws System.FormatException
            Text.Tally
                "a b a" -- Tally() --> {"a": 2, "b": 1}
            Text.Length
                "" -- Length() --> throws Lib.EmptyText
            Text.OrElse
                5 -- OrElse(f) --> 5    (f not called)
                5 -- OrElse(() => 99) --> 5    (fallback not called)
            Text.Apply
                3 -- Apply(x => x * 2) --> 6
            Text.Each
                [1, 2] -- Each(f) --> f(1) runs
            Text.Wrap
                1 -- Wrap() --> Box(1)
            """,
            OutcomeRegistration));
        cases.Add(Valid(
            "outcomes.valid.async",
            "outcomes/async",
            OutcomeLib,
            """
            using Lib
            Text.SumAsync
                1, 2 -- SumAsync() --> 3
            Text.MapAsync
                2 -- MapAsync(x => x + 1) --> 3
            Text.HalfAsync
                4 -- HalfAsync() --> 2
            """,
            OutcomeRegistration));
        cases.Add(Runtime(
            "outcomes.wrong-projection",
            "outcomes/projection-value",
            OutcomeLib,
            """
            using Lib
            Text.Parse
                "1" -- Parse() --> Ok(2)
            """,
            "PM0501",
            OutcomeRegistration,
            mutation: "outcome value"));
        cases.Add(Runtime(
            "outcomes.not-called-violated",
            "outcomes/stand-in-note",
            OutcomeLib,
            """
            using Lib
            Text.OrElse
                null -- OrElse(f) --> 0    (f not called)
            """,
            "PM0502",
            OutcomeRegistration,
            mutation: "f was called"));
        cases.Add(Runtime(
            "outcomes.standin-call-mismatch",
            "outcomes/stand-in-runs",
            OutcomeLib,
            """
            using Lib
            Text.Each
                [2] -- Each(f) --> f(1) runs
            """,
            "PM0501",
            OutcomeRegistration,
            mutation: "stand-in argument mismatch"));
        cases.Add(Diag(
            "outcomes.hole-outside",
            "outcomes/hole",
            OutcomeLib,
            """
            using Lib
            Text.Split
                "1" -- Split() --> _
            """,
            "PM0522",
            OutcomeRegistration,
            mutation: "bare hole as outcome"));
        cases.Add(Diag(
            "outcomes.given-unwired",
            "outcomes/given",
            CalcLib,
            """
            Lib.Calc.Add
                2, 3 -- Add() --> 5    given f() == 1
            """,
            "PM0522",
            mutation: "Given without wiring"));
        cases.Add(Diag(
            "outcomes.note-runs",
            "outcomes/note",
            CalcLib,
            """
            Lib.Calc.Add
                2, 3 -- Add() --> 5    (log(1) runs)
            """,
            "PM0510",
            mutation: "note claims runs"));
        cases.Add(Diag(
            "outcomes.await",
            "outcomes/no-async",
            """
            namespace Lib;
            public static class Calc { public static int Add(int a, int b) => a + b; }
            """,
            """
            Lib.Calc.Add
                await Add(2, 3) --> 5
            """,
            "PM0511",
            mutation: "await keyword"));
        cases.Add(Diag(
            "outcomes.undefined-standin",
            "outcomes/stand-in-undefined",
            CalcLib,
            """
            Lib.Calc.Add
                f(2), 3 -- Add() --> 5
            """,
            "PM0525",
            mutation: "undefined stand-in"));
        cases.Add(Diag(
            "outcomes.note-undefined-standin",
            "outcomes/stand-in-note",
            CalcLib,
            """
            Lib.Calc.Add
                2, 3 -- Add() --> 5    (log not called)
            """,
            "PM0525",
            mutation: "note on stand-in not passed"));
        cases.Add(Diag(
            "outcomes.empty-map",
            "outcomes/untyped-map",
            CalcLib,
            """
            Lib.Calc.Add
                2, 3 -- Add() --> {}
            """,
            "PM0522",
            mutation: "empty map literal"));
    }

    // 6. Wiring interfaces and fakes.
    private static void AddWiring(List<WalkCase> cases)
    {
        const string placeHeader = "Shop.IOrders.Place";
        cases.Add(Valid(
            "wiring.valid",
            "wiring/interfaces-fakes",
            ShopLib,
            $$"""
            {{placeHeader}}
                _orders.Place("tea", "card") --> "out of stock"    given _inventory.Stock("tea") == 0    (_payments.Charge not called)
                _orders.Place("tea", "card") --> "payment required"    given _inventory.Stock("tea") == 3    given _payments.Charge("card", 120) == "declined"
                _orders -- Place("tea", "card") --> "out of stock"    given _inventory.Stock("tea") == 0    given _inventory.Level == 5
            """,
            ShopWiring));
        cases.Add(Runtime(
            "wiring.uncovered-call",
            "wiring/fake-given",
            ShopLib,
            $$"""
            {{placeHeader}}
                _orders.Place("mug", "card") --> "out of stock"    given _inventory.Stock("tea") == 0
            """,
            "PM0801",
            ShopWiring,
            mutation: "call not covered by Given"));
        cases.Add(Runtime(
            "wiring.wrong-outcome",
            "wiring/outcome-value",
            ShopLib,
            $$"""
            {{placeHeader}}
                _orders.Place("tea", "card") --> "placed"    given _inventory.Stock("tea") == 0
            """,
            "PM0501",
            ShopWiring,
            mutation: "outcome value"));
        cases.Add(Runtime(
            "wiring.not-called-violated",
            "wiring/not-called",
            ShopLib,
            $$"""
            {{placeHeader}}
                _orders.Place("tea", "card") --> "placed"    given _inventory.Stock("tea") == 3    given _payments.Charge("card", 120) == "ok"    (_payments.Charge not called)
            """,
            "PM0502",
            ShopWiring,
            mutation: "wired fake called"));
        cases.Add(Diag(
            "wiring.unknown-name",
            "wiring/names",
            ShopLib,
            $$"""
            {{placeHeader}}
                _shop.Place("tea", "card") --> "placed"
            """,
            "PM0813",
            ShopWiring,
            mutation: "scenario names unknown collaborator"));
        cases.Add(Diag(
            "wiring.given-on-wired",
            "wiring/given-on-wired",
            ShopLib,
            $$"""
            {{placeHeader}}
                _orders.Place("tea", "card") --> "placed"    given _orders.Place("tea", "card") == "x"
            """,
            "PM0812",
            ShopWiring,
            mutation: "Given on wired collaborator"));
        cases.Add(Diag(
            "wiring.given-on-void",
            "wiring/given-void",
            ShopLib,
            $$"""
            {{placeHeader}}
                _orders.Place("tea", "card") --> "placed"    given _inventory.Ping() == 1
            """,
            "PM0815",
            ShopWiring,
            mutation: "Given on void member"));
        cases.Add(Diag(
            "wiring.given-twice",
            "wiring/given-twice",
            ShopLib,
            $$"""
            {{placeHeader}}
                _orders.Place("tea", "card") --> "placed"    given _inventory.Stock("tea") == 0    given _inventory.Stock("tea") == 5
            """,
            "PM0816",
            ShopWiring,
            mutation: "duplicate Given"));
        cases.Add(Diag(
            "wiring.bad-given-type",
            "wiring/given-type",
            ShopLib,
            $$"""
            {{placeHeader}}
                _orders.Place("tea", "card") --> "placed"    given _inventory.Stock("tea") == "many"
            """,
            "PM0524",
            ShopWiring,
            mutation: "Given value type"));
        cases.Add(Diag(
            "wiring.multiple-wirings",
            "wiring/multiple-wirings",
            ShopLib,
            $$"""
            {{placeHeader}}
                _orders.Place("tea", "card") --> "placed"
            """,
            "PM0522",
            ShopWiring + """

            [ProofmarkWiring]
            public partial class ExtraWiring { }
            """,
            mutation: "two [ProofmarkWiring] classes"));

        // Wiring-class shape mutations (generator errors at the test project's wiring class).
        const string minimalClaim = "Shop.IOrders.Place\n    _orders.Place(\"tea\", \"card\") --> \"placed\"\n";
        cases.Add(Diag(
            "wiring.class-not-partial",
            "wiring/wiring-class",
            ShopLib,
            minimalClaim,
            "PM0805",
            """
            using Proofmark.Testing.Wiring;
            namespace Shop.Tests;
            [ProofmarkWiring]
            public class OrdersWiring
            {
                public Shop.IOrders Orders(Shop.IPayments payments, Shop.IInventory inventory) => new Shop.Orders(payments, inventory);
            }
            """,
            mutation: "class not partial"));
        cases.Add(Diag(
            "wiring.class-static",
            "wiring/wiring-class",
            ShopLib,
            minimalClaim,
            "PM0806",
            """
            using Proofmark.Testing.Wiring;
            namespace Shop.Tests;
            [ProofmarkWiring]
            public static partial class OrdersWiring
            {
                public static Shop.IOrders Orders(Shop.IPayments payments, Shop.IInventory inventory) => new Shop.Orders(payments, inventory);
            }
            """,
            mutation: "static wiring class"));
        cases.Add(Diag(
            "wiring.method-private",
            "wiring/wiring-class",
            ShopLib,
            minimalClaim,
            "PM0807",
            """
            using Proofmark.Testing.Wiring;
            namespace Shop.Tests;
            [ProofmarkWiring]
            public partial class OrdersWiring
            {
                private Shop.IOrders Orders(Shop.IPayments payments, Shop.IInventory inventory) => new Shop.Orders(payments, inventory);
            }
            """,
            mutation: "private wiring method"));
        cases.Add(Diag(
            "wiring.wired-twice",
            "wiring/wiring-class",
            ShopLib,
            minimalClaim,
            "PM0808",
            """
            using Proofmark.Testing.Wiring;
            namespace Shop.Tests;
            [ProofmarkWiring]
            public partial class OrdersWiring
            {
                public Shop.IOrders Orders(Shop.IPayments payments, Shop.IInventory inventory) => new Shop.Orders(payments, inventory);
                public Shop.IOrders StubOrders(Shop.IPayments payments, Shop.IInventory inventory) => new Shop.Orders(payments, inventory);
            }
            """,
            mutation: "two methods wire IOrders"));
        cases.Add(Diag(
            "wiring.bad-parameter",
            "wiring/wiring-class",
            ShopLib,
            minimalClaim,
            "PM0809",
            """
            using Proofmark.Testing.Wiring;
            namespace Shop.Tests;
            [ProofmarkWiring]
            public partial class OrdersWiring
            {
                public Shop.IOrders Orders(Shop.IPayments payments, int retries) => new Shop.Orders(payments, null!);
            }
            """,
            mutation: "wiring parameter not an interface"));
        cases.Add(Diag(
            "wiring.circle",
            "wiring/wiring-class",
            ShopLib,
            minimalClaim,
            "PM0810",
            """
            using Proofmark.Testing.Wiring;
            namespace Shop.Tests;
            [ProofmarkWiring]
            public partial class OrdersWiring
            {
                public Shop.IOrders Orders(Shop.IPayments payments, Shop.IInventory inventory) => new Shop.Orders(payments, inventory);
                public Shop.IPayments Payments(Shop.IOrders orders) => null!;
            }
            """,
            mutation: "wiring methods form a cycle"));
        cases.Add(Diag(
            "wiring.name-means-two",
            "wiring/wiring-class",
            ShopLib,
            minimalClaim,
            "PM0811",
            """
            using Proofmark.Testing.Wiring;
            namespace Shop.Tests;
            [ProofmarkWiring]
            public partial class OrdersWiring
            {
                public Shop.IOrders Orders(Shop.IPayments store, Shop.IInventory inventory) => new Shop.Orders(store, inventory);
                public Shop.IPayments Payments(Shop.IInventory store) => null!;
            }
            """,
            mutation: "same parameter name means two interfaces"));
        cases.Add(Diag(
            "wiring.event-fake",
            "wiring/event",
            ShopLib,
            "Shop.IOrders.Place\n    _orders.Place(\"tea\", \"card\") --> \"placed\"    given _clock.Hour == 1\n",
            "PM0814",
            """
            using Proofmark.Testing.Wiring;
            namespace Shop
            {
                public interface IClock { event System.Action Ticked; int Hour { get; } }
            }
            namespace Shop.Tests
            {
                [ProofmarkWiring]
                public partial class OrdersWiring
                {
                    public Shop.IOrders Orders(Shop.IPayments payments, Shop.IInventory inventory, Shop.IClock clock) => new Shop.Orders(payments, inventory);
                }
            }
            """,
            mutation: "fake interface has an event"));
    }

    // 7. Header, reference, name and file-level diagnostic mutations.
    private static void AddDiagnosticMutations(List<WalkCase> cases)
    {
        cases.Add(Diag(
            "diag.unknown-name",
            "diag/unknown-name",
            CalcLib,
            """
            Lib.Calc.Add
                2, 3 -- Add() --> Sum(5)
            """,
            "PM0520",
            mutation: "unregistered name"));
        cases.Add(Diag(
            "diag.unknown-using",
            "diag/unknown-namespace",
            CalcLib,
            """
            using Lib.Nope
            Calc.Add
                2, 3 -- Add() --> 5
            """,
            "PM0520",
            mutation: "using names no namespace"));
        cases.Add(Diag(
            "diag.ambiguous-registration",
            "diag/ambiguous-registration",
            CalcLib,
            """
            Lib.Calc.Add
                2, 3 -- Add() --> Twice(2) + 1
            """,
            "PM0521",
            """
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(A), typeof(B))]
            public static class A { public static int Twice(int x) => x * 2; }
            public static class B { public static int Twice(int x) => x + x; }
            """,
            mutation: "two registered classes define a name"));
        cases.Add(Diag(
            "diag.two-using-namespaces",
            "diag/ambiguous-import",
            """
            namespace Lib.A { public static class Calc { public static int Add(int a, int b) => a + b; } }
            namespace Lib.B { public static class Calc { public static int Add(int a, int b) => a + b; } }
            """,
            """
            using Lib.A
            using Lib.B
            Calc.Add
                2, 3 -- Add() --> 5
            """,
            "PM0521",
            mutation: "two imports hold same type name"));
        cases.Add(Diag(
            "diag.member-not-in-references",
            "diag/missing-member",
            CalcLib,
            """
            Lib.Calc.Nope
                2, 3 -- Nope() --> 5
            """,
            "PM0523",
            mutation: "header names absent member"));
        cases.Add(Diag(
            "diag.unreferenced-library",
            "diag/missing-reference",
            """
            namespace Lib;
            public static class Calc
            {
                /// <code>
                /// 2, 3 -- Add() --> 5
                /// </code>
                public static int Add(int a, int b) => a + b;
            }
            """,
            "",
            "PM0523",
            doc: true,
            referenced: false,
            mutation: "test project does not reference library"));
        cases.Add(Diag(
            "diag.header-type",
            "diag/claims-header",
            CalcLib,
            "T:Lib.Calc\n    2, 3 -- Add() --> 5\n",
            "PM0529",
            mutation: "T: header names a type"));
        cases.Add(Diag(
            "diag.header-field",
            "diag/claims-header",
            CalcLib + "\npublic static class Holder { public static readonly int Zero = 0; }",
            "F:Lib.Holder.Zero\n    Zero --> 0\n",
            "PM0529",
            mutation: "F: header names a field"));
        cases.Add(Diag(
            "diag.header-no-doc-id",
            "diag/claims-header",
            CalcLib,
            "M:\n    2, 3 -- Add() --> 5\n",
            "PM0529",
            mutation: "M: header has no member"));
        cases.Add(Diag(
            "diag.claim-without-header",
            "diag/claims-header",
            CalcLib,
            "    2, 3 -- Add() --> 5\n",
            "PM0529",
            mutation: "indented claim above any header"));
        cases.Add(Diag(
            "diag.using-after-header",
            "diag/claims-header",
            CalcLib,
            "Lib.Calc.Add\n    2, 3 -- Add() --> 5\nusing Lib\n",
            "PM0529",
            mutation: "using after first member"));
        cases.Add(Diag(
            "diag.prose",
            "diag/claims-prose",
            CalcLib,
            "Lib.Calc.Add\n    adds two numbers\n",
            "PM0530",
            mutation: "prose under header"));
        cases.Add(Diag(
            "diag.arrows-no-space",
            "diag/claims-prose",
            CalcLib,
            "Lib.Calc.Add\n    2, 3 --Add()--> 5\n",
            "PM0530",
            mutation: "ASCII arrow without whitespace is prose"));
        cases.Add(Diag(
            "diag.duplicate-definition",
            "diag/definitions",
            CalcLib,
            """
            Lib.Calc.Add
                (d = 2)
                (d = 3)
                d, 3 -- Add() --> 5
            """,
            "PM0628",
            mutation: "definition name repeated"));
        cases.Add(Diag(
            "parse.pm0620",
            "parse/claim-lines",
            """
            namespace Lib;
            public static class Calc { public static int Less(int a, int b) => a - b; }
            """,
            """
            Lib.Calc.Less
                2 -- Less(1) -- Less(1) --> 4
            """,
            "PM0620",
            mutation: "two calls in one claim"));
        cases.Add(Diag(
            "parse.pm0622",
            "parse/claim-lines",
            """
            namespace Lib;
            public static class Calc { public static int Less(int a, int b) => a - b; }
            """,
            """
            Lib.Calc.Less
                Less(2, 3) -->
            """,
            "PM0622",
            mutation: "nothing after outcome arrow"));
        cases.Add(Diag(
            "parse.pm0623",
            "parse/claim-lines",
            """
            namespace Lib;
            public static class Calc { public static int Less(int a, int b) => a - b; }
            """,
            """
            Lib.Calc.Less
                2, 3 -- Less() --> -1    given
            """,
            "PM0623",
            mutation: "given without condition"));
        cases.Add(Diag(
            "parse.pm0624",
            "parse/claim-lines",
            """
            namespace Lib;
            public static class Calc { public static int Less(int a, int b) => a - b; }
            """,
            """
            Lib.Calc.Less
                2, , 3 -- Less() --> -1
            """,
            "PM0624",
            mutation: "empty input before comma"));
        cases.Add(Diag(
            "parse.pm0625",
            "parse/claim-lines",
            """
            namespace Lib;
            public static class Calc { public static int Less(int a, int b) => a - b; }
            """,
            """
            Lib.Calc.Less
                2, 3 -- Less() --> -1    given g() -->
            """,
            "PM0625",
            mutation: "prior call without outcome"));
        cases.Add(Diag(
            "diag.refused-definition",
            "diag/definitions",
            CalcLib,
            """
            Lib.Calc.Less
                (a = Nope + 1)
                1 -- Less(a) --> 0
            """,
            "PM0533",
            mutation: "claim uses refused definition"));
        cases.Add(Diag(
            "diag.timings",
            "diag/timings",
            """
            namespace Lib;
            public static class Calc
            {
                /// <code>
                /// 1, 2 -- Add() --> 3
                /// </code>
                public static int Add(int x, int y) => x + y;
            }
            """,
            "",
            "PM0539",
            doc: true,
            timings: true,
            mutation: "ProofmarkTimings=true info diagnostic"));

    }

    private static void AddDocClaims(List<WalkCase> cases)
    {
        const string docCalc = """
            using System;
            namespace Lib;
            public static class Calc
            {
                /// <summary>Adds.</summary>
                /// <code>
                /// 2, 3 -- Add() --> 5
                /// </code>
                [Obsolete("use Sum")]
                public static int Add(int a, int b) => a + b;
            }
            """;
        cases.Add(Diag(
            "doc.obsolete-warning",
            "doc/warnings",
            docCalc,
            "",
            "PM0528",
            doc: true,
            mutation: "documented member obsolete"));
        cases.Add(Diag(
            "doc.indexer-unclaimed",
            "doc/unclaimed-members",
            """
            namespace Lib;
            public sealed class Bag
            {
                /// <summary>Item.</summary>
                /// <code>
                /// Bag() -- [0] --> 1
                /// </code>
                public int this[int i] => i;
            }
            """,
            "",
            "PM0532",
            test: """
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tags))]
            public static class Tags { public static Lib.Bag Bag() => new(); }
            """,
            doc: true,
            mutation: "claims on indexer"));
        cases.Add(Diag(
            "doc.field-unclaimed",
            "doc/unclaimed-members",
            """
            namespace Lib;
            public static class Calc
            {
                /// <code>
                /// Zero --> 0
                /// </code>
                public static readonly int Zero = 0;
            }
            """,
            "",
            "PM0532",
            doc: true,
            mutation: "claims on field"));
        cases.Add(Diag(
            "doc.event-unclaimed",
            "doc/unclaimed-members",
            """
            namespace Lib;
            public sealed class Tag
            {
                /// <code>
                /// Tag() --> Tag()
                /// </code>
                public event System.Action? Changed;
            }
            """,
            "",
            "PM0532",
            test: """
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tags))]
            public static class Tags { public static Lib.Tag Tag() => new(); }
            """,
            doc: true,
            mutation: "claims on event"));
        cases.Add(Diag(
            "doc.finalizer-unclaimed",
            "doc/unclaimed-members",
            """
            namespace Lib;
            public sealed class Tag
            {
                /// <code>
                /// Tag() --> Tag()
                /// </code>
                ~Tag() { }
            }
            """,
            "",
            "PM0532",
            test: """
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tags))]
            public static class Tags { public static Lib.Tag Tag() => new(); }
            """,
            doc: true,
            mutation: "claims on finalizer"));
        cases.Add(Diag(
            "doc.unclosed-code",
            "doc/code-block",
            """
            namespace Lib;
            public static class Open
            {
                /// <code>
                /// 1 -- Twice() --> 2
                public static int Twice(int x) => x * 2;
            }
            """,
            "",
            "PM0534",
            doc: true,
            mutation: "code block never closes"));
        cases.Add(Diag(
            "doc.gherkin-block-not-run",
            "doc/gherkin",
            """
            namespace Lib;
            public sealed class Orders
            {
                /// <code lang="gherkin">
                /// Scenario: Pay
                ///   When Place(1, 2)
                ///   Then 0
                /// </code>
                public int Place(int cart, int card) => 0;
            }
            """,
            "",
            "PM0522",
            doc: true,
            mutation: "Gherkin doc block is not run yet"));
        cases.Add(Diag(
            "doc.bad-projection",
            "doc/projection",
            """
            namespace Lib;
            public static class Calc
            {
                /// <code>
                /// 1 -- Id() --> 1
                /// </code>
                public static int Id(int x) => x;
            }
            """,
            "",
            "PM0526",
            test: """
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tags))]
            public static class Tags
            {
                [Proofmark.Testing.ProofmarkProjection]
                public static object Generic<T>(T value) => value;
            }
            """,
            doc: true,
            mutation: "generic projection does not take generic type"));
        cases.Add(Diag(
            "doc.standin-undefined",
            "doc/stand-in",
            """
            namespace Lib;
            public static class Calc
            {
                /// <code>
                /// f(2), 3 -- Add() --> 5
                /// </code>
                public static int Add(int a, int b) => a + b;
            }
            """,
            "",
            "PM0525",
            doc: true,
            mutation: "undefined stand-in in doc claim"));
        cases.Add(Diag(
            "doc.operator-claim-not-run",
            "doc/operator",
            """
            namespace Lib;
            public readonly record struct Money(long Cents)
            {
                public static Money operator +(Money a, Money b) => new(a.Cents + b.Cents);

                /// <code>
                /// Money(1) + Money(2) --> Money(3)
                /// </code>
                public static Money operator +(Money a, long b) => new(a.Cents + b);

                public static bool operator <(Money a, Money b) => a.Cents < b.Cents;
                public static bool operator >(Money a, Money b) => a.Cents > b.Cents;
            }
            """,
            "",
            "PM0531",
            test: """
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tags))]
            public static class Tags { public static Lib.Money Money(long cents) => new(cents); }
            """,
            doc: true,
            mutation: "claim runs another operator"));
        cases.Add(Diag(
            "doc.parser-not-a-claim",
            "doc/parse",
            """
            namespace Lib;
            public static class Calc
            {
                /// <code>
                /// 2, 3 -- --> 5
                /// </code>
                public static int Add(int a, int b) => a + b;
            }
            """,
            "",
            "PM0621",
            doc: true,
            mutation: "claim without operation"));
    }
}

/// <summary>One generated point in the C# claim-compiler space: a miniature library plus a valid claim or a single-fault mutation.</summary>
internal sealed record WalkCase(
    string Id,
    string Feature,
    string LibrarySource,
    string? TestSource = null,
    string? ClaimsSource = null,
    bool ForwardedDoc = false,
    bool IncludeLibraryReference = true,
    bool Timings = false,
    string? ExpectedDiagnostic = null,
    string? ExpectedRuntime = null,
    string? Mutation = null);
