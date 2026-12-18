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
    typeof(NodaTime.Text.UnparsableValueException))]
