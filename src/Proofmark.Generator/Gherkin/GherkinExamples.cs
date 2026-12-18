using System.Globalization;
using System.Text;

namespace Proofmark.Generator.Gherkin;

/// <summary>
/// How a Scenario Outline's Examples rows read: each row is a theory row, named by its place and its cells, and a cell
/// that doesn't fit its column's use is reported as <c>PM0703</c> on the cell.
/// </summary>
internal static class GherkinExamples
{
    /// <summary>The most characters of one cell a name or message quotes.</summary>
    internal const int MaxQuoted = 60;

    /// <summary>The <c>PM0704</c> message for an Outline whose Examples have a header but no rows.</summary>
    internal const string NoRows = "PM0704 the outline has Examples but no rows, so it never runs; add a row under the header, or make it a Scenario";

    /// <summary>
    /// The display name of one Examples row. Rows count from 1 within their Examples block, after the header.
    /// <para><c>("Checkout › Pay", 2, [answer, result], [Err(Declined), Unpaid]) ──▶ "Checkout › Pay [row 2: answer = Err(Declined), result = Unpaid]"</c></para>
    /// </summary>
    /// <param name="scenario">The outline's display name.</param>
    /// <param name="row">The row's number within its Examples block, from 1.</param>
    /// <param name="columns">The Examples header's column names.</param>
    /// <param name="cells">The row's cells, as written.</param>
    internal static string RowDisplayName(string scenario, int row, IReadOnlyList<string> columns, IReadOnlyList<string> cells)
    {
        var name = new StringBuilder(scenario).Append(" [row ").Append(row.ToString(CultureInfo.InvariantCulture));
        for (var i = 0; i < cells.Count; i++)
        {
            _ = name.Append(i == 0 ? ": " : ", ").Append(columns[i]).Append(" = ").Append(Quote(cells[i]));
        }

        return name.Append(']').ToString();
    }

    /// <summary>
    /// The <c>PM0703</c> message for a cell that is not a value its column's use accepts.
    /// <para><c>(2, answer, Err(Declned), "a value of IPayments.Charge's result", Declined) ──▶ "PM0703 Examples row 2, 'answer': Err(Declned) is not a value of IPayments.Charge's result; did you mean Declined?"</c></para>
    /// </summary>
    /// <param name="row">The row's number within its Examples block, from 1.</param>
    /// <param name="column">The cell's column.</param>
    /// <param name="cell">The cell, as written.</param>
    /// <param name="expected">What the column's use takes, in Proofmark's words: <c>a number</c>, <c>a value of X</c>.</param>
    /// <param name="suggestion">The closest value the use does take, or <see langword="null" /> when none is close.</param>
    internal static string CellMismatch(int row, string column, string cell, string expected, string? suggestion)
    {
        var message = "PM0703 Examples row " + row.ToString(CultureInfo.InvariantCulture) + ", '" + column + "': "
            + Quote(cell) + " is not " + expected;
        return suggestion is null ? message : message + "; did you mean " + suggestion + "?";
    }

    /// <summary>
    /// The candidate closest to what was written, if it is near enough to be a slip: at most one edit for a short
    /// name, and a third of its length for a longer one. Case differences cost nothing, and a tie goes to the
    /// candidate listed first.
    /// <para><c>Declned, [Approved, Declined] ──▶ Declined</c></para>
    /// <para><c>Refunded, [Approved, Declined] ──▶ none</c></para>
    /// </summary>
    /// <param name="written">The name as written.</param>
    /// <param name="candidates">The names the use accepts.</param>
    internal static string? Closest(string written, IEnumerable<string> candidates)
    {
        var budget = Math.Max(1, written.Length / 3);
        string? best = null;
        var bestDistance = budget + 1;
        foreach (var candidate in candidates)
        {
            if (string.Equals(candidate, written, StringComparison.Ordinal))
            {
                return null;
            }

            var distance = Distance(written.ToUpperInvariant(), candidate.ToUpperInvariant());
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>The edits (insert, delete, replace, or swap two neighbours) that turn one name into the other.</summary>
    internal static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1][];
        for (var i = 0; i <= a.Length; i++)
        {
            d[i] = new int[b.Length + 1];
            d[i][0] = i;
        }

        for (var j = 0; j <= b.Length; j++)
        {
            d[0][j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i][j] = Math.Min(Math.Min(d[i - 1][j] + 1, d[i][j - 1] + 1), d[i - 1][j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    d[i][j] = Math.Min(d[i][j], d[i - 2][j - 2] + 1);
                }
            }
        }

        return d[a.Length][b.Length];
    }

    /// <summary>
    /// A cell as quoted in a name or message, cut to <see cref="MaxQuoted" /> characters.
    /// <para><c>Err(Declined) ──▶ Err(Declined)</c></para>
    /// <para><c>61 × 'a' ──▶ 60 × 'a' + "…"</c></para>
    /// </summary>
    internal static string Quote(string cell) =>
        cell.Length <= MaxQuoted ? cell : cell.Substring(0, MaxQuoted) + "…";
}
