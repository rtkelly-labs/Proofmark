using Gherkin;
using Proofmark.Expressions;
using Upstream = Gherkin.Ast;
namespace Proofmark.Oracle;

internal sealed class GherkinFraming : IFramingParser
{
    public Frame Parse(string text)
    {
        try
        {
            var document = new Gherkin.Parser().Parse(new StringReader(text)); var frame = Frame.Empty(); var lines = text.Split('\n');
            void Cells(Upstream.TableRow? row, string role)
            {
                if (row == null)
                {
                    return;
                }
                foreach (var cell in row.Cells)
                {
                    frame.Slices.Add(new(role, cell.Value, At(cell.Location)));
                }
            }
            void Tags(IEnumerable<Upstream.Tag> tags, string kind)
            {
                foreach (var tag in tags)
                {
                    frame.Slices.Add(new(kind, tag.Name, At(tag.Location)));
                }
            }
            void Children(IEnumerable<Upstream.IHasLocation> nodes)
            {
                foreach (var node in nodes)
                {
                    if (node is Upstream.Rule rule)
                    {
                        Tags(rule.Tags, "RuleTags");
                        Children(rule.Children);
                    }
                    if (node is Upstream.Scenario scenario)
                    {
                        Tags(scenario.Tags, "ScenarioTags");
                        foreach (var examples in scenario.Examples)
                        {
                            Tags(examples.Tags, "ExampleTags");
                            Cells(examples.TableHeader, "column");
                            foreach (var row in examples.TableBody ?? [])
                            {
                                Cells(row, "example");
                            }
                        }
                    }
                    foreach (var step in node switch { Upstream.Scenario s => s.Steps, Upstream.Background b => b.Steps, _ => [] })
                    {
                        frame.Slices.Add(new(step.Keyword.Trim(), step.Text, TextAt(lines, step)));
                        if (step.DocString is { } doc)
                        {
                            frame.Slices.Add(new(
                                "doc" + doc.Delimiter + (doc.ContentType ?? ""),
                                doc.Content.Replace(Environment.NewLine, "\n", StringComparison.Ordinal),
                                At(doc.Location)));
                        }
                        if (step.DataTable is { } table)
                        {
                            foreach (var row in table.Rows)
                            {
                                Cells(row, "cell");
                            }
                        }
                    }
                }
            }
            if (document.Feature is { } feature)
            {
                Tags(feature.Tags, "FeatureTags");
                Children(feature.Children);
            }
            frame.Slices.Sort(static (a, b) => a.At.Line != b.At.Line ? a.At.Line.CompareTo(b.At.Line) : a.At.Column.CompareTo(b.At.Column));
            return frame;
        }
        catch (ParserException)
        {
            return new Frame([], [new Fault("PM0610", new Span(0, 0), new Position(1, 1))]);
        }
    }
    private static Position At(Upstream.Location location) => new(location.Line, location.Column);
    private static Position TextAt(string[] lines, Upstream.Step step)
    {
        var line = lines[step.Location.Line - 1].TrimEnd('\r');
        var start = step.Location.Column - 1 + step.Keyword.Length;
        while (start < line.Length && char.IsWhiteSpace(line[start]))
        {
            start++;
        }
        return new Position(step.Location.Line, start + 1);
    }
}
