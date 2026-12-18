// The vocabulary NodaTime's claims use from outside a claim's own member. NodaTime's namespaces are imported, so its
// types are named bare (LocalDate(2010, 6, 19), LocalDatePattern.Iso, Era.Common, Resolvers.StrictResolver), with
// NodaTime.Testing's fixed test zone and clock. The BCL types the claims call (CultureInfo.InvariantCulture,
// DateTimeKind.Utc, StringBuilder) are registered one by one, as are the Ok and Fail tags a parse's outcome is claimed with.
using System.Globalization;
using NodaTime.Testing.TimeZones;
using NodaTime.Text;
using Proofmark.Testing;

[assembly: ProofmarkNamespace("NodaTime")]
[assembly: ProofmarkNamespace("NodaTime.Text")]
[assembly: ProofmarkNamespace("NodaTime.Calendars")]
[assembly: ProofmarkNamespace("NodaTime.TimeZones")]
[assembly: ProofmarkNamespace("NodaTime.Testing")]
[assembly: ProofmarkNamespace("NodaTime.Testing.TimeZones")]
[assembly: ProofmarkFunctions(
    typeof(CultureInfo), typeof(JulianCalendar), typeof(TimeSpan), typeof(DateTime), typeof(DateTimeKind), typeof(DateTimeOffset),
    typeof(System.Text.StringBuilder), typeof(NodaTime.Claims.ParseResultTags), typeof(NodaTime.Claims.TestZones))]

namespace NodaTime.Claims
{
    /// <summary>A parse's outcome as a claim writes it: <c>Ok(LocalDate(1976, 7, 3))</c> or <c>Fail("message")</c>.</summary>
    public static class ParseResultTags
    {
        /// <summary>The successful parse of <paramref name="value"/>.</summary>
        public static ParseResult<T> Ok<T>(T value) => ParseResult<T>.ForValue(value);

        /// <summary>A failed parse with <paramref name="message"/>.</summary>
        public static ParseFailure Fail(string message) => new(message);

        /// <summary>
        /// A ParseResult compares as ("Ok", its value) or a <see cref="ParseFailure"/> with its exception's message: it has
        /// no value equality of its own.
        /// </summary>
        [ProofmarkProjection]
        public static object CompareAs<T>(ParseResult<T> result) =>
            result.Success ? ("Ok", result.Value) : new ParseFailure(ParseFailure.Reason(result.Exception.Message));
    }

    /// <summary>
    /// ZonedDateTimePatternTest's three test zones and the fake provider built from them, as setup: shared instances, so a
    /// zone a claim parses is the zone its expected value names (a zone compares by reference).
    /// </summary>
    public static class TestZones
    {
        /// <summary>Transition at 1am local time, forward an hour; ID "ab".</summary>
        public static SingleTransitionDateTimeZone Zone1 { get; } =
            new(Instant.FromUtc(2010, 1, 1, 0, 0), Offset.FromHours(1), Offset.FromHours(2), "ab");

        /// <summary>Transition at 2am local time, back an hour; ID "abc".</summary>
        public static SingleTransitionDateTimeZone Zone2 { get; } =
            new(Instant.FromUtc(2010, 1, 1, 0, 0), Offset.FromHours(2), Offset.FromHours(1), "abc");

        /// <summary>As <see cref="Zone1"/>, with ID "abcd".</summary>
        public static SingleTransitionDateTimeZone Zone3 { get; } =
            new(Instant.FromUtc(2010, 1, 1, 0, 0), Offset.FromHours(1), Offset.FromHours(2), "abcd");

        /// <summary>The test's TestProvider: the three zones, and no other.</summary>
        public static IDateTimeZoneProvider Provider { get; } =
            new FakeDateTimeZoneSource.Builder { Zone1, Zone2, Zone3 }.Build().ToProvider();
    }

    /// <summary>
    /// A failed parse. Its message is NodaTime's reason, without the " Value being parsed: ..." it appends, which the
    /// NodaTime tests leave out too: they check the message starts with the reason.
    /// </summary>
    public sealed record ParseFailure(string Message)
    {
        private const string ValueSuffix = " Value being parsed: ";

        /// <summary>The reason in a NodaTime parse message: the text before " Value being parsed: ".</summary>
        public static string Reason(string message)
        {
            var at = message.IndexOf(ValueSuffix, StringComparison.Ordinal);
            return at < 0 ? message : message[..at];
        }

        /// <inheritdoc />
        public override string ToString() => $"Fail(\"{Message}\")";
    }
}
