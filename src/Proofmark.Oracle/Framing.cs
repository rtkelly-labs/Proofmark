using Proofmark.Expressions;
using ClaimsGherkin = Proofmark.Claims.Gherkin;
namespace Proofmark.Oracle;

internal sealed record Slice(string Kind, string Text, Position At);
internal sealed record Frame(List<Slice> Slices, List<Fault> Diagnostics)
{
    public bool Succeeded => Diagnostics.Count == 0;
    public static Frame Empty() => new([], []);
}
internal interface IFramingParser
{
    Frame Parse(string text);
}
internal sealed class ProductionFraming : IFramingParser
{
    public Frame Parse(string text)
    {
        var result = ClaimsGherkin.GherkinParser.Parse(text);
        var frame = new Frame([], [.. result.Diagnostics.Select(static d => new Fault(d.Code, d.Span, d.Position))]);
        void Cells(ClaimsGherkin.TableRow? row, string role)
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
        void Tags(IEnumerable<ClaimsGherkin.Tag> tags, string kind)
        {
            foreach (var tag in tags)
            {
                frame.Slices.Add(new(kind, tag.Name, tag.Location));
            }
        }
        void Children(IEnumerable<ClaimsGherkin.IFeatureChild> nodes)
        {
            foreach (var node in nodes)
            {
                if (node is ClaimsGherkin.Rule rule)
                {
                    Tags(rule.Tags, "RuleTags");
                    Children(rule.Children);
                }
                if (node is ClaimsGherkin.Scenario scenario)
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
                foreach (var step in node switch { ClaimsGherkin.Scenario s => s.Steps, ClaimsGherkin.Background b => b.Steps, _ => [] })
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
        if (result.Document.Feature is { } feature)
        {
            Tags(feature.Tags, "FeatureTags");
            Children(feature.Children);
        }
        frame.Slices.Sort(static (a, b) => a.At.Line != b.At.Line ? a.At.Line.CompareTo(b.At.Line) : a.At.Column.CompareTo(b.At.Column));
        return frame;
    }
}
