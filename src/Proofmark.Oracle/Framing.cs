using Proofmark.Expressions;
using ClaimsGherkin = Proofmark.Claims.Gherkin;
namespace Proofmark.Oracle;

internal sealed record Slice(string Kind, string Text, Position At);
internal sealed record Frame(Slice[] Slices, Fault[] Diagnostics)
{
    public bool Succeeded => Diagnostics.Length == 0;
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
        return new Frame(
            [.. Slices(result.Document.Feature)
                .OrderBy(static slice => slice.At.Line)
                .ThenBy(static slice => slice.At.Column)],
            [.. result.Diagnostics.Select(static d => new Fault(d.Code, d.Span, d.Position))]);
    }
    private static IEnumerable<Slice> Slices(ClaimsGherkin.Feature? feature)
    {
        if (feature is null)
        {
            yield break;
        }
        foreach (var slice in Tags(feature.Tags, "FeatureTags"))
        {
            yield return slice;
        }
        foreach (var slice in Children(feature.Children))
        {
            yield return slice;
        }
    }
    private static IEnumerable<Slice> Tags(IEnumerable<ClaimsGherkin.Tag> tags, string kind)
    {
        foreach (var tag in tags)
        {
            yield return new Slice(kind, tag.Name, tag.Location);
        }
    }
    private static IEnumerable<Slice> Cells(ClaimsGherkin.TableRow? row, string role)
    {
        if (row == null)
        {
            yield break;
        }
        foreach (var cell in row.Cells)
        {
            yield return new Slice(role, cell.Value, cell.Location);
        }
    }
    private static IEnumerable<Slice> Children(IEnumerable<ClaimsGherkin.IFeatureChild> nodes)
    {
        foreach (var node in nodes)
        {
            if (node is ClaimsGherkin.Rule rule)
            {
                foreach (var slice in Tags(rule.Tags, "RuleTags"))
                {
                    yield return slice;
                }
                foreach (var slice in Children(rule.Children))
                {
                    yield return slice;
                }
            }
            if (node is ClaimsGherkin.Scenario scenario)
            {
                foreach (var slice in Tags(scenario.Tags, "ScenarioTags"))
                {
                    yield return slice;
                }
                foreach (var examples in scenario.Examples)
                {
                    foreach (var slice in Tags(examples.Tags, "ExampleTags"))
                    {
                        yield return slice;
                    }
                    foreach (var slice in Cells(examples.TableHeader, "column"))
                    {
                        yield return slice;
                    }
                    foreach (var row in examples.TableBody)
                    {
                        foreach (var slice in Cells(row, "example"))
                        {
                            yield return slice;
                        }
                    }
                }
            }
            foreach (var step in node switch { ClaimsGherkin.Scenario s => s.Steps, ClaimsGherkin.Background b => b.Steps, _ => [] })
            {
                yield return new Slice(step.Keyword.Trim(), step.Text, step.TextLocation);
                if (step.DocString is { } doc)
                {
                    yield return new Slice("doc" + doc.Delimiter + doc.MediaType, doc.Content, doc.Location);
                }
                foreach (var row in step.DataTable?.Rows ?? [])
                {
                    foreach (var slice in Cells(row, "cell"))
                    {
                        yield return slice;
                    }
                }
            }
        }
    }
}
