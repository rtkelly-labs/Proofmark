using System.Text;
using System.Text.RegularExpressions;

namespace Proofmark.Generator.Tests.Parity;

/// <summary>
/// The agreed rewrite of Resultful's claim lines into Proofmark claims: the table in the plan's Questions, question 1,
/// as amended by the Decision Log (no async, and tags are calls). A line is parsed with the Resultful emulator's grammar
/// and printed in Proofmark's, so the rewrite is mechanical; each rule it applies, and each shape it has no verdict for,
/// is named, so the parity suite can count and list them.
/// <code>
/// Fail ["sold out"] ── Map(f) ──▶ Fail ["sold out"]    (f not called) ──▶ Fail(["sold out"]) -- Map(f) --> Fail(["sold out"])    (f not called)
/// (Ok 1, Ok 2) ── Plus(merge) ──▶ Ok (1, 2)                          ──▶ Ok(1), Ok(2) -- Plus(merge) --> Ok((1, 2))   [no verdict: tuple value]
/// seed 10, [5, 2] ── FoldAsync(async (a, b) => a + b) ──▶ 17           ──▶ seed: 10, [5, 2] -- FoldAsync((a, b) => a + b) --> 17
/// </code>
/// This is the script Resultful runs when it switches (it moves to Resultful's <c>scripts/</c> then); until then the
/// parity suite runs it over a pinned snapshot.
/// </summary>
internal static partial class ResultfulRewrite
{
    /// <summary>Resultful's outcome arrow, as its lines are written.</summary>
    public const string RawArrow = "──▶";

    /// <summary>Resultful's arrow before the call.</summary>
    public const string RawDash = "──";

    /// <summary>The outcome arrow the rewrite writes: ASCII, Proofmark's canonical spelling.</summary>
    public const string Arrow = "-->";

    /// <summary>The arrow before the call the rewrite writes.</summary>
    public const string Dash = "--";

    /// <summary>Rules, as the parity suite counts them.</summary>
    public static class Rules
    {
        public const string TagCall = "tag as a call: Ok 1 → Ok(1)";
        public const string FailList = "Fail [..] → Fail([..])";
        public const string TupleSpread = "tuple input spread: (a, b) ── → a, b --";
        public const string Arrows = "arrows in ASCII: ── → --, ──▶ → -->";
        public const string NamedSlot = "named slot: seed 10, → seed: 10,";
        public const string TaskOf = "task of x → x";
        public const string Async = "async lambda → lambda";
        public const string Await = "await f(..) → f(..)";
        public const string AwaitRuns = "await f(..) on a member that returns nothing → f(..) runs";
        public const string NameWithSpaces = "name with spaces: cap at 9 → capAt9";
        public const string Length = "x.Length → size(x)";
        public const string New = "new T(..) → T(..)";
        public const string UnitValue = "Unit.Value → Unit";
        public const string Cast = "(T)x → T(x)";
        public const string NullForgiving = "null! → null";
        public const string Collection = "new[] { .. } / new List { .. } → [..]";
    }

    /// <summary>Shapes the agreed table gives no verdict for; each line that has one is listed for Ryan.</summary>
    public static class NoVerdict
    {
        public const string TupleValue = "a tuple as a value (CEL has no tuples)";
        public const string CompletedTask = "a bare completed task (task)";
        public const string CheckedLookingNote = "a note that looks checked: (log(..) runs), (await log(..))";
        public const string TypeArguments = "a call with type arguments (Option<string>.None)";
        public const string Unparsed = "the emulator grammar can't parse it";
    }

    /// <summary>A rewritten line, the rules it applied and the shapes it has no verdict for.</summary>
    public sealed record Result(string Text, IReadOnlyList<string> Rules, IReadOnlyList<string> NoVerdicts);

    [GeneratedRegex(@"^\(([\w ]+?) = (.+)\)$")]
    private static partial Regex Definition();

    [GeneratedRegex(@"\s{4,}")]
    private static partial Regex NoteStart();

    [GeneratedRegex(@"\((await \w+\(.*\)|\w+\(.*\) runs)\)")]
    private static partial Regex CheckedLookingNote();

    /// <summary>
    /// Rewrites one block line. <paramref name="names"/> are the block's definition names with spaces (<c>cap at 9</c>),
    /// which become identifiers wherever they appear. As in the emulator, a left side with no <c>──</c> is the input of a
    /// conversion operator (<paramref name="isConversion"/>), and otherwise a static call with no input. On a member that
    /// <paramref name="returnsNothing"/>, an expected <c>await f(..)</c> means <c>f(..) runs</c>, as the emulator read it.
    /// </summary>
    public static Result Line(string line, IReadOnlyCollection<string> names, bool isConversion, bool returnsNothing = false)
    {
        var applied = new List<string>();
        var none = new List<string>();
        foreach (var name in names.Where(n => line.Contains(n, StringComparison.Ordinal)))
        {
            line = line.Replace(name, Identifier(name), StringComparison.Ordinal);
            applied.Add(Rules.NameWithSpaces);
        }

        try
        {
            var text = Definition().Match(line) is { Success: true } definition
                ? $"({definition.Groups[1].Value} = {new Printer(applied, none).Print(new Parser(definition.Groups[2].Value).Whole())})"
                : line.Contains(RawArrow, StringComparison.Ordinal) ? Claim(line, isConversion, returnsNothing, applied, none)
                : line; // a prose line: (plusFunc runs only when both have a value)
            return new(text, applied, none);
        }
        catch (FormatException)
        {
            return new(line, [], [NoVerdict.Unparsed]);
        }
    }

    /// <summary>The definition names in a block that contain spaces: <c>(cap at 9 = …)</c> gives <c>cap at 9</c>.</summary>
    public static List<string> NamesWithSpaces(IEnumerable<string> block) =>
        [.. block.Select(l => Definition().Match(l)).Where(m => m.Success && m.Groups[1].Value.Contains(' ', StringComparison.Ordinal)).Select(m => m.Groups[1].Value)];

    private static string Identifier(string name)
    {
        var words = name.Split(' ');
        return words[0] + string.Concat(words.Skip(1).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    private static string Claim(string line, bool isConversion, bool returnsNothing, List<string> applied, List<string> none)
    {
        var sides = line.Split(RawArrow);
        if (sides.Length != 2)
        {
            throw new FormatException("more than one arrow");
        }

        var right = sides[1].Trim();
        var noteAt = NoteStart().Match(right);
        var (expected, note) = noteAt.Success ? (right[..noteAt.Index], right[noteAt.Index..].Trim()) : (right, "");
        if (CheckedLookingNote().IsMatch(note))
        {
            none.Add(NoVerdict.CheckedLookingNote);
        }

        var left = sides[0].Split(RawDash).Select(s => s.Trim()).ToList();
        var printer = new Printer(applied, none);
        var parts = new List<string>();
        if (left.Count > 2 || (isConversion && left.Count != 1))
        {
            throw new FormatException("expected 'input ── Call(args) ──▶ expected'");
        }

        if (left.Count == 2 || isConversion)
        {
            parts.Add(Inputs(new Parser(left[0]).Inputs(), hasCall: left.Count == 2, printer, applied));
        }

        if (!isConversion)
        {
            parts.Add(Call(new Parser(left[^1]).Call(), printer, none));
        }

        applied.Add(Rules.Arrows);
        var text = string.Join($" {Dash} ", parts) + $" {Arrow} " + Expected(expected.Trim(), returnsNothing, printer, applied);
        return note.Length > 0 ? text + "    " + note : text;
    }

    private static string Inputs(List<(string? Name, Node Value)> inputs, bool hasCall, Printer printer, List<string> applied)
    {
        if (hasCall && inputs is [(null, Tup tuple)])
        {
            applied.Add(Rules.TupleSpread);
            return string.Join(", ", tuple.Items.Select(printer.Print));
        }

        return string.Join(", ", inputs.Select(input =>
        {
            if (input.Name is null)
            {
                return printer.Print(input.Value);
            }

            applied.Add(Rules.NamedSlot);
            return $"{input.Name}: {printer.Print(input.Value)}";
        }));
    }

    private static string Call((string? Qualifier, List<string> TypeArgs, string Name, List<Node>? Args) call, Printer printer, List<string> none)
    {
        if (call.TypeArgs.Count > 0)
        {
            none.Add(NoVerdict.TypeArguments);
        }

        var target = call.Qualifier is null ? call.Name
            : call.TypeArgs.Count > 0 ? $"{call.Name}<{string.Join(", ", call.TypeArgs)}>.{call.Qualifier}"
            : $"{call.Name}.{call.Qualifier}";
        return call.Args is null ? target : $"{target}({string.Join(", ", call.Args.Select(printer.Print))})";
    }

    private static string Expected(string expected, bool returnsNothing, Printer printer, List<string> applied)
    {
        if (returnsNothing && expected.StartsWith("await ", StringComparison.Ordinal) && new Parser(expected).Whole() is Await { Inner: Invoke { Receiver: null } call })
        {
            applied.Add(Rules.AwaitRuns);
            return printer.Print(call) + " runs";
        }

        if (expected.StartsWith("throws ", StringComparison.Ordinal))
        {
            var thrown = expected[7..];
            return "throws " + (thrown.All(char.IsLetter) ? thrown : printer.Print(new Parser(thrown).Whole()));
        }

        return expected.EndsWith(" runs", StringComparison.Ordinal)
            ? printer.Print(new Parser(expected[..^5]).Whole()) + " runs"
            : printer.Print(new Parser(expected).Whole());
    }

    // The Resultful emulator's grammar (tests/Resultful.Consumption/DiagramTests.cs at 6d71010), kept whole so every
    // line parses as the emulator read it.
    internal abstract record Node;
    internal sealed record Lit(string Text) : Node;
    internal sealed record Name(string Id) : Node;
    internal sealed record Tag(string Kind, Node? Payload) : Node;
    internal sealed record Seq(List<Node> Items, string Kind) : Node;
    internal sealed record Tup(List<Node> Items) : Node;
    internal sealed record Lambda(List<string> Params, Node Body, bool IsAsync) : Node;
    internal sealed record Invoke(Node? Receiver, string Method, List<Node> Args) : Node;
    internal sealed record Member(Node Receiver, string Prop) : Node;
    internal sealed record Bin(string Op, Node Left, Node Right) : Node;
    internal sealed record Cond(Node Test, Node Then, Node Else) : Node;
    internal sealed record TaskOf(Node? Inner) : Node;
    internal sealed record Await(Node Inner) : Node;
    internal sealed record Cast(string TypeName, Node Inner) : Node;
    internal sealed record New(string TypeName, List<Node> Args) : Node;
    internal sealed record Forgive(Node Inner) : Node;

    private sealed partial class Parser(string text)
    {
        private static readonly string[][] Levels = [["==", "!="], [">", "<", ">=", "<="], ["+", "-"], ["*", "/"]];
        private static readonly HashSet<string> Keywords = ["task", "await", "new", "null", "async", "of"];
        private static readonly HashSet<string> KnownTypes = ["Money", "None", "Unit", "string", "int", "object"];
        private readonly List<string> toks = [.. Token().Matches(text).Select(m => m.Groups[1].Value)];
        private int pos;

        [GeneratedRegex(@"\s*(""[^""]*""|\d+|[A-Za-z_]\w*|=>|==|!=|>=|<=|\S)")]
        private static partial Regex Token();

        public Node Whole() => Done(Expr());

        public List<(string? Name, Node Value)> Inputs()
        {
            var list = new List<(string?, Node)>();
            do
            {
                list.Add((IsIdent(Peek()) && char.IsLower(Peek()[0]) && !Keywords.Contains(Peek()) && StartsValue(Peek(1)) ? Next() : null, Expr()));
            }
            while (Eat(","));
            return Done(list);
        }

        public (string? Qualifier, List<string> TypeArgs, string Name, List<Node>? Args) Call()
        {
            var (qualifier, typeArgs, name) = ((string?)null, new List<string>(), Next());
            if (Eat("<"))
            {
                do
                {
                    typeArgs.Add(Next());
                }
                while (Eat(","));
                Expect(">");
            }

            if (Eat("."))
            {
                qualifier = Next();
            }

            return Done((qualifier, typeArgs, name, Eat("(") ? Args(")") : null));
        }

        private static bool IsIdent(string t) => t.Length > 0 && (char.IsLetter(t[0]) || t[0] == '_');

        private static bool StartsValue(string t) => t.Length > 0 && (t[0] == '"' || char.IsDigit(t[0]) || t is "(" or "[" || IsIdent(t));

        private T Done<T>(T value) => pos == toks.Count ? value : throw new FormatException($"can't parse '{string.Join(" ", toks.Skip(pos))}' in '{text}'");

        private string Peek(int k = 0) => pos + k < toks.Count ? toks[pos + k] : "";

        private string Next() => pos < toks.Count ? toks[pos++] : throw new FormatException($"'{text}' ends too soon");

        private bool Eat(string t) => Peek() == t && ++pos > 0;

        private void Expect(string t)
        {
            if (!Eat(t))
            {
                throw new FormatException($"expected '{t}' in '{text}'");
            }
        }

        private Node Expr()
        {
            var isAsync = Eat("async");
            var names = new List<string>();
            var i = Peek() == "(" ? 1 : 0;
            while (IsIdent(Peek(i)) && (i > 0 || Peek(1) == "=>"))
            {
                names.Add(Peek(i++));
                i += Peek(i) == "," ? 1 : 0;
            }

            if (Peek(i) == "=>" || (Peek() == "(" && Peek(i) == ")" && Peek(i + 1) == "=>"))
            {
                pos += i + (Peek(i) == "=>" ? 1 : 2);
                return new Lambda(names, Expr(), isAsync);
            }

            var test = Binary(0);
            if (!Eat("?"))
            {
                return test;
            }

            var then = Expr();
            Expect(":");
            return new Cond(test, then, Expr());
        }

        private Node Binary(int level)
        {
            if (level == Levels.Length)
            {
                return Unary();
            }

            var left = Binary(level + 1);
            while (Levels[level].Contains(Peek()))
            {
                left = new Bin(Next(), left, Binary(level + 1));
            }

            return left;
        }

        private Node Unary()
        {
            if (Eat("await"))
            {
                return new Await(Unary());
            }

            if (Eat("task"))
            {
                return new TaskOf(Eat("of") ? Unary() : null);
            }

            var node = Primary();
            while (true)
            {
                if (node is Name name && Eat("("))
                {
                    node = new Invoke(null, name.Id, Args(")"));
                }
                else if (Eat("."))
                {
                    var id = Next();
                    node = Eat("(") ? new Invoke(node, id, Args(")")) : new Member(node, id);
                }
                else if (Eat("!"))
                {
                    node = new Forgive(node);
                }
                else
                {
                    return node;
                }
            }
        }

        private List<Node> Args(string close)
        {
            var list = new List<Node>();
            if (Eat(close))
            {
                return list;
            }

            do
            {
                list.Add(Expr());
            }
            while (Eat(","));
            Expect(close);
            return list;
        }

        private Node Primary()
        {
            var t = Next();
            switch (t)
            {
                case ['"', ..]:
                case [>= '0' and <= '9', ..]:
                case "null":
                    return new Lit(t);
                case "None":
                    return new Tag(t, null);
                case "Ok" or "Fail" or "Some" or "T0" or "T1":
                    return new Tag(t, (StartsValue(Peek()) && !Keywords.Contains(Peek())) || Peek() is "task" or "new" or "null" ? Unary() : null);
                case "new" when Eat("["):
                    Expect("]");
                    Expect("{");
                    return new Seq(Args("}"), "array");
                case "new":
                    var type = Next();
                    return Eat("{") ? new Seq(Args("}"), type) : Eat("(") ? new New(type, Args(")")) : throw new FormatException($"bad 'new {type}'");
                case "[":
                    return new Seq(Args("]"), "[");
                case "(":
                    var array = Peek(1) == "[" && Peek(2) == "]" ? 2 : 0;
                    var isType = KnownTypes.Contains(Peek()) || (Peek().Length > 1 && Peek()[0] == 'T' && char.IsUpper(Peek()[1]));
                    if (isType && Peek(array + 1) == ")" && StartsValue(Peek(array + 2)))
                    {
                        var name = Next() + (array > 0 ? "[]" : "");
                        pos += array + 1;
                        return new Cast(name, Unary());
                    }

                    var items = Args(")");
                    return items.Count == 1 ? items[0] : new Tup(items);
                default:
                    return IsIdent(t) ? new Name(t) : throw new FormatException($"unexpected '{t}' in '{text}'");
            }
        }
    }

    /// <summary>Prints the emulator's tree in Proofmark's notation, recording each rule it applies.</summary>
    private sealed class Printer(List<string> applied, List<string> none)
    {
        // Binding power: higher binds tighter. A child that binds looser than its place needs parentheses.
        private static int Power(Node node) => node switch
        {
            Lambda => 0,
            Cond => 1,
            Bin { Op: "==" or "!=" } => 2,
            Bin { Op: ">" or "<" or ">=" or "<=" } => 3,
            Bin { Op: "+" or "-" } => 4,
            Bin => 5,
            _ => 9,
        };

        public string Print(Node node)
        {
            switch (node)
            {
                case Lit lit:
                    return lit.Text;
                case Name name:
                    return name.Id;
                case Tag { Payload: null } tag:
                    return tag.Kind;
                case Tag tag:
                    applied.Add(tag.Kind == "Fail" && tag.Payload is Seq { Kind: "[" } ? Rules.FailList : Rules.TagCall);
                    return $"{tag.Kind}({Print(tag.Payload)})";
                case Seq seq:
                    if (seq.Kind != "[")
                    {
                        applied.Add(Rules.Collection);
                    }

                    return "[" + string.Join(", ", seq.Items.Select(Print)) + "]";
                case Tup tup:
                    none.Add(NoVerdict.TupleValue);
                    return "(" + string.Join(", ", tup.Items.Select(Print)) + ")";
                case Lambda lambda:
                    if (lambda.IsAsync)
                    {
                        applied.Add(Rules.Async);
                    }

                    var parameters = lambda.Params.Count == 1 ? lambda.Params[0] : "(" + string.Join(", ", lambda.Params) + ")";
                    return $"{parameters} => {Print(lambda.Body)}";
                case Invoke { Receiver: null } call:
                    return $"{call.Method}({string.Join(", ", call.Args.Select(Print))})";
                case Invoke call:
                    return $"{Operand(call.Receiver!)}.{call.Method}({string.Join(", ", call.Args.Select(Print))})";
                case Member { Receiver: Name { Id: "Unit" }, Prop: "Value" }:
                    applied.Add(Rules.UnitValue);
                    return "Unit";
                case Member { Prop: "Length" } member:
                    applied.Add(Rules.Length);
                    return $"size({Print(member.Receiver)})";
                case Member member:
                    return $"{Operand(member.Receiver)}.{member.Prop}";
                case Bin bin:
                    // Left-associative: a right child at the same power keeps its parentheses.
                    var left = Power(bin.Left) < Power(bin) ? $"({Print(bin.Left)})" : Print(bin.Left);
                    var right = Power(bin.Right) <= Power(bin) ? $"({Print(bin.Right)})" : Print(bin.Right);
                    return $"{left} {bin.Op} {right}";
                case Cond cond:
                    var test = Power(cond.Test) <= Power(cond) ? $"({Print(cond.Test)})" : Print(cond.Test);
                    return $"{test} ? {Print(cond.Then)} : {Print(cond.Else)}";
                case TaskOf { Inner: null }:
                    none.Add(NoVerdict.CompletedTask);
                    return "task";
                case TaskOf task:
                    applied.Add(Rules.TaskOf);
                    return Print(task.Inner!);
                case Await wait:
                    applied.Add(Rules.Await);
                    return Print(wait.Inner);
                case Cast cast:
                    applied.Add(Rules.Cast);
                    return $"{cast.TypeName}({Print(cast.Inner)})";
                case New { TypeName: "None", Args.Count: 0 }:
                    applied.Add(Rules.New);
                    return "None";
                case New created:
                    applied.Add(Rules.New);
                    return $"{created.TypeName}({string.Join(", ", created.Args.Select(Print))})";
                case Forgive forgive:
                    applied.Add(Rules.NullForgiving);
                    return Print(forgive.Inner);
                default:
                    throw new FormatException($"can't print {node}");
            }
        }

        // A receiver that isn't a primary needs parentheses: (a + b).Plus(c).
        private string Operand(Node node) => Power(node) < 9 ? $"({Print(node)})" : Print(node);
    }
}
