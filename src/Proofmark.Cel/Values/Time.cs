#if !NET
using System.Globalization;
#endif
using System.Text;

namespace Proofmark.Values;

/// <summary>
/// A point in time, <c>google.protobuf.Timestamp</c> in CEL: whole seconds since 1970-01-01T00:00:00Z and the
/// nanoseconds past them, from 0001-01-01T00:00:00Z to 9999-12-31T23:59:59.999999999Z.
/// </summary>
public sealed class TimestampValue : Value
{
    internal TimestampValue(decimal nanos) => Total = nanos;

    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.Timestamp;

    /// <summary>The whole seconds since the Unix epoch, rounded down.</summary>
    public long Seconds => (long)decimal.Floor(Total / Time.Billion);

    /// <summary>The nanoseconds past <see cref="Seconds"/>, from 0 to 999,999,999.</summary>
    public int Nanos => (int)(Total - (Seconds * Time.Billion));

    /// <summary>The nanoseconds since the Unix epoch, exactly.</summary>
    internal decimal Total { get; }

    /// <inheritdoc/>
    public override bool Equals(Value? other) => other is TimestampValue t && t.Total == Total;

    /// <inheritdoc/>
    public override int GetHashCode() => Total.GetHashCode();

    internal override void Write(StringBuilder text) => text.Append("timestamp(\"").Append(Time.Format(this)).Append("\")");
}

/// <summary>
/// A span of time, <c>google.protobuf.Duration</c> in CEL: whole seconds and the nanoseconds past them, both of the
/// same sign, up to 315,576,000,000 seconds (ten thousand years) either way.
/// </summary>
public sealed class DurationValue : Value
{
    internal DurationValue(decimal nanos) => Total = nanos;

    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.Duration;

    /// <summary>The whole seconds, rounded toward zero.</summary>
    public long Seconds => (long)decimal.Truncate(Total / Time.Billion);

    /// <summary>The nanoseconds past <see cref="Seconds"/>, with its sign: from -999,999,999 to 999,999,999.</summary>
    public int Nanos => (int)(Total - (Seconds * Time.Billion));

    /// <summary>The nanoseconds, exactly.</summary>
    internal decimal Total { get; }

    /// <inheritdoc/>
    public override bool Equals(Value? other) => other is DurationValue d && d.Total == Total;

    /// <inheritdoc/>
    public override int GetHashCode() => Total.GetHashCode();

    internal override void Write(StringBuilder text) => text.Append("duration(\"").Append(Time.Format(this)).Append("\")");
}

/// <summary>
/// Timestamps and durations as CEL reads, writes and splits them, computed by hand over exact nanoseconds: no
/// <see cref="DateTime"/> arithmetic (a timestamp shifted by a zone can leave its range) and nothing that throws.
/// </summary>
internal static class Time
{
    // Properties, not decimal constants: a decimal constant is a field set by a static constructor nothing runs.
    public static decimal Billion => 1_000_000_000m;

    // 0001-01-01T00:00:00Z and 9999-12-31T23:59:59.999999999Z, in nanoseconds since the epoch.
    private static decimal Earliest => -62_135_596_800m * Billion;
    private static decimal Latest => (253_402_300_799m * Billion) + 999_999_999m;

    // 315,576,000,000 seconds and 999,999,999 nanoseconds: ten thousand years.
    private static decimal Longest => (315_576_000_000m * Billion) + 999_999_999m;

    public static Value Timestamp(decimal nanos)
        => nanos >= Earliest && nanos <= Latest ? new TimestampValue(nanos) : Errors.TimeRange("timestamp");

    public static Value Duration(decimal nanos)
        => Math.Abs(nanos) <= Longest ? new DurationValue(nanos) : Errors.TimeRange("duration");

    /// <summary>An RFC 3339 timestamp, <c>2009-02-13T23:31:30.5Z</c> or <c>…+01:00</c>, in nanoseconds; <c>null</c> when it isn't one.</summary>
    public static decimal? ParseTimestamp(string text)
    {
        var at = 0;
        if (Digits(text, ref at, 4) is not { } year || !Take(text, ref at, '-') || Digits(text, ref at, 2) is not { } month
            || !Take(text, ref at, '-') || Digits(text, ref at, 2) is not { } day || !(Take(text, ref at, 'T') || Take(text, ref at, 't'))
            || Digits(text, ref at, 2) is not { } hour || !Take(text, ref at, ':') || Digits(text, ref at, 2) is not { } minute
            || !Take(text, ref at, ':') || Digits(text, ref at, 2) is not { } second)
        {
            return null;
        }

        var fraction = 0m;
        if (Take(text, ref at, '.'))
        {
            var start = at;
            var scale = Billion;
            while (at < text.Length && text[at] is >= '0' and <= '9')
            {
                // Digits past the ninth are below a nanosecond: read, and dropped.
                if (at - start < 9)
                {
                    scale /= 10;
                    fraction += (text[at] - '0') * scale;
                }

                at++;
            }

            if (at == start)
            {
                return null;
            }
        }

        var offset = 0L;
        if (!(Take(text, ref at, 'Z') || Take(text, ref at, 'z')))
        {
            if (at >= text.Length || text[at] is not ('+' or '-') || Offset(text.Substring(at)) is not { } zone)
            {
                return null;
            }

            offset = zone;
            at = text.Length;
        }

        if (at != text.Length || month is < 1 or > 12 || day < 1 || day > DaysIn(year, month) || hour > 23 || minute > 59 || second > 59)
        {
            return null;
        }

        var seconds = (DaysFromCivil(year, month, day) * 86_400L) + (hour * 3_600L) + (minute * 60L) + second - offset;
        return (seconds * Billion) + fraction;
    }

    /// <summary>
    /// A duration as Go and CEL write one: an optional sign, then numbers each with a unit (<c>h m s ms us µs ns</c>),
    /// such as <c>1h30m</c>, <c>-1.5s</c> or <c>315576000000s999999999ns</c>; in nanoseconds, or <c>null</c>.
    /// </summary>
    public static decimal? ParseDuration(string text)
    {
        var at = 0;
        var negative = Take(text, ref at, '-');
        _ = negative || Take(text, ref at, '+');
        if (at == text.Length)
        {
            return null;
        }

        if (text.Substring(at) == "0")
        {
            return 0m;
        }

        var total = 0m;
        while (at < text.Length)
        {
            // A whole part stops growing past the longest duration in nanoseconds, and fraction digits past the 18th are
            // read but not counted: either way the number is decided, and the decimal can't overflow.
            var whole = 0m;
            var start = at;
            while (at < text.Length && text[at] is >= '0' and <= '9')
            {
                whole = whole > Longest ? whole : (whole * 10) + (text[at] - '0');
                at++;
            }

            var digits = at - start;
            var fraction = 0m;
            var scale = 1m;
            if (Take(text, ref at, '.'))
            {
                var fractionStart = at;
                while (at < text.Length && text[at] is >= '0' and <= '9')
                {
                    if (at - fractionStart < 18)
                    {
                        scale /= 10;
                        fraction += (text[at] - '0') * scale;
                    }

                    at++;
                }

                digits += at - fractionStart;
            }

            if (digits == 0)
            {
                return null;
            }

            var unitStart = at;
            while (at < text.Length && text[at] is not ((>= '0' and <= '9') or '.'))
            {
                at++;
            }

            decimal? unit = text.Substring(unitStart, at - unitStart) switch
            {
                "h" => 3_600m * Billion,
                "m" => 60m * Billion,
                "s" => Billion,
                "ms" => 1_000_000m,
                "us" or "µs" or "μs" => 1_000m,
                "ns" => 1m,
                _ => null,
            };
            if (unit is not { } nanos)
            {
                return null;
            }

            var amount = whole + fraction;
            total += amount > Longest / nanos ? Longest + 1 : decimal.Truncate(amount * nanos);
            if (total > Longest)
            {
                // Already out of range; stopping here keeps the sum from overflowing.
                break;
            }
        }

        return negative ? -total : total;
    }

#if NET
    /// <summary><c>2009-02-13T23:31:30Z</c>, with as many fraction digits as it needs, up to nine.</summary>
    public static string Format(TimestampValue timestamp)
    {
        var seconds = timestamp.Seconds;
        var days = FloorDiv(seconds, 86_400);
        var (year, month, day) = CivilFromDays(days);
        var time = seconds - (days * 86_400);
        Span<char> text = stackalloc char[64];
        var at = 0;
        at = WriteDigits(text, at, year, 4);
        text[at++] = '-';
        at = WriteDigits(text, at, month, 2);
        text[at++] = '-';
        at = WriteDigits(text, at, day, 2);
        text[at++] = 'T';
        at = WriteDigits(text, at, time / 3_600, 2);
        text[at++] = ':';
        at = WriteDigits(text, at, time / 60 % 60, 2);
        text[at++] = ':';
        at = WriteDigits(text, at, time % 60, 2);
        at = WriteFraction(text, at, timestamp.Nanos);
        text[at++] = 'Z';
        return new string(text[..at]);
    }

    /// <summary><c>1000000s</c>, <c>-1.5s</c>: seconds with as many fraction digits as they need, up to nine.</summary>
    public static string Format(DurationValue duration)
    {
        Span<char> text = stackalloc char[64];
        var at = 0;
        if (duration.Total < 0)
        {
            text[at++] = '-';
        }
        at = WriteNumber(text, at, Math.Abs(duration.Seconds));
        at = WriteFraction(text, at, Math.Abs(duration.Nanos));
        text[at++] = 's';
        return new string(text[..at]);
    }

    private static int WriteDigits(Span<char> text, int at, long value, int width)
    {
        for (var i = at + width - 1; i >= at; i--)
        {
            text[i] = (char)('0' + (int)(value % 10));
            value /= 10;
        }
        return at + width;
    }

    private static int WriteNumber(Span<char> text, int at, long value)
    {
        var start = at;
        do
        {
            text[at++] = (char)('0' + (int)(value % 10));
            value /= 10;
        }
        while (value > 0);
        for (int left = start, right = at - 1; left < right; left++, right--)
        {
            (text[left], text[right]) = (text[right], text[left]);
        }
        return at;
    }

    private static int WriteFraction(Span<char> text, int at, int nanos)
    {
        if (nanos == 0)
        {
            return at;
        }
        text[at++] = '.';
        var divisor = 100_000_000;
        while (divisor > 0)
        {
            text[at++] = (char)('0' + ((nanos / divisor) % 10));
            divisor /= 10;
        }
        while (text[at - 1] == '0')
        {
            at--;
        }
        return at;
    }
#else
    /// <summary><c>2009-02-13T23:31:30Z</c>, with as many fraction digits as it needs, up to nine.</summary>
    public static string Format(TimestampValue timestamp)
    {
        var seconds = timestamp.Seconds;
        var (year, month, day) = CivilFromDays(FloorDiv(seconds, 86_400));
        var time = seconds - (FloorDiv(seconds, 86_400) * 86_400);
        var text = new StringBuilder()
            .Append(year.ToString("0000", CultureInfo.InvariantCulture)).Append('-')
            .Append(month.ToString("00", CultureInfo.InvariantCulture)).Append('-')
            .Append(day.ToString("00", CultureInfo.InvariantCulture)).Append('T')
            .Append((time / 3_600).ToString("00", CultureInfo.InvariantCulture)).Append(':')
            .Append((time / 60 % 60).ToString("00", CultureInfo.InvariantCulture)).Append(':')
            .Append((time % 60).ToString("00", CultureInfo.InvariantCulture));
        return Fraction(text, timestamp.Nanos).Append('Z').ToString();
    }

    /// <summary><c>1000000s</c>, <c>-1.5s</c>: seconds with as many fraction digits as they need, up to nine.</summary>
    public static string Format(DurationValue duration)
    {
        var text = new StringBuilder(duration.Total < 0 ? "-" : string.Empty)
            .Append(Math.Abs(duration.Seconds).ToString(CultureInfo.InvariantCulture));
        return Fraction(text, Math.Abs(duration.Nanos)).Append('s').ToString();
    }

    private static StringBuilder Fraction(StringBuilder text, int nanos)
        => nanos == 0 ? text : text.Append('.').Append(nanos.ToString("000000000", CultureInfo.InvariantCulture).TrimEnd('0'));
#endif

    /// <summary>
    /// The offset in seconds of a time zone at an instant: <c>UTC</c>, a fixed offset (<c>+11:00</c>, <c>-02:30</c>,
    /// <c>02:00</c>), or an IANA name the host knows (<c>Australia/Sydney</c>); <c>null</c> when it is none of these.
    /// </summary>
    public static long? ZoneOffset(string zone, long seconds)
    {
        if (zone == "UTC")
        {
            return 0;
        }

        if (Offset(zone) is { } fixedOffset)
        {
            return fixedOffset;
        }

        // A name is letters, digits and _ + - in parts between slashes: never a path out of the zone database.
        if (zone.Length is 0 or > 64 || zone.Split('/').Any(static part => part.Length == 0 || part.Any(static c => !(c is '_' or '-' or '+' || char.IsLetterOrDigit(c)))))
        {
            return null;
        }

        try
        {
            var info = TimeZoneInfo.FindSystemTimeZoneById(zone);
            var instant = new DateTime(Math.Max(DateTime.MinValue.Ticks, Math.Min(DateTime.MaxValue.Ticks, 621_355_968_000_000_000L + (seconds * 10_000_000L))), DateTimeKind.Utc);
            return (long)info.GetUtcOffset(instant).TotalSeconds;
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or System.Security.SecurityException)
        {
            // Not in the host's zone database, its entry is unreadable, or it is a folder of zones, such as America.
            return null;
        }
    }

    /// <summary>The calendar fields of a moment shifted by an offset: year, month (1–12), day (1–31), day of week (0 is Sunday), day of year (0-based), and seconds into the day.</summary>
    public static (long Year, long Month, long Day, long Weekday, long YearDay, long Clock) Fields(long seconds)
    {
        var days = FloorDiv(seconds, 86_400);
        var (year, month, day) = CivilFromDays(days);
        return (year, month, day, FloorMod(days + 4, 7), days - DaysFromCivil(year, 1, 1), seconds - (days * 86_400));
    }

    /// <summary>A fixed offset, <c>±HH:MM</c> or <c>HH:MM</c>, in seconds east of UTC; <c>null</c> when it isn't one.</summary>
    private static long? Offset(string text)
    {
        var at = 0;
        var sign = Take(text, ref at, '-') ? -1 : 1;
        _ = sign < 0 || Take(text, ref at, '+');
        return Digits(text, ref at, 2) is { } hours && Take(text, ref at, ':') && Digits(text, ref at, 2) is { } minutes && at == text.Length && hours < 24 && minutes < 60
            ? sign * ((hours * 3_600L) + (minutes * 60L))
            : null;
    }

    private static int? Digits(string text, ref int at, int count)
    {
        if (at + count > text.Length)
        {
            return null;
        }

        var value = 0;
        for (var i = 0; i < count; i++)
        {
            if (text[at + i] is not (>= '0' and <= '9'))
            {
                return null;
            }

            value = (value * 10) + (text[at + i] - '0');
        }

        at += count;
        return value;
    }

    private static bool Take(string text, ref int at, char c)
    {
        if (at < text.Length && text[at] == c)
        {
            at++;
            return true;
        }

        return false;
    }

    private static int DaysIn(int year, int month)
        => month == 2 ? (year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) ? 29 : 28) : month is 4 or 6 or 9 or 11 ? 30 : 31;

    private static long FloorDiv(long a, long b) => (a / b) - ((a % b) < 0 ? 1 : 0);

    private static long FloorMod(long a, long b) => a - (FloorDiv(a, b) * b);

    // Howard Hinnant's days-from-civil and civil-from-days, over the proleptic Gregorian calendar.
    private static long DaysFromCivil(long year, long month, long day)
    {
        year -= month <= 2 ? 1 : 0;
        var era = FloorDiv(year, 400);
        var yearOfEra = year - (era * 400);
        var dayOfYear = ((153 * (month + (month > 2 ? -3 : 9))) + 2) / 5 + day - 1;
        var dayOfEra = (yearOfEra * 365) + (yearOfEra / 4) - (yearOfEra / 100) + dayOfYear;
        return (era * 146_097) + dayOfEra - 719_468;
    }

    private static (long Year, long Month, long Day) CivilFromDays(long days)
    {
        days += 719_468;
        var era = FloorDiv(days, 146_097);
        var dayOfEra = days - (era * 146_097);
        var yearOfEra = (dayOfEra - (dayOfEra / 1_460) + (dayOfEra / 36_524) - (dayOfEra / 146_096)) / 365;
        var dayOfYear = dayOfEra - ((365 * yearOfEra) + (yearOfEra / 4) - (yearOfEra / 100));
        var monthIndex = ((5 * dayOfYear) + 2) / 153;
        var day = dayOfYear - (((153 * monthIndex) + 2) / 5) + 1;
        var month = monthIndex + (monthIndex < 10 ? 3 : -9);
        return (yearOfEra + (era * 400) + (month <= 2 ? 1 : 0), month, day);
    }
}
