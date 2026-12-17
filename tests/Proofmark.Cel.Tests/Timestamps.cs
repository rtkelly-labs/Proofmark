using CsCheck;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;
using Ops = Proofmark.Values.ValueOperations;

namespace Proofmark.Cel.Tests;

/// <summary>
/// Timestamps and durations as CEL has them (<c>google.protobuf.Timestamp</c> and <c>Duration</c>): read from RFC 3339
/// and Go duration strings, written back the same way, compared and added exactly to the nanosecond, split into calendar
/// parts in UTC, a fixed offset or a named zone, and kept to their ranges (years 1 to 9999; ten thousand years either way).
/// </summary>
public sealed class Timestamps
{
    private static readonly IReadOnlyDictionary<string, Value> None = new Dictionary<string, Value>(StringComparer.Ordinal);

    [Theory]
    [InlineData("timestamp('2009-02-13T23:31:30Z')", "timestamp(\"2009-02-13T23:31:30Z\") : google.protobuf.Timestamp")]
    [InlineData("timestamp('2009-02-13t23:31:30.5z')", "timestamp(\"2009-02-13T23:31:30.5Z\") : google.protobuf.Timestamp")]
    [InlineData("timestamp('2009-02-14T00:31:30+01:00')", "timestamp(\"2009-02-13T23:31:30Z\") : google.protobuf.Timestamp")]
    [InlineData("timestamp('2009-02-13T21:01:30.000000001-02:30')", "timestamp(\"2009-02-13T23:31:30.000000001Z\") : google.protobuf.Timestamp")]
    [InlineData("timestamp('2000-02-29T00:00:00Z')", "timestamp(\"2000-02-29T00:00:00Z\") : google.protobuf.Timestamp")]
    [InlineData("timestamp('1969-12-31T23:59:59.999Z')", "timestamp(\"1969-12-31T23:59:59.999Z\") : google.protobuf.Timestamp")]
    [InlineData("timestamp(0)", "timestamp(\"1970-01-01T00:00:00Z\") : google.protobuf.Timestamp")]
    [InlineData("timestamp(timestamp(-1))", "timestamp(\"1969-12-31T23:59:59Z\") : google.protobuf.Timestamp")]
    [InlineData("duration('1h30m')", "duration(\"5400s\") : google.protobuf.Duration")]
    [InlineData("duration('-1.5s')", "duration(\"-1.5s\") : google.protobuf.Duration")]
    [InlineData("duration('+2ms3us4µs5μs6ns')", "duration(\"0.002012006s\") : google.protobuf.Duration")]
    [InlineData("duration('.5m')", "duration(\"30s\") : google.protobuf.Duration")]
    [InlineData("duration('0')", "duration(\"0s\") : google.protobuf.Duration")]
    [InlineData("duration('1.0000000000000000009s')", "duration(\"1s\") : google.protobuf.Duration")]
    [InlineData("timestamp('2009-02-13T23:31:30.1234567899Z')", "timestamp(\"2009-02-13T23:31:30.123456789Z\") : google.protobuf.Timestamp")]
    [InlineData("duration('0000000000000000000000000000000001.5s')", "duration(\"1.5s\") : google.protobuf.Duration")]
    [InlineData("duration('315576000000999999999ns')", "duration(\"315576000000.999999999s\") : google.protobuf.Duration")]
    [InlineData("duration('-0')", "duration(\"0s\") : google.protobuf.Duration")]
    [InlineData("duration(duration('1s'))", "duration(\"1s\") : google.protobuf.Duration")]
    [InlineData("string(duration('-1ns'))", "\"-0.000000001s\" : string")]
    [InlineData("int(timestamp('1969-12-31T23:59:59.5Z'))", "-1 : int")]
    [InlineData("timestamp('2009-02-13T23:31:30Z') - timestamp('2009-02-13T23:31:29.5Z')", "duration(\"0.5s\") : google.protobuf.Duration")]
    [InlineData("timestamp(0) - duration('1h') < timestamp(0)", "true : bool")]
    [InlineData("duration('1m') > duration('59s') && duration('1m') == duration('60s')", "true : bool")]
    [InlineData("type(timestamp(0)) == google.protobuf.Timestamp", "true : bool")]
    [InlineData(".google.protobuf.Duration", "google.protobuf.Duration : type(google.protobuf.Duration)")]
    [InlineData("[timestamp(0)].exists(t, t == timestamp('1970-01-01T00:00:00Z'))", "true : bool")]
    public void Times_read_compare_and_add_exactly(string text, string outcome)
    {
        var parsed = Parser.Parse(text);
        var check = Checker.Check(parsed, Shape.Empty);
        Assert.True(check.Succeeded, string.Join("\n", check.Diagnostics));
        Assert.Equal(outcome, $"{Evaluator.Evaluate(parsed.Expression!, None)} : {check.Type}");
    }

    [Theory]
    [InlineData("getFullYear", "", "2009")]
    [InlineData("getMonth", "", "1")]
    [InlineData("getDate", "", "13")]
    [InlineData("getDayOfMonth", "", "12")]
    [InlineData("getDayOfWeek", "", "5")]
    [InlineData("getDayOfYear", "", "43")]
    [InlineData("getHours", "", "23")]
    [InlineData("getMinutes", "", "31")]
    [InlineData("getSeconds", "", "30")]
    [InlineData("getMilliseconds", "", "123")]
    [InlineData("getHours", "'+01:00'", "0")]
    [InlineData("getDate", "'+01:00'", "14")]
    [InlineData("getMinutes", "'-00:30'", "1")]
    [InlineData("getHours", "'UTC'", "23")]
    [InlineData("getHours", "'Asia/Kathmandu'", "5")]
    public void A_timestamp_splits_into_calendar_parts(string accessor, string zone, string value)
        => Assert.Equal(value, Run($"timestamp('2009-02-13T23:31:30.123456789Z').{accessor}({zone})"));

    [Theory]
    [InlineData("duration('3730.5s').getHours()", "1")]
    [InlineData("duration('3730.5s').getMinutes()", "62")]
    [InlineData("duration('-3730.5s').getSeconds()", "-3730")]
    [InlineData("duration('3730.5s').getMilliseconds()", "500")]
    public void A_duration_gives_its_whole_length_in_a_unit(string text, string value) => Assert.Equal(value, Run(text));

    [Theory]
    [InlineData("timestamp('0001-01-01T00:00:00Z')", "timestamp(\"0001-01-01T00:00:00Z\")")]
    [InlineData("timestamp('9999-12-31T23:59:59.999999999Z').getFullYear('+14:00')", "10000")]
    [InlineData("timestamp('0001-01-01T00:00:00Z').getDayOfWeek('-01:00')", "0")]
    [InlineData("timestamp(-62135596801)", "error(PM0301 the timestamp is out of range; timestamps run from 0001-01-01T00:00:00Z to 9999-12-31T23:59:59.999999999Z)")]
    [InlineData("timestamp('9999-12-31T23:59:59Z') + duration('1s')", "error(PM0301 the timestamp is out of range; timestamps run from 0001-01-01T00:00:00Z to 9999-12-31T23:59:59.999999999Z)")]
    [InlineData("duration('315576000001s')", "error(PM0301 the duration is out of range; durations run to 315576000000.999999999s either way)")]
    [InlineData("duration('99999999999999999999999.0000000000000000001h')", "error(PM0301 the duration is out of range; durations run to 315576000000.999999999s either way)")]
    [InlineData("duration('-200000000000s') - duration('200000000000s')", "error(PM0301 the duration is out of range; durations run to 315576000000.999999999s either way)")]
    public void Times_keep_to_their_ranges(string text, string value) => Assert.Equal(value, Run(text));

    [Theory]
    [InlineData("2009-02-13")]
    [InlineData("2009-02-13T23:31:30")]
    [InlineData("2009-02-13 23:31:30Z")]
    [InlineData("2009/02/13T23:31:30Z")]
    [InlineData("2009-02-13T23-31:30Z")]
    [InlineData("2009-02-13T23:31-30Z")]
    [InlineData("2009-0x-13T23:31:30Z")]
    [InlineData("2009-02-13T23:31:30.Z")]
    [InlineData("2009-02-13T23:31:30+0100")]
    [InlineData("2009-02-13T23:31:30+01:00x")]
    [InlineData("2009-02-13T23:31:30Zx")]
    [InlineData("2009-02-13T23:31:30*01:00")]
    [InlineData("2009-13-13T23:31:30Z")]
    [InlineData("2009-00-13T23:31:30Z")]
    [InlineData("2009-02-00T23:31:30Z")]
    [InlineData("2009-02-29T23:31:30Z")]
    [InlineData("1900-02-29T23:31:30Z")]
    [InlineData("2009-04-31T23:31:30Z")]
    [InlineData("2009-02-13T24:00:00Z")]
    [InlineData("2009-02-13T23:60:00Z")]
    [InlineData("2009-02-13T23:31:60Z")]
    [InlineData("2009-02-13T23:31:30+24:00")]
    [InlineData("2009-02-13T23:31:30+01:60")]
    [InlineData("2009-02-13T23:31:30.5")]
    [InlineData("2009-02-13T23:31:30+01:x0")]
    [InlineData("2009-02-13T23:31:30+0x:00")]
    public void A_timestamp_string_is_RFC_3339(string text)
        => Assert.Equal($"error(PM0307 timestamp(\"{text}\") can't be read as a timestamp)", Run($"timestamp('{text}')"));

    [Theory]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("1")]
    [InlineData("s")]
    [InlineData(".s")]
    [InlineData("1d")]
    [InlineData("1.5")]
    [InlineData("1s1")]
    [InlineData("1..5s")]
    [InlineData("00")]
    public void A_duration_string_is_numbers_with_units(string text)
        => Assert.Equal($"error(PM0307 duration(\"{text}\") can't be read as a duration)", Run($"duration('{text}')"));

    [Theory]
    [InlineData("timestamp(0).getHours('Nowhere/Atlantis')", "error(PM0307 \"Nowhere/Atlantis\" isn't a time zone; write UTC, an offset such as +11:00, or a name such as Australia/Sydney)")]
    [InlineData("timestamp(0).getHours('../etc/passwd')", "error(PM0307 \"../etc/passwd\" isn't a time zone; write UTC, an offset such as +11:00, or a name such as Australia/Sydney)")]
    [InlineData("timestamp(0).getHours('America')", "error(PM0307 \"America\" isn't a time zone; write UTC, an offset such as +11:00, or a name such as Australia/Sydney)")]
    [InlineData("timestamp(0).getHours('a//b')", "error(PM0307 \"a//b\" isn't a time zone; write UTC, an offset such as +11:00, or a name such as Australia/Sydney)")]
    [InlineData("timestamp(0).getHours('')", "error(PM0307 \"\" isn't a time zone; write UTC, an offset such as +11:00, or a name such as Australia/Sydney)")]
    [InlineData("timestamp(0).getHours('Aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa')", "error(PM0307 \"Aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa… isn't a time zone; write UTC, an offset such as +11:00, or a name such as Australia/Sydney)")]
    [InlineData("timestamp(0).getHours(dyn(1))", "error(PM0305 getHours() needs a timestamp and a time zone string, but got an int)")]
    [InlineData("dyn(duration('1s')).getDate()", "error(PM0305 getDate() needs a timestamp, but got a duration)")]
    [InlineData("dyn(duration('1s')).getHours('UTC')", "error(PM0305 getHours() needs a timestamp and a time zone string, but got a duration)")]
    [InlineData("dyn(1).getHours()", "error(PM0305 getHours() needs a timestamp or a duration, but got an int)")]
    [InlineData("timestamp(0).getHours(string(1 / 0))", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("timestamp(0).getHours('UTC', 1)", "error(PM0313 there is no function 'getHours')")]
    [InlineData("getHours(timestamp(0))", "error(PM0313 there is no function 'getHours')")]
    [InlineData("timestamp(dyn(1.5))", "error(PM0305 timestamp() needs a string, an int or a timestamp, but got a double)")]
    [InlineData("duration(dyn(1))", "error(PM0305 duration() needs a string or a duration, but got an int)")]
    [InlineData("timestamp(string(1 / 0))", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("duration(string(1 / 0))", "error(PM0302 1 / 0 divides by zero)")]
    public void Time_operations_fail_as_values(string text, string value) => Assert.Equal(value, Run(text));

    [Theory]
    [InlineData("timestamp(1.5)", "PM0204 timestamp() can't take a double; it takes a string, an int or a timestamp")]
    [InlineData("duration(1)", "PM0204 duration() can't take an int; it takes a string or a duration")]
    [InlineData("duration('1s') - timestamp(0)", "PM0202 '-' can't subtract a timestamp from a duration")]
    [InlineData("timestamp(0) + timestamp(0)", "PM0202 '+' can't add a timestamp and a timestamp")]
    [InlineData("duration('1s').getDate()", "PM0204 getDate() on a duration can't take nothing; it takes nothing or a string")]
    [InlineData("timestamp(0) < duration('1s')", "PM0202 '<' can't compare a timestamp with a duration")]
    public void The_checker_holds_times_to_their_operations(string text, string message)
        => Assert.Equal(message, Checker.Check(Parser.Parse(text), Shape.Empty).Diagnostics.Single().ToString());

    [Fact]
    public void Times_are_values_with_their_own_kinds_and_parts()
    {
        var timestamp = Assert.IsType<TimestampValue>(Value.Timestamp(-1, 500_000_000));
        Assert.Equal((ValueKind.Timestamp, -1L, 500_000_000), (timestamp.Kind, timestamp.Seconds, timestamp.Nanos));
        Assert.Equal(Value.Timestamp(-2, 1_500_000_000), timestamp);
        Assert.Equal(Value.Timestamp(0, -500_000_000).GetHashCode(), timestamp.GetHashCode());
        Assert.False(timestamp.Equals(Value.Duration(-1, 500_000_000)));

        var duration = Assert.IsType<DurationValue>(Value.Duration(-1, -500_000_000));
        Assert.Equal((ValueKind.Duration, -1L, -500_000_000), (duration.Kind, duration.Seconds, duration.Nanos));
        Assert.Equal(Value.Duration(-2, 500_000_000).GetHashCode(), duration.GetHashCode());
        Assert.False(duration.Equals(timestamp));

        Assert.Equal("google.protobuf.Timestamp google.protobuf.Duration", $"{Ops.TypeOf(timestamp)} {Ops.TypeOf(duration)}");
        Assert.Equal((ExprType.Timestamp, ExprType.Duration), (TypeRules.Literal(timestamp), TypeRules.Literal(duration)));
        Assert.Equal((TypeKind.Timestamp, TypeKind.Duration), (ExprType.Timestamp.Kind, ExprType.Duration.Kind));
        Assert.Equal(
            "a timestamp, a duration, a list of timestamps, a list of durations, a timestamp, a duration",
            string.Join(
                ", ",
                ExprType.Timestamp.Describe(),
                ExprType.Duration.Describe(),
                ExprType.ListOf(ExprType.Timestamp).Describe(),
                ExprType.ListOf(ExprType.Duration).Describe(),
                Wording.Describe(ValueKind.Timestamp),
                Wording.Describe(ValueKind.Duration)));
    }

    [Fact]
    public void A_timestamp_reads_back_what_it_writes()
        => Gen.Long[-62_135_596_800L, 253_402_300_799L].Select(Gen.Int[0, 999_999_999]).Sample(static (seconds, nanos) =>
        {
            var timestamp = Value.Timestamp(seconds, nanos);
            var written = Ops.ToText(timestamp);
            return Ops.ToTimestamp(written).Equals(timestamp)
                && (seconds is < -62_135_596_800L + 86_400 or > 253_402_300_799L - 86_400 || Agrees(seconds, timestamp));
        });

    [Fact]
    public void A_duration_reads_back_what_it_writes()
        => Gen.Long[-315_576_000_000L, 315_576_000_000L].Select(Gen.Int[-999_999_999, 999_999_999]).Sample(static (seconds, nanos) =>
        {
            var duration = Value.Duration(seconds, seconds < 0 ? -Math.Abs(nanos) : seconds > 0 ? Math.Abs(nanos) : nanos);
            return Ops.ToDuration(Ops.ToText(duration)).Equals(duration);
        });

    // The calendar parts agree with .NET's own calendar wherever .NET can hold the moment.
    private static bool Agrees(long seconds, Value timestamp)
    {
        var moment = DateTimeOffset.FromUnixTimeSeconds(seconds);
        string Part(string accessor) => Ops.TimePart(accessor, timestamp, null).ToString();
        return Part("getFullYear") == $"{moment.Year}" && Part("getMonth") == $"{moment.Month - 1}" && Part("getDate") == $"{moment.Day}"
            && Part("getDayOfWeek") == $"{(int)moment.DayOfWeek}" && Part("getDayOfYear") == $"{moment.DayOfYear - 1}"
            && Part("getHours") == $"{moment.Hour}" && Part("getMinutes") == $"{moment.Minute}" && Part("getSeconds") == $"{moment.Second}";
    }

    private static string Run(string text) => Evaluator.Evaluate(Parser.Parse(text).Expression!, None).ToString();
}
