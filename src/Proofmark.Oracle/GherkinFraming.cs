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
            var document = new Gherkin.Parser().Parse(new StringReader(text));
            var lines = text.Split('\n');
            return new Frame(
                [.. Slices(document.Feature, lines)
                    .OrderBy(static slice => slice.At.Line)
                    .ThenBy(static slice => slice.At.Column)],
                []);
        }
        catch (ParserException)
        {
            return new Frame([], [new Fault("PM0610", new Span(0, 0), new Position(1, 1))]);
        }
    }
    private static IEnumerable<Slice> Slices(Upstream.Feature? feature, string[] lines)
    {
        if (feature is null)
        {
            yield break;
        }
        foreach (var slice in Tags(feature.Tags, "FeatureTags"))
        {
            yield return slice;
        }
        foreach (var slice in Children(feature.Children, lines))
        {
            yield return slice;
        }
    }
    private static IEnumerable<Slice> Tags(IEnumerable<Upstream.Tag> tags, string kind)
    {
        foreach (var tag in tags)
        {
            yield return new Slice(kind, tag.Name, At(tag.Location));
        }
    }
    private static IEnumerable<Slice> Cells(Upstream.TableRow? row, string role)
    {
        if (row == null)
        {
            yield break;
        }
        foreach (var cell in row.Cells)
        {
            yield return new Slice(role, cell.Value, At(cell.Location));
        }
    }
    private static IEnumerable<Slice> Children(IEnumerable<Upstream.IHasLocation> nodes, string[] lines)
    {
        foreach (var node in nodes)
        {
            if (node is Upstream.Rule rule)
            {
                foreach (var slice in Tags(rule.Tags, "RuleTags"))
                {
                    yield return slice;
                }
                foreach (var slice in Children(rule.Children, lines))
                {
                    yield return slice;
                }
            }
            if (node is Upstream.Scenario scenario)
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
                    foreach (var row in examples.TableBody ?? [])
                    {
                        foreach (var slice in Cells(row, "example"))
                        {
                            yield return slice;
                        }
                    }
                }
            }
            foreach (var step in node switch { Upstream.Scenario s => s.Steps, Upstream.Background b => b.Steps, _ => [] })
            {
                yield return new Slice(step.Keyword.Trim(), step.Text, TextAt(lines, step));
                if (step.DocString is { } doc)
                {
                    yield return new Slice(
                        "doc" + doc.Delimiter + (doc.ContentType ?? ""),
                        doc.Content.Replace(Environment.NewLine, "\n", StringComparison.Ordinal),
                        At(doc.Location));
                }
                if (step.DataTable is { } table)
                {
                    foreach (var row in table.Rows)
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
