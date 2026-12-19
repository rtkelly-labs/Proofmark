using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A <c>.claims</c> header names its member, the type then the member, not its signature: each claim under it calls
/// the overload its arguments fit, holes narrow the overloads, and each claim binds the documentation ID the
/// signature would have named, so its test is the one a doc-ID header gives.
/// </summary>
public sealed class HeaderNames
{
    private const string Path = DocProject.ClaimsPath;

    private const string Lib = """
        using System;
        using System.Collections.Generic;

        namespace Lib;

        public static class Calc
        {
            public static int Add(int a, int b) => a + b;
            public static int Add(int a, int b, int c) => a + b + c;
            public static string Show(int value) => "int";
            public static string Show(long value) => "long";
            public static int Count<T>(IEnumerable<T> items) => 0;
            public static int Count<T>(IEnumerable<T> items, Func<T, bool> keep) => 1;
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
            public static Box operator -(Box a, Box b) => new(a.Value - b.Value);
        }

        public sealed class Cell : IComparable
        {
            public Cell(int value) => Value = value;

            public int Value { get; }

            int IComparable.CompareTo(object? other) => Value.CompareTo(((Cell)other!).Value);
        }

        public interface IPattern<T>
        {
            string Format(T value);
        }

        public sealed class IntPattern : IPattern<int>
        {
            public string Format(int value) => $"#{value}";
            public string Format(int value, int width) => $"#{value}".PadLeft(width);
            public static string Join(params int[] values) => string.Join(",", values);
            public static string Join(string separator, int a, int b) => $"{a}{separator}{b}";
        }

        public interface IShown : IPattern<string>
        {
        }

        public sealed class Shown : IShown
        {
            public string Format(string value) => value;
        }

        public class Shape
        {
            public virtual string Name() => "shape";
        }

        public sealed class Square : Shape
        {
        }
        """;

    private static readonly Lazy<DocProject> Library = new(() => DocProject.Of(Lib));

    [Theory]
    [InlineData("Lib.Calc.Add", "2, 3 -- Add() --> 5", "Calc_Add_Claims.Line_2")]
    [InlineData("Lib.Calc.Add(_, _, _)", "2, 3, 4 -- Add() --> 9", "Calc_Add_Claims.Line_2")]
    [InlineData("Lib.Calc.Show(long)", "1 -- Show() --> \"long\"", "Calc_Show_Claims.Line_2")]
    [InlineData("Lib.Calc.Count[_](IEnumerable[_], Func[_, bool])", "[1, 2] -- Count(x => x > 1) --> 1", "Calc_Count_Claims.Line_2")]
    [InlineData("Lib.Box(_, _)", "Box(1, 2) -- Value --> 3", "Box_Box_Claims.Line_2")]
    [InlineData("Lib.Box.Value", "Box(3) -- Value --> 3", "Box_Value_Claims.Line_2")]
    [InlineData("Lib.Box.implicit operator Box(int)", "3 --> Box(3)", "Box_op_Implicit_Claims.Line_2")]
    [InlineData("Lib.Box.operator -", "Box(3) - Box(1) --> Box(2)", "Box_op_Subtraction_Claims.Line_2")]
    [InlineData("Lib.Box.explicit operator int", "Box(3) --> 3", "Box_op_Explicit_Claims.Line_2")]
    [InlineData("Lib.Box.operator +", "Box(1) + Box(2) --> Box(3)", "Box_op_Addition_Claims.Line_2")]
    [InlineData("Lib.Box.operator -(_)", "-Box(1) --> Box(-1)", "Box_op_UnaryNegation_Claims.Line_2")]
    [InlineData("Lib.Cell.IComparable.CompareTo", "Lib.Cell(1) -- CompareTo(Lib.Cell(2)) --> -1", "Cell_CompareTo_Claims.Line_2")]
    [InlineData("Lib.IPattern[_].Format", "Lib.IntPattern() -- Format(3) --> \"#3\"", "IPattern_T__Format_Claims.Line_2")]
    [InlineData("Lib.IShown.Format", "Lib.Shown() -- Format(\"a\") --> \"a\"", "IPattern_T__Format_Claims.Line_2")]
    [InlineData("Lib.Square.Name", "Lib.Square() -- Name() --> \"shape\"", "Shape_Name_Claims.Line_2")]
    public async Task A_header_names_its_member_and_the_claim_runs_it(string header, string claim, string test)
    {
        var generated = Library.Value.GenerateClaims($"{header}\n    {claim}\n");

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal([test], outcomes.Keys);
        Assert.Null(outcomes[test]);
    }

    [Theory]
    [InlineData("2 -- Add(1) -- Add(1) --> 4", "PM0620", 17)]
    [InlineData("await Add(2, 3) --> 5", "PM0511", 5)]
    public void A_refused_claim_reports_its_parse_error_before_an_overload_is_chosen(string claim, string code, int column)
    {
        var generated = Library.Value.GenerateClaims($"Lib.Calc.Add\n    {claim}\n");

        Assert.StartsWith($"{code} {Path}(2,{column}):", Assert.Single(generated.Diagnostics), StringComparison.Ordinal);
        Assert.Empty(generated.Sources);
    }

    [Fact]
    public async Task A_refusal_is_reported_once_when_both_overloads_have_valid_claims()
    {
        var generated = Library.Value.GenerateClaims("""
            Lib.Calc.Add
                2, 3 -- Add() --> 5
                2 -- Add(1) -- Add(1) --> 4
                2, 3, 4 -- Add() --> 9
            """);

        Assert.StartsWith($"PM0620 {Path}(3,17):", Assert.Single(generated.Diagnostics), StringComparison.Ordinal);
        var outcomes = await generated.RunTests();
        Assert.Equal(2, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }

    [Fact]
    public async Task Each_claim_runs_the_overload_its_arguments_fit_and_a_using_line_imports_the_type()
    {
        var generated = Library.Value.GenerateClaims("using Lib\nCalc.Add\n    (two = 2)\n    two, 3 -- Add() --> 5\n    two, 3, 4 -- Add() --> 9\n");

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(2, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }

    [Fact]
    public async Task An_instance_or_a_static_overload_or_a_constructor_is_the_one_its_arguments_fit()
    {
        var generated = Library.Value.GenerateClaims("""
            Lib.Box(_, _)
                Lib.Box(1, 2) -- Value --> 3
            Lib.Box(string)
                Lib.Box("3") -- Value --> 3
            Lib.IntPattern.Format
                Lib.IntPattern() -- Format(3) --> "#3"
                Lib.IntPattern().Format(3, 3) --> " #3"
            Lib.IntPattern.Join
                Lib.IntPattern.Join(1, 2, 3, 4) --> "1,2,3,4"
            """);

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(5, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }

    [Theory]
    [InlineData("Lib.Calc.Show", "1 -- Show() --> \"int\"", "PM0521 {0}(2,5): '1 -- Show() --> \"int\"' could call any of Calc.Show(int), Calc.Show(long); narrow the header with holes to the one it calls, such as Calc.Show(int)")]
    [InlineData("Lib.Calc.Add", "1 -- Add() --> 1", "PM0531 {0}(2,5): '1 -- Add() --> 1' calls none of the members 'Lib.Calc.Add' names, which take 2 or 3 arguments: Calc.Add(int, int), Calc.Add(int, int, int); give it the arguments one of them takes")]
    [InlineData("Calc.Add", "2, 3 -- Add() --> 5", "PM0523 {0}(1,1): 'Calc' is no type of the project, its references or the file's using lines; write the type's name, qualified if no using line imports it")]
    [InlineData("Add", "2, 3 -- Add() --> 5", "PM0523 {0}(1,1): 'Add' names no type; a header names the type, then the member, such as Calc.Add")]
    [InlineData("Nope.operator +", "2, 3 -- Add() --> 5", "PM0523 {0}(1,1): 'Nope' is no type of the project, its references or the file's using lines; write the type's name, qualified if no using line imports it")]
    [InlineData("Lib.Box(_)", "Lib.Box(1, 2) -- Value --> 3", "PM0531 {0}(2,5): 'Lib.Box(1, 2) -- Value --> 3' calls none of the members 'Lib.Box(_)' names, which take 1 arguments: Box(int), Box(string); give it the arguments one of them takes")]
    [InlineData("Lib.Box(_)", "Lib.Box(1) -- Value --> 1", "PM0521 {0}(2,5): 'Lib.Box(1) -- Value --> 1' could call any of Box(int), Box(string); narrow the header with holes to the one it calls, such as Box(int)")]
    [InlineData("Lib.Box.implicit operator Box", "3 --> Box(3)", "PM0521 {0}(2,5): '3 --> Box(3)' could call any of Box.implicit operator Box(int), Box.implicit operator Box(string); narrow the header with holes to the one it calls, such as Box.implicit operator Box(int)")]
    [InlineData("Lib.IntPattern.Format", "Lib.IntPattern() -- Format --> 3", "PM0531 {0}(2,5): 'Lib.IntPattern() -- Format --> 3' calls none of the members 'Lib.IntPattern.Format' names, which take 1 or 2 arguments: IntPattern.Format(int), IntPattern.Format(int, int); give it the arguments one of them takes")]
    [InlineData("Lib.Box(_)", "3 --> Lib.Box(3)", "PM0531 {0}(2,5): '3 --> Lib.Box(3)' calls none of the members 'Lib.Box(_)' names, which take 1 arguments: Box(int), Box(string); give it the arguments one of them takes")]
    [InlineData("Lib.Nope.operator +", "2, 3 -- Add() --> 5", "PM0523 {0}(1,1): 'Lib.Nope' is no type of the project, its references or the file's using lines; write the type's name, qualified if no using line imports it")]
    [InlineData("Lib.Nope.IComparable.CompareTo", "2, 3 -- Add() --> 5", "PM0523 {0}(1,1): 'Lib.Nope.IComparable' is no type of the project, its references or the file's using lines; write the type's name, qualified if no using line imports it")]
    [InlineData("Lib.Calc.Add[_]", "2, 3 -- Add() --> 5", "PM0523 {0}(1,1): 'Lib.Calc.Add[_]' matches none of its members: Calc.Add(int, int), Calc.Add(int, int, int)")]
    [InlineData("Lib.Box.Value[_]", "Box(3) -- Value --> 3", "PM0523 {0}(1,1): 'Lib.Box.Value[_]' matches none of its members: Box.Value")]
    [InlineData("Lib.Calc.Sub", "2, 3 -- Sub() --> 5", "PM0523 {0}(1,1): 'Calc' has no public member 'Sub' a claim can call")]
    [InlineData("Lib.Calc.Add(string)", "2, 3 -- Add() --> 5", "PM0523 {0}(1,1): 'Lib.Calc.Add(string)' matches none of its members: Calc.Add(int, int), Calc.Add(int, int, int)")]
    public void A_claim_or_header_that_names_no_one_member_says_which_there_are(string header, string claim, string message)
    {
        var generated = Library.Value.GenerateClaims($"{header}\n    {claim}\n");

        Assert.Equal([string.Format(System.Globalization.CultureInfo.InvariantCulture, message, Path)], generated.Diagnostics);
    }

    [Fact]
    public void A_type_two_using_lines_import_is_PM0521()
    {
        var generated = DocProject.Of("""
            namespace Lib.A { public static class Calc { public static int Add(int a, int b) => a + b; } }
            namespace Lib.B { public static class Calc { public static int Add(int a, int b) => a + b; } }
            """).GenerateClaims("using Lib.A\nusing Lib.B\nCalc.Add\n    2, 3 -- Add() --> 5\n");

        Assert.Equal([$"PM0521 {Path}(3,1): 'Calc.Add' could mean a type of more than one namespace: Lib.A.Calc or Lib.B.Calc; qualify it"], generated.Diagnostics);
    }

    [Theory]
    [InlineData("Lib.Calc.Add(", "'Lib.Calc.Add(' is not a member's name: a type is missing at the end")]
    [InlineData("Lib.Calc.Add(int", "'Lib.Calc.Add(int' is not a member's name: ')' is missing at column 17")]
    [InlineData("Lib.Calc.Add(int) x", "'Lib.Calc.Add(int) x' is not a member's name: 'x' follows the member; a header ends with its parameters, such as Calc.Add(_, _)")]
    [InlineData("Lib..Add", "'Lib..Add' is not a member's name: '.' at column 5 begins no name; write the type, then the member, such as Calc.Add")]
    [InlineData("_.Add", "'_.Add' is not a member's name: '_' at column 1 begins no name; write the type, then the member, such as Calc.Add")]
    [InlineData("Lib.Box.operator ?", "'Lib.Box.operator ?' is not a member's name: 'operator' is followed by no operator C# lets a type define, such as operator ==")]
    [InlineData("Lib.Box.implicit int", "'Lib.Box.implicit int' is not a member's name: 'implicit' is followed by no operator; write implicit operator and the type it converts to, such as implicit operator decimal")]
    [InlineData("Lib.Box.explicit int", "'Lib.Box.explicit int' is not a member's name: 'explicit' is followed by no operator; write explicit operator and the type it converts to, such as implicit operator decimal")]
    [InlineData("Lib.Box.implicit operator", "'Lib.Box.implicit operator' is not a member's name: a type is missing at the end")]
    [InlineData("Lib.Calc.Count[_", "'Lib.Calc.Count[_' is not a member's name: ']' is missing at column 17")]
    [InlineData("Lib.Calc.Add(Func[int)", "'Lib.Calc.Add(Func[int)' is not a member's name: ']' is missing at column 22 to close the type arguments")]
    [InlineData("Lib.Calc.Add(System.)", "'Lib.Calc.Add(System.)' is not a member's name: a name is missing after '.' at column 20")]
    [InlineData("Lib.", "'Lib.' is not a member's name: a name is missing at the end")]
    public void A_header_that_is_no_name_is_PM0529(string header, string message)
    {
        var generated = Library.Value.GenerateClaims($"{header}\n    2, 3 -- Add() --> 5\n");

        Assert.Equal([$"PM0529 {Path}(1,1): {message}"], generated.Diagnostics);
    }
}
