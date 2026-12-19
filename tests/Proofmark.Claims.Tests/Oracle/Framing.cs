extern alias CelOracleTests;

using CelOracleTests::Proofmark.Cel.Tests.Oracle;
using Proofmark.Claims;
using Proofmark.Claims.Gherkin;
using Proofmark.Expressions;

namespace Proofmark.Claims.Tests.Oracle;

internal enum Host { Claims, Gherkin, Line, Given, When, Then }
internal record Slice(string Kind, string Text, Position At);
internal record Frame(List<Slice> Slices, List<Fault> Diagnostics)
{
    public bool Succeeded => Diagnostics.Count == 0;
    public static Frame Empty() => new([], []);

    public void Error(Source source, string code, int start, int length) =>
        Diagnostics.Add(new(code, new(start, start + length), source.Locate(start)));
}

internal interface IFramingParser
{
    Frame Parse(string text, Host host);
}

internal sealed class ProductionFraming : IFramingParser
{
    public Frame Parse(string text, Host host)
    {
        var frame = Frame.Empty();
        if (host == Host.Gherkin)
        {
            var result = GherkinParser.Parse(text);
            foreach (var fault in result.Diagnostics.Select(d => new Fault(d.Code, d.Span, d.Position)))
            {
                frame.Diagnostics.Add(fault);
            }
            void Cells(TableRow? row, string role)
            {
                if (row == null)
                {
                    return;
                }

                foreach (var cell in row.Cells)
                {
                    frame.Slices.Add(new(role, cell.Value, cell.Location));
                }
            }
            void Tags(IEnumerable<Tag> tags, string kind)
            {
                foreach (var tag in tags)
                {
                    frame.Slices.Add(new(kind, tag.Name, tag.Location));
                }
            }
            void Children(IEnumerable<IFeatureChild> nodes)
            {
                foreach (var node in nodes)
                {
                    if (node is Rule rule)
                    {
                        Tags(rule.Tags, "RuleTags");
                        Children(rule.Children);
                    }
                    if (node is Scenario scenario)
                    {
                        Tags(scenario.Tags, "ScenarioTags");
                        foreach (var examples in scenario.Examples)
                        {
                            Tags(examples.Tags, "ExampleTags");
                            Cells(examples.TableHeader, "column");
                            foreach (var row in examples.TableBody)
                            {
                                Cells(row, "example");
                            }
                        }
                    }
                    foreach (var step in node switch { Scenario s => s.Steps, Background b => b.Steps, _ => [] })
                    {
                        frame.Slices.Add(new(step.Keyword.Trim(), step.Text, step.TextLocation));
                        if (step.DocString is { } doc)
                        {
                            frame.Slices.Add(new("doc" + doc.Delimiter + doc.MediaType, doc.Content, doc.Location));
                        }

                        foreach (var row in step.DataTable?.Rows ?? [])
                        {
                            Cells(row, "cell");
                        }
                    }
                }
            }
            Tags(result.Document.Feature?.Tags ?? [], "FeatureTags");
            Children(result.Document.Feature?.Children ?? []);
            frame.Slices.Sort((a, b) => a.At.Line != b.At.Line ? a.At.Line.CompareTo(b.At.Line) : a.At.Column.CompareTo(b.At.Column));
        }
        else if (host == Host.Claims)
        {
            throw new ArgumentException("File headers require the generator's file reader.", nameof(host));
        }
        else
        {
            void Add(string role, ClaimText t) => frame.Slices.Add(new(role, t.Text, t.Position));
            void When(ClaimWhen when)
            {
                foreach (var input in when.Inputs)
                {
                    Add("input", input.Value);
                }

                Add("operation", when.Operation);
            }
            void Given(IClaimGiven given)
            {
                if (given is GivenPriorCall prior) { Add("prior", prior.Call); Add("expected", prior.Expected); }
                else
                {
                    Add("condition", given.Text);
                }
            }
            void Then(IClaimOutcome outcome) =>
                Add("outcome", outcome switch { ThenRuns r => r.Call, ThenThrows t => t.Exception, _ => outcome.Text });

            if (host is Host.When or Host.Given or Host.Then)
            {
                var diagnostics = new List<Diagnostic>();
                var reader = new ClaimLineReader(text, 0, new(1, 1), diagnostics);
                if (host == Host.When && reader.ReadWhen() is { } when)
                {
                    When(when);
                }

                if (host == Host.Given && reader.ReadGiven() is { } given)
                {
                    Given(given);
                }

                if (host == Host.Then)
                {
                    Then(reader.ReadOutcome());
                }

                foreach (var fault in diagnostics.Select(d => new Fault(d.Code, d.Span, d.Position)))
                {
                    frame.Diagnostics.Add(fault);
                }
                return frame;
            }
            var result = ClaimParser.ParseLine(text, new(1, 1));
            if (result.Line is ClaimDefinition def)
            {
                Add("definition", def.Value);
            }

            if (result.Line is ClaimProse)
            {
                frame.Slices.Add(new("prose", text.Trim(), new(1, text.Length - text.TrimStart().Length + 1)));
            }

            if (result.Line is Claim claim)
            {
                When(claim.When);
                foreach (var outcome in claim.Then)
                {
                    Then(outcome);
                }

                foreach (var given in claim.Given)
                {
                    Given(given);
                }

                foreach (var note in claim.Notes.OfType<NotCalledNote>())
                {
                    Add("callee", note.Callee);
                }
            }
            frame.Slices.Sort((a, b) => a.At.Column.CompareTo(b.At.Column));
            foreach (var fault in result.Diagnostics.Select(d => new Fault(d.Code, d.Span, d.Position)))
            {
                frame.Diagnostics.Add(fault);
            }
        }
        return frame;
    }
}

internal sealed class TableFraming(ISyntaxParser syntax) : IFramingParser
{
    public HashSet<string> Visited { get; } = [];

    public Frame Parse(string text, Host host)
    {
        if (host == Host.Gherkin)
        {
            return GherkinMachine.Scan(text, Visited);
        }

        if (host != Host.Claims)
        {
            return new ClaimSlices(text, syntax).Read(host);
        }

        var source = new Source(text);
        var frame = Frame.Empty();
        bool headed = false, open = false;
        int offset = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            int indent = raw.Length - raw.TrimStart().Length;
            int start = offset + indent;
            offset += raw.Length + 1;
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (indent > 0)
            {
                if (!headed)
                {
                    frame.Error(source, "PM0529", start, 0);
                }
                else if (open)
                {
                    if (new ClaimSlices(line, syntax).IsProse)
                    {
                        frame.Error(source, "PM0530", start, 0);
                    }
                    else
                    {
                        frame.Slices.Add(new("line", line, source.Locate(start)));
                    }
                }
            }
            else if (line.StartsWith("using ", StringComparison.Ordinal))
            {
                if (headed)
                {
                    frame.Error(source, "PM0529", start, 0);
                }
                else
                {
                    frame.Slices.Add(new("using", line[6..].Trim(), source.Locate(start)));
                }
            }
            else
            {
                headed = true;
                open = line.Length >= 2 && line[1] == ':' ? line.Length > 2 && line[0] is 'M' or 'P' : HeaderOracle.Accepts(line);
                if (open)
                {
                    frame.Slices.Add(new("header", line, source.Locate(start)));
                }
                else
                {
                    frame.Error(source, "PM0529", start, 0);
                }
            }
        }
        return frame;
    }
}
