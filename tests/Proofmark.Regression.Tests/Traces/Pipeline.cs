using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Expressions;
using Proofmark.Generator;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Gherkin;
using Proofmark.Generator.Tests;
using Proofmark.Hosting;
using Proofmark.Hosting.Tests.YamlHost;
using Proofmark.Scenarios;
using Proofmark.Scenarios.Tests.Model;

namespace Proofmark.Regression.Tests.Traces;

/// <summary>
/// Runs one document through every stage that exists today and writes down what each stage did, so a regression at a
/// seam between slices shows as a changed line in a snapshot. Positions are mapped only through the product's own
/// seams (<see cref="HostedFragment.Locate"/>, <see cref="DocGherkin.Spot"/>, <see cref="DocLine.SourceColumn"/>),
/// and every diagnostic is rendered at its line and column in the outermost file.
/// <code>
/// add.claims.yaml ──▶ host ✓ → claim ✓ → expression ✗ PM0103 at add.claims.yaml:4:12 → stopped at expression
/// </code>
/// The trace stops at the last stage that is real. Claims are checked and evaluated through an IShapeSource and a
/// runner, and generated test bodies; none exists yet, so no trace goes past the round trip.
/// </summary>
internal sealed partial class Pipeline
{
    /// <summary>The line every trace that reads claims ends with: where the pipeline stops today.</summary>
    internal const string NotWired = "check ⋯ not wired: claims are typed through IShapeSource and run by generated tests, which don't exist yet";

    private static readonly HostCatalog Hosts = new([new YamlClaimsHost()]);

    private readonly HostDocument _document;
    private readonly StringBuilder _text = new();
    private readonly List<string> _found = [];
    private readonly List<string> _seams = [];
    private string _front = "";

    private Pipeline(HostDocument document) => _document = document;

    /// <summary>Traces a document, read by the front end its file name picks.</summary>
    /// <param name="path">The file name, which every location names.</param>
    /// <param name="text">The file's text.</param>
    public static PipelineTrace Run(string path, string text)
    {
        var pipeline = new Pipeline(new HostDocument(path, text));
        pipeline.Run();
        return new PipelineTrace(pipeline._text.ToString().TrimEnd('\n') + "\n", pipeline._found, pipeline._seams);
    }

    private void Run()
    {
        if (_document.Path.EndsWith(".feature", StringComparison.Ordinal))
        {
            _front = "feature";
            Line(0, "host — none: the Gherkin parser reads a .feature file itself");
            Gherkin(_document.Text, position => new SourceLocation(_document.Path, position.Line, position.Column), 0);
        }
        else if (_document.Path.EndsWith(".cs", StringComparison.Ordinal))
        {
            _front = "doc";
            Doc();
        }
        else
        {
            _front = "host";
            Host();
        }

        if (_seams.Exists(static s => s.EndsWith("round trip ✓", StringComparison.Ordinal)))
        {
            Line(0, NotWired);
        }
    }

    private void Host()
    {
        var reading = Hosts.Read(_document, TestContext.Current.CancellationToken);
        var name = Hosts.Hosts.FirstOrDefault(h => h.Reads(_document.Path))?.Name ?? "no host";
        Line(0, $"host {Mark(reading.Diagnostics.Count == 0)} {name}: {Count(reading.Fragments.Count, "fragment")}");
        foreach (var diagnostic in reading.Diagnostics)
        {
            Report(diagnostic, 1);
        }

        if (reading.Diagnostics.Count > 0)
        {
            _seams.Add("host ✗");
        }

        var number = 0;
        foreach (var fragment in reading.Fragments)
        {
            number++;
            var at = fragment.Locate(1, 1);
            Line(0, $"fragment {number}: {Kind(fragment.Kind)} under '{fragment.Subject}' at {at}");
            if (fragment.Kind == FragmentKind.Claims)
            {
                Claims(fragment.Text, position => fragment.Locate(position.Line, position.Column), 1);
            }
            else
            {
                Gherkin(fragment.Text, position => fragment.Locate(position.Line, position.Column), 1);
            }
        }
    }

    private void Doc()
    {
        var tree = CSharpSyntaxTree.ParseText(_document.Text, Driver.Parse, path: _document.Path, cancellationToken: TestContext.Current.CancellationToken);
        var compilation = CSharpCompilation.Create(
            "Regression",
            [tree],
            [Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
        var members = Driver.Outputs(Driver.Create().RunGenerators(compilation, TestContext.Current.CancellationToken), TrackingNames.ClaimMembers)
            .Select(static output => (DocMember)output.Value)
            .ToList();
        Line(0, $"doc ✓ the generator bound {Count(members.Count, "member")} with claim blocks");
        foreach (var member in members)
        {
            Line(0, $"member {member.Name} ({member.Kind}) at {Location(member.Spot)}");
            var number = 0;
            foreach (var block in member.Blocks)
            {
                number++;
                var at = block.Lines.Count > 0 ? Location(block.Lines[0].Spot) : Location(member.Spot);
                if (block.Lang == "gherkin")
                {
                    var scenarios = DocGherkin.Read(member, block);
                    Line(1, $"block {number}: gherkin, {Count(block.Lines.Count, "line")}, at {at}");
                    Gherkin(scenarios.Text, position => Location(scenarios.Spot(position)), 2);
                }
                else
                {
                    Line(1, $"block {number}: claims, {Count(block.Lines.Count, "line")}, at {at}");
                    var lines = block.Lines;
                    Claims(
                        string.Join("\n", lines.Select(static l => l.Text)),
                        position =>
                        {
                            var line = lines[Math.Min(position.Line, lines.Count) - 1];
                            return new SourceLocation(line.Spot.Path, line.Spot.Line, line.SourceColumn(position.Column - 1));
                        },
                        2);
                }
            }
        }
    }

    private void Claims(string text, Func<Position, SourceLocation> map, int depth)
    {
        var block = ClaimParser.ParseBlock(text, new Position(1, 1));
        if (Stages(["claim", "expression"], block.Diagnostics, map, depth, gherkin: false))
        {
            RoundTrip(block.Claims, map, depth, "claims");
        }
    }

    private void Gherkin(string text, Func<Position, SourceLocation> map, int depth)
    {
        var parsed = ScenarioParser.Parse(text);
        if (Stages(["gherkin", "scenario", "expression"], parsed.Diagnostics, map, depth, gherkin: true))
        {
            RoundTrip(parsed.Claims, map, depth, "gherkin");
        }
    }

    /// <summary>Marks each stage, renders every diagnostic at its outermost location, and says where it stopped.</summary>
    /// <returns>Whether every stage passed.</returns>
    private bool Stages(string[] stages, IReadOnlyList<Diagnostic> diagnostics, Func<Position, SourceLocation> map, int depth, bool gherkin)
    {
        var failed = diagnostics.Select(d => StageOf(d.Code, gherkin)).ToHashSet(StringComparer.Ordinal);
        Line(depth, string.Join(" → ", stages.Select(stage => $"{stage} {Mark(!failed.Contains(stage))}")));
        foreach (var diagnostic in diagnostics)
        {
            Report(new HostDiagnostic(diagnostic.Code, diagnostic.Message, map(diagnostic.Position)), depth + 1);
            Named(diagnostic.Message, map, depth + 2);
        }

        var stopped = stages.FirstOrDefault(failed.Contains);
        if (stopped is not null)
        {
            Line(depth, $"stopped at {stopped}");
            _seams.Add($"{_front} › {(gherkin ? "gherkin" : "claims")} › {stopped} ✗");
        }

        return stopped is null;
    }

    /// <summary>
    /// Each claim, then the round trip a layout change makes: the record printed as one line and read back, and printed
    /// as a scenario and read back, must mean the same.
    /// </summary>
    private void RoundTrip(IReadOnlyList<Claim> claims, Func<Position, SourceLocation> map, int depth, string kind)
    {
        if (claims.Count == 0)
        {
            Line(depth, "no claims to round-trip");
            return;
        }

        var held = true;
        foreach (var claim in claims)
        {
            Line(depth, $"claim at {map(claim.Location)}: {Meaning.Of(claim)}");
            var line = ClaimPrinter.TryPrintLine(claim, out var printed)
                ? Back(claim, ClaimParser.ParseLine(printed, new Position(1, 1)) is { Line: Claim read, Diagnostics.Count: 0 } ? read : null, "line")
                : "line — refused: the claim has no one-line form";
            var scenario = ClaimPrinter.TryPrintFeature("Round trip", [claim], out var feature)
                ? Back(claim, ScenarioParser.Parse(feature) is { Claims: [var only], Diagnostics.Count: 0 } ? only : null, "scenario")
                : "scenario — refused: a prose note would read as Gherkin";
            held &= !line.Contains('✗', StringComparison.Ordinal) && !scenario.Contains('✗', StringComparison.Ordinal);
            Line(depth + 1, $"round trip {line}; {scenario}");
        }

        _seams.Add($"{_front} › {kind} › round trip {Mark(held)}");
    }

    private static string Back(Claim claim, Claim? read, string layout) =>
        read is null ? $"{layout} ✗ does not read back"
        : Meaning.Of(read) == Meaning.Of(claim) ? $"{layout} ✓"
        : $"{layout} ✗ reads back as {Meaning.Of(read)}";

    /// <summary>
    /// A position a message names is one in the text the parser was given; where that text is a fragment of a larger
    /// file, the reader sees a different line and column. Each such position is flagged with where it really is.
    /// </summary>
    private void Named(string message, Func<Position, SourceLocation> map, int depth)
    {
        foreach (Match match in NamedPosition().Matches(message))
        {
            var named = new Position(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
            var real = map(named);
            if (real.Line != named.Line || real.Column != named.Column)
            {
                Line(depth, $"⚠ the message names {named}, a position in the fragment; in {real.Path} that is {real.Line}:{real.Column}");
            }
        }
    }

    private void Report(HostDiagnostic diagnostic, int depth)
    {
        _found.Add($"{diagnostic.Code} at {diagnostic.Location}");
        foreach (var line in diagnostic.Render(_document).Split('\n'))
        {
            Line(depth, line);
        }
    }

    /// <summary>
    /// The stage a code belongs to: the core's lexer and parser (PM01xx–PM04xx), the Gherkin syntax (PM061x), the
    /// scenario shapes and outlines (the rest of PM06xx), or the claim line (PM05xx, PM062x). A claim-line refusal
    /// inside a Gherkin step is the scenario stage's.
    /// </summary>
    private static string StageOf(string code, bool gherkin) =>
        string.CompareOrdinal(code, "PM0500") < 0 ? "expression"
        : code.StartsWith("PM061", StringComparison.Ordinal) ? "gherkin"
        : gherkin || code.StartsWith("PM060", StringComparison.Ordinal) || code.StartsWith("PM063", StringComparison.Ordinal) ? "scenario"
        : "claim";

    private static SourceLocation Location(Generator.Model.SourceSpot spot) => new(spot.Path, spot.Line, spot.Column);

    private static string Kind(FragmentKind kind) => kind == FragmentKind.Claims ? "claims" : "gherkin";

    private static string Mark(bool passed) => passed ? "✓" : "✗";

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    private void Line(int depth, string line) => _text.Append(' ', depth * 2).Append(line.TrimEnd()).Append('\n');

    [GeneratedRegex(@" at (\d+):(\d+)\b")]
    private static partial Regex NamedPosition();
}

/// <summary>What a trace found: its text, each diagnostic as <c>CODE at path:line:col</c>, and the seams it crossed.</summary>
/// <param name="Text">The trace, as its snapshot holds it.</param>
/// <param name="Found">Every diagnostic, as <c>PM0103 at add.claims.yaml:4:12</c>.</param>
/// <param name="Seams">Where each fragment went: <c>host › claims › expression ✗</c> or <c>doc › gherkin › round trip ✓</c>.</param>
internal sealed record PipelineTrace(string Text, IReadOnlyList<string> Found, IReadOnlyList<string> Seams);
