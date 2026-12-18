# NodaTime: claims about a package we don't own

This member is part of Proofmark's regression suite and serves as a showcase. Its claims are about
[NodaTime](https://nodatime.org), which Proofmark neither owns nor changes. They live in `.claims` files, one per NodaTime
type, and run against the published package:

- `NodaTime` 3.3.7, whose embedded TZDB is 2026f;
- `NodaTime.Testing` 3.3.7, which supplies the fixed test zone and clock that some claims build.

Nothing here is proposed to the NodaTime project.

## Where the claims come from

The claims are a line-for-line translation of 336 tests from NodaTime's own NUnit suite, `NodaTime.Test` at `a0daa7b`.
Whole files were taken in file order and every test was attempted.

- **301 tests became claims:** 843 claim lines and 111 definition lines, on 162 members.
- **Each `# test` line** in a `.claims` file names the NUnit test the claims under it come from.
- **107 tests are not fully covered.** 35 have no claim and 72 have only some of their asserts as claims. They are
  listed in [untranslated.txt](untranslated.txt) with the reason for each. The main reasons:
  - exception-message text;
  - cultures built in test code;
  - flags, casts and explicit-interface calls the notation has no form for;
  - XML serialization;
  - internal API.
- **`throws X` is looser than the NUnit original.** It matches `X` or a subclass, while `Assert.Throws<X>` is exact.

The quoted NUnit tests are NodaTime's, under the Apache License 2.0: see [LICENSE.txt](LICENSE.txt) and
[NOTICE.txt](NOTICE.txt).

## How they run

`NodaTime.Claims.csproj` installs the packed `Proofmark.Testing` and references both packages at exactly 3.3.7. It lists
`claims/*.claims` as `<ProofmarkClaimsFile>` items and sets `<ProofmarkClaimSeverity>warning</ProofmarkClaimSeverity>`. A
claim the engine can't run yet is therefore reported with its code and counted, and the rest still run.

`Registration.cs` registers the types whose static members the claims call. Examples: `CultureInfo.InvariantCulture`,
`LocalDatePattern.CreateWithInvariantCulture`, `DateTimeKind.Utc` and NodaTime.Testing's `SingleTransitionDateTimeZone`.

[scoreboard.txt](scoreboard.txt) counts every claim line, with a table per type. Many claims wait on binder work that is
queued:

- NodaTime type names in scope, such as `LocalDate(2010, 1, 30)` and `Period.FromMonths(1)` (PM0520 today, and PM0533
  for a claim whose definition uses one);
- definitions evaluated once per claim, which zone identity needs;
- exception messages.

The scoreboard climbs as that work lands. A claim that passes and later stops passing fails the suite.

## Side by side

For each NodaTime type: one NUnit test next to the claims that come from it, then a selection of further claims, each
with the test it comes from.

### LocalDate

```csharp
[Test]
public void Addition_TruncatesOnShortMonth()
{
    LocalDate start = new LocalDate(2010, 1, 30);
    Period period = Period.FromMonths(1);
    LocalDate expected = new LocalDate(2010, 2, 28);
    Assert.AreEqual(expected, start + period);
}
```

```text
M:NodaTime.LocalDate.op_Addition(NodaTime.LocalDate,NodaTime.Period)
    LocalDate(2010, 1, 30) + Period.FromMonths(1) --> LocalDate(2010, 2, 28)
```

```csharp
[Test]
[TestCase(9999, 12, 31, 1)]
[TestCase(9999, 12, 1, 1)]
[TestCase(-9998, 1, 1, -1)]
// … six more rows
public void PlusMonths_Overflow(int year, int month, int day, int monthsToAdd)
{
    var start = new LocalDate(year, month, day);
    Assert.Throws<OverflowException>(() => start.PlusMonths(monthsToAdd));
}
```

```text
M:NodaTime.LocalDate.PlusMonths(System.Int32)
    LocalDate(9999, 12, 31) -- PlusMonths(1) --> throws OverflowException
    LocalDate(9999, 12, 1) -- PlusMonths(1) --> throws OverflowException
    LocalDate(-9998, 1, 1) -- PlusMonths(-1) --> throws OverflowException
```

| Claim | From |
|---|---|
| `LocalDate(2010, 6, 19) + (Period.FromMonths(3) + Period.FromDays(10)) --> LocalDate(2010, 9, 29)` | `LocalDateTest.PeriodArithmetic.cs:13` |
| `LocalDate(2010, 3, 30) - Period.FromMonths(1) --> LocalDate(2010, 2, 28)` | `LocalDateTest.PeriodArithmetic.cs:48` |
| `LocalDate.Add(LocalDate(2010, 1, 1), Period.FromHours(1)) --> throws ArgumentException` | `LocalDateTest.PeriodArithmetic.cs:65` |
| `LocalDate(2011, 1, 2) < LocalDate(2011, 1, 3, CalendarSystem.Julian) --> throws ArgumentException` | `LocalDateTest.Comparison.cs:95` |
| `LocalDate(2011, 1, 2) -- CompareTo(LocalDate(2011, 1, 2)) --> 0` | `LocalDateTest.Comparison.cs:107` |
| `LocalDate(2011, 1, 2) -- Equals(null) --> false` | `LocalDateTest.Comparison.cs:53` |
| `LocalDate(2000, 1, 1).Calendar --> CalendarSystem.Iso` | `LocalDateTest.Construction.cs:44` |
| `LocalDate(2010, 2, 30) --> throws ArgumentOutOfRangeException` | `LocalDateTest.Construction.cs:76` |
| `LocalDate(Era.Common, 0, 1, 1) --> throws ArgumentOutOfRangeException` | `LocalDateTest.Construction.cs:95` |
| `LocalDate.FromWeekYearWeekAndDay(2005, 53, IsoDayOfWeek.Sunday) --> throws ArgumentOutOfRangeException` | `LocalDateTest.Construction.cs:131` |

### Period

```csharp
[Test]
public void BetweenLocalDates_AsymmetricForwardAndBackward()
{
    // February 10th 2010
    LocalDate d1 = new LocalDate(2010, 2, 10);
    // March 30th 2010
    LocalDate d2 = new LocalDate(2010, 3, 30);
    // Going forward, we go to March 10th (1 month) then March 30th (20 days)
    Assert.AreEqual(Period.FromMonths(1) + Period.FromDays(20), Period.Between(d1, d2));
    // Going backward, we go to February 28th (-1 month, day is rounded) then February 10th (-18 days)
    Assert.AreEqual(Period.FromMonths(-1) + Period.FromDays(-18), Period.Between(d2, d1));
}
```

```text
M:NodaTime.Period.Between(NodaTime.LocalDate,NodaTime.LocalDate)
    Period.Between(LocalDate(2010, 2, 10), LocalDate(2010, 3, 30)) --> Period.FromMonths(1) + Period.FromDays(20)
    Period.Between(LocalDate(2010, 3, 30), LocalDate(2010, 2, 10)) --> Period.FromMonths(-1) + Period.FromDays(-18)
```

| Claim | From |
|---|---|
| `Period.Between(LocalDateTime(2012, 2, 21, 0, 0), LocalDateTime(2012, 2, 28, 0, 0)) --> Period.FromDays(7)` | `PeriodTest.cs:31` |
| `Period.Between(LocalDate(2013, 3, 31), LocalDate(2013, 4, 30)) --> Period.FromMonths(1)` | `PeriodTest.cs:282` |
| `Period.Between(LocalDate(2016, 5, 16), LocalDate(2019, 3, 13), PeriodUnits.Years) --> Period.FromYears(2)` | `PeriodTest.cs:161` |
| `Period.DaysBetween(LocalDate(2016, 5, 16), LocalDate(2016, 5, 17)) --> 1` | `PeriodTest.cs:194` |
| `Period.Between(LocalTime(1, 2, 3), LocalTime(5, 0, 0), PeriodUnits.Hours) --> Period.FromHours(3)` | `PeriodTest.cs:389` |
| `Period.FromWeeks(2) + Period.FromDays(5) -- Normalize() --> Period.FromDays(19)` | `PeriodTest.cs:719` |
| `Period.NormalizingEqualityComparer.Equals(Period.FromYears(1), null) --> false` | `PeriodTest.cs:918` |
| `Period.Between(YearMonth(2010, 1), YearMonth(2011, 3), PeriodUnits.None) --> throws ArgumentException` | `PeriodTest.cs:1099` |
| `Period.FromNanoseconds(1234567890) -- Nanoseconds --> 1234567890` | `PeriodTest.cs:1162` |

### Duration

```csharp
[Test]
public void Commutation()
{
    Assert.AreEqual(threeMillion * 5, 5 * threeMillion);
    Assert.AreEqual(threeMillion * 5.5, 5.5 * threeMillion);
}
```

```text
M:NodaTime.Duration.op_Multiply(System.Int64,NodaTime.Duration)
    5 * Duration.FromNanoseconds(3000000) --> Duration.FromNanoseconds(3000000) * 5
```

| Claim | From |
|---|---|
| `Duration.FromDays(1) / Duration.FromDays(2) --> 0.5` | `DurationTest.Operators.cs:101` |
| `Duration.FromNanoseconds(3000000) / 0.0 --> throws DivideByZeroException` | `DurationTest.Operators.cs:110` |
| `Duration.FromNanoseconds(3000) * 1000 --> Duration.FromNanoseconds(3000000)` | `DurationTest.Operators.cs:165` |
| `Duration.FromDays(1) * 0.5 --> Duration.FromNanoseconds(NodaConstants.NanosecondsPerDay / 2)` | `DurationTest.Operators.cs:181` |
| `-Duration.FromNanoseconds(5000) --> Duration.FromNanoseconds(-5000)` | `DurationTest.Operators.cs:209` |

### Instant

```csharp
[Test]
public void OperatorMinus_OutOfRange()
{
    Assert.Throws<OverflowException>(() => (Instant.MinValue - Duration.Epsilon).GetHashCode());
}
```

```text
M:NodaTime.Instant.op_Subtraction(NodaTime.Instant,NodaTime.Duration)
    Instant.MinValue - Duration.Epsilon --> throws OverflowException
```

| Claim | From |
|---|---|
| `Instant.FromUnixTimeTicks(5) -- PlusTicks(3) --> Instant.FromUnixTimeTicks(8)` | `InstantTest.Operators.cs:40` |
| `Instant.FromUnixTimeTicks(5) -- PlusNanoseconds(300) --> Instant.FromUnixTimeTicks(8)` | `InstantTest.Operators.cs:47` |
| `NodaConstants.UnixEpoch + Duration.Zero --> NodaConstants.UnixEpoch` | `InstantTest.Operators.cs:54` |
| `Instant.FromUnixTimeSeconds(86400).PlusNanoseconds(100) -- Equals(null) --> false` | `InstantTest.Operators.cs:13` |

### LocalTime

```csharp
[Test]
[TestCase(-1, 0)]
[TestCase(24, 0)]
[TestCase(0, -1)]
[TestCase(0, 60)]
public void InvalidConstructionToMinute(int hour, int minute)
{
    Assert.Throws<ArgumentOutOfRangeException>(() => new LocalTime(hour, minute));
}
```

```text
M:NodaTime.LocalTime.#ctor(System.Int32,System.Int32)
    LocalTime(-1, 0) --> throws ArgumentOutOfRangeException
    LocalTime(24, 0) --> throws ArgumentOutOfRangeException
    LocalTime(0, -1) --> throws ArgumentOutOfRangeException
    LocalTime(0, 60) --> throws ArgumentOutOfRangeException
```

| Claim | From |
|---|---|
| `LocalTime.FromNanosecondsSinceMidnight(0) --> LocalTime.Midnight` | `LocalTimeTest.Construction.cs:106` |
| `LocalTime.FromTicksSinceMidnight(0) --> LocalTime.Midnight` | `LocalTimeTest.Construction.cs:120` |
| `LocalTime.FromHoursSinceMidnight(0) --> LocalTime.Midnight` | `LocalTimeTest.Construction.cs:176` |
| `LocalTime.FromHourMinuteSecondNanosecond(-1, 0, 0, 0) --> throws ArgumentOutOfRangeException` | `LocalTimeTest.Construction.cs:99` |

### Offset

```csharp
[Test]
public void FromHours_Invalid()
{
    Assert.Throws<ArgumentOutOfRangeException>(() => Offset.FromHours(19));
    Assert.Throws<ArgumentOutOfRangeException>(() => Offset.FromHours(-19));
}
```

```text
M:NodaTime.Offset.FromHours(System.Int32)
    Offset.FromHours(19) --> throws ArgumentOutOfRangeException
    Offset.FromHours(-19) --> throws ArgumentOutOfRangeException
```

| Claim | From |
|---|---|
| `Offset.FromHoursAndMinutes(5, 30).Seconds --> 19800` | `OffsetTest.Construction.cs:97` |
| `Offset.FromMilliseconds(-900000).Seconds --> -900` | `OffsetTest.Construction.cs:35` |
| `Offset.Zero -- Milliseconds --> 0` | `OffsetTest.Construction.cs:13` |

### LocalDatePattern

One row of `ParseOnlyData`, which NUnit runs through the inherited `PatternTestBase` tests:

```csharp
// Month parsing should be case-insensitive
new Data(2011, 10, 3) { Pattern = "uuuu MMM dd", Text = "2011 OcT 03" },
```

```text
M:NodaTime.Text.LocalDatePattern.Parse(System.String)
    LocalDatePattern.CreateWithInvariantCulture("uuuu MMM dd").Parse("2011 OcT 03").Value --> LocalDate(2011, 10, 3)
```

| Claim | From |
|---|---|
| `LocalDatePattern.CreateWithInvariantCulture("yy M d") -- Format(LocalDate(1811, 7, 3)) --> "11 7 3"` | `Text/LocalDatePatternTest.cs:132` |
| `LocalDatePattern.CreateWithInvariantCulture("yyyy gg").Parse("2011 NodaEra").Success --> false` | `Text/LocalDatePatternTest.cs:56` |
| `LocalDatePattern.CreateWithInvariantCulture("") --> throws NodaTime.Text.InvalidPatternException` | `Text/LocalDatePatternTest.cs:20` |
| `LocalDatePattern.Iso -- WithTwoDigitYearMax(-1) --> throws ArgumentOutOfRangeException` | `Text/LocalDatePatternTest.cs:304` |

For table-driven tests like these, NUnit's data row is shorter: each row becomes two or three claims that repeat the
pattern.

### ZonedDateTime

```csharp
[Test]
public void Constructor_ArgumentValidation()
{
    Assert.Throws<ArgumentNullException>(() => new ZonedDateTime(Instant.FromUnixTimeTicks(1000), null!));
    Assert.Throws<ArgumentNullException>(() => new ZonedDateTime(Instant.FromUnixTimeTicks(1000), null!, CalendarSystem.Iso));
    Assert.Throws<ArgumentNullException>(() => new ZonedDateTime(Instant.FromUnixTimeTicks(1000), SampleZone, null!));
}
```

```text
M:NodaTime.ZonedDateTime.#ctor(NodaTime.Instant,NodaTime.DateTimeZone)
    ZonedDateTime(Instant.FromUnixTimeTicks(1000), null) --> throws ArgumentNullException
```

| Claim | From |
|---|---|
| `ZonedDateTime() -- LocalDateTime --> LocalDateTime(1, 1, 1, 0, 0)` | `ZonedDateTimeTest.cs:419` |

Most of ZonedDateTime's claims build a zone in a definition and compare zoned values. They wait on definitions being
evaluated once per claim, because a zone compares by reference.
