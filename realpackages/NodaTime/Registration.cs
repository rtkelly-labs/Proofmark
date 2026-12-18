// The vocabulary NodaTime's claims use from outside a claim's own member: the types whose static members they call
// (CultureInfo.InvariantCulture, LocalDatePattern.CreateWithInvariantCulture, DateTimeKind.Utc), the same registration as
// the experiment the claims come from. NodaTime.Testing gives the fixed test zone and clock some claims build.
using System.Globalization;
using NodaTime.Testing;
using NodaTime.Testing.TimeZones;
using NodaTime.Text;
using Proofmark.Testing;

[assembly: ProofmarkFunctions(
    typeof(CultureInfo), typeof(LocalDatePattern), typeof(SingleTransitionDateTimeZone), typeof(FakeClock), typeof(TimeSpan),
    typeof(NodaTime.Calendars.Era), typeof(NodaTime.Calendars.IslamicLeapYearPattern), typeof(NodaTime.Calendars.IslamicEpoch),
    typeof(NodaTime.TimeZones.Resolvers), typeof(DateTime), typeof(DateTimeKind), typeof(DateTimeOffset), typeof(JulianCalendar),
    typeof(System.Text.StringBuilder),
    // NodaTime's own types, named in claims (LocalDate(2010, 6, 19), Period.FromMonths(1), DateTimeZoneProviders.Tzdb[...]).
    typeof(NodaTime.LocalDate), typeof(NodaTime.LocalTime), typeof(NodaTime.LocalDateTime), typeof(NodaTime.YearMonth),
    typeof(NodaTime.Period), typeof(NodaTime.PeriodUnits), typeof(NodaTime.Duration), typeof(NodaTime.Instant), typeof(NodaTime.Offset),
    typeof(NodaTime.CalendarSystem), typeof(NodaTime.DateTimeZone), typeof(NodaTime.DateTimeZoneProviders), typeof(NodaTime.ZonedDateTime),
    typeof(NodaTime.NodaConstants), typeof(NodaTime.IsoDayOfWeek), typeof(NodaTime.Text.InvalidPatternException),
    typeof(NodaTime.Text.UnparsableValueException), typeof(NodaTime.Claims.ParseResultTags),
    // The text patterns and the values only they build.
    typeof(LocalTimePattern), typeof(OffsetPattern), typeof(ZonedDateTimePattern), typeof(YearMonthPattern),
    typeof(LocalDateTimePattern), typeof(OffsetDateTimePattern), typeof(DurationPattern), typeof(AnnualDatePattern),
    typeof(OffsetDatePattern), typeof(OffsetTimePattern), typeof(InstantPattern), typeof(PeriodPattern),
    typeof(NodaTime.AnnualDate), typeof(NodaTime.OffsetDateTime), typeof(NodaTime.OffsetDate), typeof(NodaTime.OffsetTime))]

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
