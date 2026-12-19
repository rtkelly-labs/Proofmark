using Proofmark.Expressions;

namespace Proofmark.Claims.Tests.Oracle;

/// <summary>Line DFA with separate Background and Scenario columns for step contexts.
/// A tag run is classified by its next title. A fence temporarily changes the scanner alphabet.</summary>
internal static class GherkinMachine
{
    private enum State
    {
        Start, Language, FeatureTags, Feature, FeatureText, RuleTags, Rule, RuleText,
        Background, BackgroundText, ScenarioTags, Scenario, ScenarioText, ExampleTags, Examples,
        ExampleText, Rows, Step, Table, TableDoc, TableDone, Doc, Done, DocTable
    }

    private enum Kind { Empty, Comment, Language, Feature, Rule, Background, Scenario, Examples, Tags, Step, Row, Fence, Text }
    private static readonly Dictionary<(State, Kind, bool), State> Edges = Build();
    private static readonly string[] Steps = ["Given ", "When ", "Then ", "And ", "But ", "* "];

    private static Dictionary<(State, Kind, bool), State> Build()
    {
        var edges = new Dictionary<(State, Kind, bool), State>();
        foreach (bool background in new[] { false, true })
        {
            foreach (var s in Enum.GetValues<State>())
            {
                void On(Kind kind, State next) => edges.Add((s, kind, background), next);
                if (s is State.Doc or State.TableDoc)
                {
                    On(Kind.Text, s);
                    On(Kind.Fence, s == State.Doc ? State.Done : State.TableDone);
                    continue;
                }
                On(Kind.Empty, s);
                bool title = s is State.Feature or State.Rule or State.Background or State.Scenario or State.Examples;
                var description = title ? s + 1 : s;
                On(Kind.Comment, description);
                if (title || s is State.FeatureText or State.RuleText or State.BackgroundText or State.ScenarioText or State.ExampleText)
                {
                    On(Kind.Text, description);
                }

                On(Kind.Tags, s switch
                {
                    State.Start or State.Language => State.FeatureTags,
                    State.FeatureTags or State.RuleTags or State.ScenarioTags or State.ExampleTags => s,
                    _ => State.RuleTags,
                });
                if (s == State.Start)
                {
                    On(Kind.Language, State.Language);
                }

                if (s is State.Start or State.Language or State.FeatureTags)
                {
                    On(Kind.Feature, State.Feature);
                }
                else if (s == State.RuleTags)
                {
                    On(Kind.Rule, State.Rule);
                }
                else if (s == State.ScenarioTags)
                {
                    On(Kind.Scenario, State.Scenario);
                }
                else if (s == State.ExampleTags)
                {
                    On(Kind.Examples, State.Examples);
                }
                else
                {
                    On(Kind.Scenario, State.Scenario);
                    On(Kind.Rule, State.Rule);
                    if (s is State.Feature or State.FeatureText or State.Rule or State.RuleText)
                    {
                        On(Kind.Background, State.Background);
                    }
                    else
                    {
                        if (s is State.Examples or State.ExampleText or State.Rows)
                        {
                            On(Kind.Row, State.Rows);
                        }
                        else
                        {
                            On(Kind.Step, State.Step);
                        }

                        if (s is not (State.Background or State.BackgroundText) && !(s >= State.Step && background))
                        {
                            On(Kind.Examples, State.Examples);
                        }
                    }
                    if (s is State.Step or State.Table)
                    {
                        On(Kind.Row, State.Table);
                        On(Kind.Fence, s == State.Step ? State.Doc : State.TableDoc);
                    }
                    if (s is State.Done or State.DocTable)
                    {
                        On(Kind.Row, State.DocTable);
                    }
                }
            }
        }

        return edges;
    }

    private static Kind Classify(string raw)
    {
        var line = raw.TrimStart();
        if (line.Length == 0)
        {
            return Kind.Empty;
        }

        if (line[0] == '@')
        {
            return Kind.Tags;
        }

        if (line[0] == '#')
        {
            return line[1..].TrimStart().StartsWith("language:", StringComparison.Ordinal) ? Kind.Language : Kind.Comment;
        }

        if (line[0] == '|')
        {
            return Kind.Row;
        }

        if (line.StartsWith("\"\"\"", StringComparison.Ordinal) || line.StartsWith("```", StringComparison.Ordinal))
        {
            return Kind.Fence;
        }

        if (Steps.Any(s => line.StartsWith(s, StringComparison.Ordinal)))
        {
            return Kind.Step;
        }

        int colon = line.AsSpan().IndexOf(':');
        return colon < 0 ? Kind.Text : line[..colon] switch
        {
            "Feature" or "Business Need" or "Ability" => Kind.Feature,
            "Rule" => Kind.Rule,
            "Background" => Kind.Background,
            "Example" or "Scenario" or "Scenario Outline" or "Scenario Template" => Kind.Scenario,
            "Examples" or "Scenarios" => Kind.Examples,
            _ => Kind.Text,
        };
    }

    private static int Cells(string line, int at, Source source, Frame result, string role)
    {
        int start = 1, width = 0;
        var value = new System.Text.StringBuilder();
        for (int c = 1; c < line.Length; c++)
        {
            if (line[c] == '|')
            {
                width++;
                while (start < c && char.IsWhiteSpace(line[start]))
                {
                    start++;
                }

                result.Slices.Add(new(role, value.ToString().Trim(' ', '\t', '\r', '\v', '\f'), source.Locate(at + start)));
                value.Clear();
                start = c + 1;
            }
            else if (line[c] == '\\' && c + 1 < line.Length && line[c + 1] is 'n' or '|' or '\\')
            {
                c++;
                value.Append(line[c] == 'n' ? '\n' : line[c]);
            }
            else
            {
                value.Append(line[c]);
            }
        }
        return width;
    }

    public static Frame Scan(string text, ISet<string> visited)
    {
        var source = new Source(text);
        var result = Frame.Empty();
        var lines = text.Split('\n');
        var kinds = lines.Select(Classify).ToArray();
        var state = State.Start;
        int offset = 0, width = -1;
        string? delimiter = null;
        var content = new List<string>();
        string doc = "";
        Position opener = default;
        void EmitDoc() => result.Slices.Add(new(doc, string.Join("\n", content), opener));
        visited.Add(state.ToString());
        bool background = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string raw = lines[i].TrimEnd('\r');
            string line = raw.TrimStart();
            int at = offset + raw.Length - line.Length;
            offset += lines[i].Length + 1;
            var kind = kinds[i];
            if (delimiter != null)
            {
                kind = line.StartsWith(delimiter, StringComparison.Ordinal) ? Kind.Fence : Kind.Text;
            }

            if (kind == Kind.Language && (state != State.Start || line[(line.AsSpan().IndexOf(':') + 1)..].Trim() != "en"))
            {
                if (state == State.Start)
                {
                    result.Error(source, "PM0614", at, line.TrimEnd().Length);
                }

                kind = Kind.Comment;
            }
            if (!Edges.TryGetValue((state, kind, background), out var next))
            {
                if (!Edges.TryGetValue((state, Kind.Text, background), out next))
                {
                    result.Error(source, "PM0610", at, line.TrimEnd().Length);
                    continue;
                }
                kind = Kind.Text;
            }
            switch (kind)
            {
                case Kind.Background: background = true; break;
                case Kind.Rule or Kind.Scenario: background = false; break;
                case Kind.Tags:
                    if (next == State.RuleTags && state != State.RuleTags)
                    {
                        int j = i + 1;
                        while (j < kinds.Length && kinds[j] is Kind.Tags or Kind.Comment or Kind.Empty)
                        {
                            j++;
                        }

                        if (j < kinds.Length && kinds[j] == Kind.Scenario)
                        {
                            next = State.ScenarioTags;
                        }

                        if (j < kinds.Length && kinds[j] == Kind.Examples && Edges.ContainsKey((state, Kind.Examples, background)))
                        {
                            next = State.ExampleTags;
                        }
                    }
                    int p = 0;
                    string tagLine = System.Text.RegularExpressions.Regex.Split(line, @"\s+#")[0];
                    foreach (var tag in tagLine.Split('@').Skip(1))
                    {
                        if (tag.TrimEnd().Any(char.IsWhiteSpace))
                        {
                            result.Error(source, "PM0613", at + p, tag.TrimEnd().Length + 1);
                            break;
                        }
                        if (tag.TrimEnd().Length > 0)
                        {
                            result.Slices.Add(new(next.ToString(), "@" + tag.TrimEnd(), source.Locate(at + p)));
                        }

                        p += tag.Length + 1;
                    }
                    break;
                case Kind.Text when delimiter != null:
                    var bodyText = raw[Math.Min(opener.Column - 1, raw.Length - line.Length)..];
                    foreach (char quote in new[] { '"', (char)96 })
                    {
                        bodyText = bodyText.Replace(string.Concat(Enumerable.Repeat("\\" + quote, 3)), new string(quote, 3), StringComparison.Ordinal);
                    }

                    content.Add(bodyText);
                    break;
                case Kind.Fence:
                    if (delimiter == null)
                    {
                        delimiter = line[..3];
                        opener = source.Locate(at);
                        doc = "doc" + delimiter + line[3..].Trim();
                        content.Clear();
                    }
                    else
                    {
                        EmitDoc();
                        delimiter = null;
                    }
                    break;
                case Kind.Row:
                    string role = next != State.Rows ? "cell" : state == State.Rows ? "example" : "column";
                    int cells = Cells(line, at, source, result, role);
                    if (state != next)
                    {
                        width = cells;
                    }

                    if (width != cells)
                    {
                        result.Error(source, "PM0612", at, line.TrimEnd().Length);
                    }

                    break;
                case Kind.Step:
                    int gap = line.AsSpan().IndexOf(' ');
                    var body = line[(gap + 1)..].TrimStart();
                    result.Slices.Add(new(line[..gap], body.TrimEnd(), source.Locate(at + line.Length - body.Length)));
                    break;
            }
            state = next;
            visited.Add(state.ToString());
        }
        if (delimiter != null)
        {
            EmitDoc();
        }

        if (state is State.Language or State.FeatureTags or State.RuleTags or State.ExampleTags or State.ScenarioTags or State.Doc or State.TableDoc)
        {
            result.Error(source, "PM0611", text.Length, 0);
        }

        return result;
    }
}
