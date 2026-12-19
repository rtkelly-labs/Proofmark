extern alias CelOracleTests;

using System.Text.RegularExpressions;
using CelOracleTests::Proofmark.Cel.Tests.Oracle;
using Proofmark.Expressions;

namespace Proofmark.Claims.Tests.Oracle;

internal sealed class HostChecks(IFramingParser left, IFramingParser right, CelOracle syntax)
{
    public int Frames { get; private set; }
    public int Expressions { get; private set; }

    public Frame Check(string text, Host host, int line = 1, int column = 1)
    {
        var a = left.Parse(text, host);
        var b = right.Parse(text, host);
        if (a.Succeeded != b.Succeeded || !a.Slices.SequenceEqual(b.Slices) || !a.Diagnostics.SequenceEqual(b.Diagnostics))
        {
            throw new InvalidOperationException($"Framing [{text}] {Describe(a)} vs {Describe(b)}");
        }

        Frames++;
        Host? previous = null;
        foreach (var item in a.Slices)
        {
            int row = line + item.At.Line - 1;
            int col = item.At.Column + (item.At.Line == 1 ? column - 1 : 0);
            if (item.Kind is "header" or "using" or "prose" || item.Text.Length == 0)
            {
                continue;
            }

            if (item.Kind == "line")
            {
                Check(item.Text, Host.Line, row, col);
            }
            else if (host == Host.Gherkin)
            {
                if (item.Kind == "example")
                {
                    Expression(item.Text, row, col, Mode.Spec);
                }

                if (item.Kind is not ("Given" or "When" or "Then" or "And" or "But" or "*"))
                {
                    continue;
                }

                if (item.Kind is "Given" or "When" or "Then")
                {
                    previous = Enum.Parse<Host>(item.Kind);
                }

                if (previous == null)
                {
                    continue;
                }
                // Preserve the source columns of outline placeholders through the host grammar.
                var body = Regex.Replace(item.Text, @"<([a-zA-Z_]\w*)>", " $1 ");
                int indent = body.Length - body.TrimStart().Length;
                Check(body.Trim(), previous.Value, row, col + indent);
            }
            else
            {
                Expression(item.Text, row, col, item.Kind == "definition" ? Mode.Definition : Mode.Spec);
            }
        }
        return a;
    }

    private static string Describe(Frame f) => string.Join(" ", f.Slices) + " " + string.Join(" ", f.Diagnostics);

    private void Expression(string text, int line, int column, Mode mode)
    {
        syntax.Check(new Source(text, line, column), mode);
        Expressions++;
    }
}
