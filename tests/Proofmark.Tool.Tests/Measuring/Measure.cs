using System.Globalization;
using System.Text.Json;
using Proofmark.Tool.Measuring;
using Xunit;

namespace Proofmark.Tool.Tests.Measuring;

/// <summary><c>proofmark measure</c>: the complexity report's numbers, its edge cases, and the command around them.</summary>
public sealed class Measure
{
    private static readonly string Data = Path.Combine(AppContext.BaseDirectory, "Measuring", "testdata");

    private static readonly string[] Helpers = ["--type-helper", "SharedPool", "--type-helper", "SharedIntPool"];

    /// <summary>Each report column and the JSON property the tool writes it as.</summary>
    private static readonly (string Column, string Property)[] ClaimColumns =
    [
        ("tokens", "tokens"), ("chars", "chars"), ("depth", "depth"), ("lambdas", "lambdas"), ("lambda_depth", "lambdaDepth"),
        ("type_mentions", "typeMentions"), ("qualified", "qualified"), ("redundant_qual", "redundantQualifiers"), ("self_qual", "selfQualified"),
        ("type_helpers", "typeHelpers"), ("typeargs", "typeArguments"), ("defs_ref", "definitionsUsed"), ("overloads", "overloads"),
        ("overloads_same_count", "overloadsSameCount"), ("tparams", "typeParameters"), ("open_literals", "openLiterals"), ("inference", "inference"),
        ("outcome", "outcome"), ("recv_repeat", "receiverRepeats"), ("line_noise", "lineNoise"),
    ];

    private static readonly (string Column, string Property)[] HeaderColumns =
    [
        ("claims", "claims"), ("written", "written"), ("needed", "needed"), ("noise", "noise"), ("type_noise", "typeNoise"), ("ns_noise", "namespaceNoise"),
        ("gdepth", "genericDepth"), ("overloads", "overloads"), ("same_count", "sameCount"), ("form", "form"),
    ];

    [Fact]
    public async Task The_complexity_report_s_own_numbers_come_out_again()
    {
        var resultful = Path.Combine(Repository, "tests", "Proofmark.Generator.Tests", "Parity", "resultful.claims");
        var measured = new Dictionary<string, JsonElement>
        {
            ["MoreLINQ"] = await Json([Path.Combine(Data, "MoreLINQ"), "--docs", Docs("MoreLinq.xml"), .. Helpers]),
            ["NodaTime"] = await Json([Path.Combine(Data, "NodaTime"), "--docs", Docs("NodaTime.xml"), "--docs", Docs("NodaTime.Testing.xml"), .. Helpers]),
            ["Resultful"] = await Json([resultful, "--docs", Docs("Resultful.xml"), .. Helpers]),
        };

        var claims = Rows("report-claims.tsv");
        Assert.Equal(1648, claims.Count);
        foreach (var row in claims)
        {
            var line = Line(measured[row["member"]], row["file"], int.Parse(row["line"], CultureInfo.InvariantCulture));
            AssertClaim(row, line, headerShare: row["member"] != "Resultful");
        }

        // The report counts no header noise for Resultful, whose claims it took from doc comments: its headers aren't written.
        foreach (var row in Rows("report-headers.tsv"))
        {
            AssertHeader(row, Header(measured[row["member"]], row["file"], int.Parse(row["line"], CultureInfo.InvariantCulture)));
        }

        foreach (var row in Rows("report-files.tsv"))
        {
            var file = File(measured[row["member"]], row["file"]);
            Assert.Equal(
                (row["file"], row["claims"], row["tokens"], row["line_noise"]),
                (row["file"], Text(file, "claims"), Text(file, "tokens"), Text(file, "lineNoise")));
            Assert.Equal((row["file"], double.Parse(row["mean_score"], CultureInfo.InvariantCulture)), (row["file"], file.GetProperty("meanScore").GetDouble()));
            if (row["member"] != "Resultful")
            {
                Assert.Equal((row["file"], row["header_noise"]), (row["file"], Text(file, "headerNoise")));
            }
        }
    }

    [Fact]
    public async Task Each_edge_case_measures_as_the_report_s_script_measures_it()
    {
        var synthetic = Path.Combine(Data, "synthetic");
        var measured = await Json([Path.Combine(synthetic, "lib.claims"), "--docs", Path.Combine(synthetic, "Lib.xml"), "--type-helper", "SharedPool"]);

        var claims = Rows(Path.Combine("synthetic", "expected-claims.tsv"));
        Assert.Equal(20, claims.Count);
        foreach (var row in claims)
        {
            AssertClaim(row, Line(measured, "lib.claims", int.Parse(row["line"], CultureInfo.InvariantCulture)), headerShare: true);
        }

        var headers = Rows(Path.Combine("synthetic", "expected-headers.tsv"));
        Assert.Equal(9, headers.Count);
        foreach (var row in headers)
        {
            var header = Header(measured, "lib.claims", int.Parse(row["line"], CultureInfo.InvariantCulture));
            AssertHeader(row, header);
            Assert.Equal(row["unruled"] == "1", header.GetProperty("unruled").GetBoolean());
        }
    }

    [Fact]
    public async Task The_table_gives_each_file_s_totals()
    {
        using var tool = new ToolHarness();
        _ = tool.Write("Tests/Tests.csproj", "<Project />");
        _ = tool.Write("Tests/Registration.cs", "[assembly: ProofmarkNamespace(\"Lib\")]\n");
        _ = tool.Write("Tests/claims/a.claims", "M:Lib.Calc.Add(System.Int32,System.Int32)\n    1, 2 -- Add() --> 3\n    Lib.Calc.Add(1, x) --> 3\n");
        _ = tool.Write("Tests/claims/b.claims", "using Lib\nP:Lib.Calc.Zero\n    Calc.Zero --> 0\n");
        _ = tool.Write("loose.claims", "P:Calc.Zero\n    (zero = 0)\n    zero --> 0\n");

        Assert.Equal(0, await tool.Run("measure", "Tests", "loose.claims"));

        Assert.Equal(
            """
            file                   claims  tokens  mean score  line noise  header noise  noise/claim
            Tests/claims/a.claims       2      21         6.0           2             3         2.50
            Tests/claims/b.claims       1       5         0.5           0             1         1.00
            loose.claims                1       3         2.3           0             0         0.00
            3 files, 4 claims, line noise 2, header noise 4 (no --docs: no overloads or package types known)

            """,
            tool.Out);
    }

    [Fact]
    public async Task Lines_gives_a_row_per_claim()
    {
        using var tool = new ToolHarness();
        _ = tool.Write("a.claims", "M:Lib.Calc.Add(System.Int32,System.Int32)\n    1, 2 -- Add() --> 3\n    [1].Select(x => x + 1) --> [2]\n");
        _ = tool.Write("b.claims", "P:Lib.Calc.Zero\n    Lib.Calc.Zero --> 0\n");

        Assert.Equal(0, await tool.Run("measure", "a.claims", "b.claims", "--lines", "--import", "Lib"));

        Assert.Equal(
            """
            claim       score  tokens  depth  lambdas  types  defs  free  overloads  tparams  open  inference  noise
            a.claims:2    0.9       9      1        0      0     0     0          0        0     0          0      0
            a.claims:3    4.6      16      1        1      0     0     0          0        0     0          1      0
            b.claims:2    3.7       7      0        0      0     0     0          0        0     0          0      1
            3 claims in 2 files (no --docs: no overloads or package types known)

            """,
            tool.Out);
    }

    [Fact]
    public async Task One_file_is_one_file()
    {
        using var tool = new ToolHarness();
        _ = tool.Write("b.claims", "P:Calc.Zero\n    Calc.Zero --> 0\n");

        Assert.Equal(0, await tool.Run("measure", "b.claims"));
        Assert.EndsWith("1 file, 1 claim, line noise 0, header noise 0 (no --docs: no overloads or package types known)\n", tool.Out, StringComparison.Ordinal);
        Assert.Equal(0, await tool.Run("measure", "b.claims", "--lines"));
        Assert.EndsWith("1 claim in 1 file (no --docs: no overloads or package types known)\n", tool.Out, StringComparison.Ordinal);
        _ = tool.Write("Lib.xml", "<doc><members><member name=\"T:Calc\" /></members></doc>");
        Assert.Equal(0, await tool.Run("measure", "b.claims", "--docs", "Lib.xml"));
        Assert.EndsWith("1 file, 1 claim, line noise 0, header noise 0\n", tool.Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("name at least one path")]
    [InlineData("--format is text or json, not 'csv'", "a.claims", "--format", "csv")]
    [InlineData("missing.xml is no file", "a.claims", "--docs", "missing.xml")]
    [InlineData("notes.md is no .claims file", "notes.md")]
    public async Task A_usage_error_exits_2_with_the_help(string error, params string[] args)
    {
        using var tool = new ToolHarness();
        _ = tool.Write("a.claims", "P:Calc.Zero\n    Calc.Zero --> 0\n");
        _ = tool.Write("notes.md", "# notes\n");

        Assert.Equal(2, await tool.Run(["measure", .. args]));
        Assert.StartsWith($"proofmark: {error}\n\nproofmark measure <paths>", tool.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_with_no_outcome_arrow_at_its_top_level_is_all_input()
    {
        var tokens = ClaimTokens.Lex("f(a --> b)");
        var (input, call, outcome) = ClaimTokens.Parts(tokens);

        Assert.Equal((6, true, 0), (input.Count, call is null, outcome.Count));
    }

    [Fact]
    public void A_documentation_ID_with_no_dot_has_no_type()
    {
        var id = DocumentationId.Parse("M:Main");
        var dotted = DocumentationId.Parse("M:Lib.Money..x(System.Int32,)");

        Assert.Equal(('M', "", "Main", 0), (id.Kind, id.Type, id.Name, id.Arity));
        Assert.Equal(("Lib.Money", ".x", 1), (dotted.Type, dotted.Name, dotted.Parameters.Count));
        Assert.Equal(Documentation.None.Groups.Count, Documentation.Of(["T:Bare"]).Groups.Count);
        Assert.Equal("Bare", Documentation.Of(["T:Bare"]).Types["Bare"]);
    }

    [Theory]
    [InlineData(0.25, 1, 0.2)]
    [InlineData(0.75, 1, 0.8)]
    [InlineData(11.05, 1, 11.1)]
    [InlineData(0.35, 1, 0.3)]
    [InlineData(-2.675, 2, -2.67)]
    [InlineData(0, 3, 0)]
    [InlineData(1e-320, 1, 0)]
    public void Rounding_is_on_the_exact_value_half_to_even_as_Python_rounds(double value, int digits, double rounded) =>
        Assert.Equal(rounded, Rounding.Round(value, digits));

    [Fact]
    public async Task A_name_header_names_its_overloads_and_its_noise_is_what_it_writes_to_narrow_them()
    {
        using var tool = new ToolHarness();
        var claims = tool.Write("names.claims", """
            using Lib
            Lib.Money.Add(_, int)
                ten -- Add(1) --> Money.Add(ten, 1)
            Money(_)
                Money(1) --> Money(1)
            Money.explicit operator int
                Money.op_Explicit(Money.Zero) --> 0
            Box[_].Get[_, _](_, _)
                [1] -- Get(x => x) --> 1
            Money.Mix(Money, int, List[List[int]])
                Money.Mix(Money.Zero, 1, "a") --> 1
            Money.operator +(_, _)
                Money.Zero + Money.Zero --> Money.Zero
            Money.Zero
                Money.Zero --> Money(0)
            Money.Add(
                1 --> 1
            Money.Of[_, _]
                1 --> 1
            """);
        var docs = Path.Combine(Data, "synthetic", "Lib.xml");

        Assert.Equal(0, await tool.Run("measure", claims, "--docs", docs, "--format", "json"));

        var file = JsonElement.Parse(tool.Out).GetProperty("files")[0];
        var headers = file.GetProperty("headers").EnumerateArray()
            .Select(static header => (
                header.GetProperty("header").GetString(), header.GetProperty("written").GetInt32(), header.GetProperty("noise").GetInt32(),
                header.GetProperty("genericDepth").GetInt32(), header.GetProperty("overloads").GetInt32(), header.GetProperty("sameCount").GetInt32(),
                header.GetProperty("form").GetString()))
            .ToList();
        Assert.Equal(
            [
                ("Lib.Money.Add(_, int)", 2, 2, 0, 3, 1, "name"),
                ("Money(_)", 1, 1, 0, 1, 1, "name"),
                ("Money.explicit operator int", 0, 0, 0, 2, 2, "name"),
                ("Box[_].Get[_, _](_, _)", 5, 5, 0, 1, 1, "name"),
                ("Money.Mix(Money, int, List[List[int]])", 5, 5, 2, 3, 2, "name"),
                ("Money.operator +(_, _)", 2, 2, 0, 0, 0, "name"),
                ("Money.Zero", 0, 0, 0, 1, 1, "name"),
                ("Money.Of[_, _]", 2, 2, 0, 2, 0, "name"),
            ],
            headers);
        var lines = file.GetProperty("lines").EnumerateArray()
            .Select(static line => (line.GetProperty("line").GetInt32(), line.GetProperty("selfQualified").GetInt32(), line.GetProperty("overloads").GetInt32(), line.GetProperty("typeParameters").GetInt32()))
            .ToList();
        Assert.Equal([(3, 1, 3, 0), (5, 0, 1, 0), (7, 0, 2, 0), (9, 0, 1, 3), (11, 1, 3, 0), (13, 0, 0, 0), (15, 0, 1, 0), (17, 0, 0, 0), (19, 0, 2, 2)], lines);
        Assert.Equal(17, file.GetProperty("headerNoise").GetInt32());
    }

    private static async Task<JsonElement> Json(string[] args)
    {
        using var tool = new ToolHarness();
        Assert.Equal(0, await tool.Run(["measure", .. args, "--format", "json"]));
        return JsonElement.Parse(tool.Out);
    }

    private static void AssertClaim(Dictionary<string, string> row, JsonElement line, bool headerShare)
    {
        var at = $"{row.GetValueOrDefault("file")}:{row["line"]}";
        foreach (var (column, property) in ClaimColumns)
        {
            Assert.Equal((at, column, row[column]), (at, column, Text(line, property)));
        }

        Assert.Equal((at, row["free"]), (at, string.Join(',', line.GetProperty("freeNames").EnumerateArray().Select(static name => name.GetString()))));
        Assert.Equal((at, double.Parse(row["score"], CultureInfo.InvariantCulture)), (at, line.GetProperty("score").GetDouble()));
        if (headerShare)
        {
            Assert.Equal((at, double.Parse(row["header_noise_share"], CultureInfo.InvariantCulture)), (at, line.GetProperty("headerNoiseShare").GetDouble()));
        }
    }

    private static void AssertHeader(Dictionary<string, string> row, JsonElement header)
    {
        var at = $"{row.GetValueOrDefault("file")}:{row["line"]}";
        foreach (var (column, property) in HeaderColumns)
        {
            Assert.Equal((at, column, row[column]), (at, column, Text(header, property)));
        }
    }

    private static string Text(JsonElement element, string property) => element.GetProperty(property) switch
    {
        { ValueKind: JsonValueKind.String } text => text.GetString()!,
        var other => other.GetRawText(),
    };

    private static JsonElement File(JsonElement report, string name) =>
        report.GetProperty("files").EnumerateArray().Single(file => file.GetProperty("file").GetString()!.EndsWith("/" + name, StringComparison.Ordinal));

    private static JsonElement Line(JsonElement report, string file, int line) =>
        File(report, file).GetProperty("lines").EnumerateArray().Single(found => found.GetProperty("line").GetInt32() == line);

    private static JsonElement Header(JsonElement report, string file, int line) =>
        File(report, file).GetProperty("headers").EnumerateArray().Single(found => found.GetProperty("line").GetInt32() == line);

    private static string Docs(string name) => Path.Combine(Data, "docs", name);

    private static List<Dictionary<string, string>> Rows(string name)
    {
        var lines = System.IO.File.ReadAllLines(Path.Combine(Data, name));
        var columns = lines[0].Split('\t');
        return [.. lines.Skip(1).Select(line => columns.Zip(line.Split('\t')).ToDictionary(static pair => pair.First, static pair => pair.Second, StringComparer.Ordinal))];
    }

    private static string Repository
    {
        get
        {
            var directory = AppContext.BaseDirectory;
            while (!System.IO.File.Exists(Path.Combine(directory, "Proofmark.slnx")))
            {
                directory = Path.GetDirectoryName(directory)!;
            }

            return directory;
        }
    }
}
