using Cronos;
using System.Globalization;

namespace Examples.ScheduleDemo;

/// <summary>Example consumer of Cronos.</summary>
public static class Schedule
{
    /// <summary>Finds the first scheduled occurrence strictly after the supplied UTC instant.</summary>
    /// <remarks>
    /// <code>
    /// "* * * * *" -- NextUtc("2026-01-01T00:00:00Z") --> "2026-01-01T00:01:00Z"
    /// "0 0 * * *" -- NextUtc("2026-01-01T00:00:00Z") --> "2026-01-02T00:00:00Z"
    /// "30 2 * * *" -- NextUtc("2026-12-31T23:59:59Z") --> "2027-01-01T02:30:00Z"
    /// "0 0 29 2 *" -- NextUtc("2026-03-01T00:00:00Z") --> "2028-02-29T00:00:00Z"
    /// "0 12 * * 1" -- NextUtc("2026-12-20T12:00:00Z") --> "2026-12-21T12:00:00Z"
    /// "*/15 * * * *" -- NextUtc("2026-01-01T00:07:00Z") --> "2026-01-01T00:15:00Z"
    /// "0 0 1 1 *" -- NextUtc("2026-06-15T08:30:00Z") --> "2027-01-01T00:00:00Z"
    /// "60 * * * *" -- NextUtc("2026-01-01T00:00:00Z") --> throws CronFormatException
    /// </code>
    /// </remarks>
    public static string NextUtc(string expression, string startIso)
    {
        var start = DateTime.ParseExact(startIso, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        var next = CronExpression.Parse(expression).GetNextOccurrence(start, inclusive: false);
        return next?.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
            ?? throw new InvalidOperationException("No future occurrence.");
    }
}
