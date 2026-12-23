namespace Proofmark.Values;

public static partial class ValueOperations
{
    /// <summary>
    /// A part of a timestamp, in UTC or in a time zone, or of a duration, by CEL's accessor name: <c>getFullYear</c>,
    /// <c>getMonth</c> (0–11), <c>getDate</c> (1–31), <c>getDayOfMonth</c> (0–30), <c>getDayOfWeek</c> (0 is Sunday),
    /// <c>getDayOfYear</c> (0–365), <c>getHours</c>, <c>getMinutes</c>, <c>getSeconds</c> and <c>getMilliseconds</c>. On a
    /// duration the hours, minutes and seconds are its whole length in that unit, and the milliseconds the part below a second.
    /// </summary>
    /// <param name="accessor">The accessor's name.</param>
    /// <param name="operand">The timestamp or duration.</param>
    /// <param name="zone">The time zone for a timestamp: <c>UTC</c>, an offset such as <c>+11:00</c>, or an IANA name; <c>null</c> for UTC.</param>
    /// <returns><c>timestamp('2009-02-13T23:31:30Z').getHours('+01:00') ──▶ 0</c>, <c>duration('3730s').getMinutes() ──▶ 62</c>.</returns>
    internal static Value TimePart(string accessor, Value operand, Value? zone)
    {
        if (Failed(operand, zone ?? operand) is { } failed)
        {
            return failed;
        }

        switch (operand, zone)
        {
            case (DurationValue d, null):
                return accessor switch
                {
                    "getHours" => Value.Of(d.Seconds / 3_600),
                    "getMinutes" => Value.Of(d.Seconds / 60),
                    "getSeconds" => Value.Of(d.Seconds),
                    "getMilliseconds" => Value.Of((long)(d.Nanos / 1_000_000)),
                    _ => Errors.Needs($"{accessor}()", "a timestamp", operand),
                };
            case (TimestampValue t, null or StringValue):
                var name = zone is StringValue s ? s.Text : "UTC";
                if (Time.ZoneOffset(name, t.Seconds) is not { } offset)
                {
                    return Errors.Zone(name);
                }

                var (year, month, day, weekday, yearDay, clock) = Time.Fields(t.Seconds + offset);
                return Value.Of(accessor switch
                {
                    "getFullYear" => year,
                    "getMonth" => month - 1,
                    "getDate" => day,
                    "getDayOfMonth" => day - 1,
                    "getDayOfWeek" => weekday,
                    "getDayOfYear" => yearDay,
                    "getHours" => clock / 3_600,
                    "getMinutes" => clock / 60 % 60,
                    "getSeconds" => clock % 60,
                    _ => t.Nanos / 1_000_000,
                });
            default:
                return Errors.Needs($"{accessor}()", zone is null ? "a timestamp or a duration" : "a timestamp and a time zone string", zone is null or StringValue ? operand : zone);
        }
    }
}
