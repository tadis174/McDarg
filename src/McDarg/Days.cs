using System.Globalization;
using System.Text.RegularExpressions;

namespace McDarg;

/// <summary>
/// Days as a person means them, from midnight to midnight in a time zone, and the times in UTC
/// under which the files keep them: the beginning of a day from which something holds, and the end
/// of a day by which something has to be done, which is the beginning of the next one.
/// </summary>
internal static class Days
{
    /// <summary>The time zone by its name in the IANA database, or null for a name that is none there.</summary>
    public static TimeZoneInfo? Zone(string name) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(name, out var zone) && zone.HasIanaId ? zone : null;

    /// <summary>The IANA name of the machine's time zone, which Windows names otherwise; UTC where it has none.</summary>
    public static string OfMachine()
    {
        // The zone may have changed since the start, such as on a journey.
        TimeZoneInfo.ClearCachedData();
        var local = TimeZoneInfo.Local;
        return local.HasIanaId ? local.Id
            : TimeZoneInfo.TryConvertWindowsIdToIanaId(local.Id, out string? name) ? name
            : "UTC";
    }

    /// <summary>
    /// The time in UTC at which the day begins in the zone. Where the zone skips midnight, as some
    /// do when the clocks change, the day begins at the first time it has, and where midnight comes
    /// twice, at the first of the two.
    /// </summary>
    public static DateTime Begin(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // A zone that moved across the date line skipped a whole day.
        for (int minute = 0; zone.IsInvalidTime(local) && minute < 2 * 24 * 60; minute++)
            local = local.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
    }

    /// <summary>The time in UTC at which the day ends in the zone.</summary>
    public static DateTime End(DateOnly day, TimeZoneInfo zone) => Begin(day.AddDays(1), zone);

    /// <summary>The day in the zone in which the time falls.</summary>
    public static DateOnly Of(DateTime time, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(time, zone));

    /// <summary>The day that ends at the time.</summary>
    public static DateOnly EndingAt(DateTime time, TimeZoneInfo zone) => Of(time.AddMilliseconds(-1), zone);

    /// <summary>A day as the tools take it, such as 2027-02-01, or null for any other text.</summary>
    public static DateOnly? Parse(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year is > 1 and < 9000 ? day : null;

    public static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The beginning of a day as an answer names it: 2027-01-31T23:00Z (2027-02-01 in Europe/Berlin).</summary>
    public static string Beginning(DateTime time, TimeZoneInfo zone) => $"{Clock.Minute(time)} ({Text(Of(time, zone))} in {zone.Id})";

    /// <summary>The end of a day as an answer names it: 2027-07-31T22:00Z (the end of 2027-07-31 in Europe/Berlin).</summary>
    public static string Ending(DateTime time, TimeZoneInfo zone) => $"{Clock.Minute(time)} (the end of {Text(EndingAt(time, zone))} in {zone.Id})";

    /// <summary>The day that lies <paramref name="count"/> units after the day; where the month it reaches is shorter, its last day.</summary>
    public static DateOnly Shift(DateOnly day, int count, string unit) => unit switch
    {
        "day" => day.AddDays(count),
        "week" => day.AddDays(7 * count),
        "month" => day.AddMonths(count),
        "quarter" => day.AddMonths(3 * count),
        _ => day.AddYears(count),
    };
}

/// <summary>
/// The names of a calendar rhythm's periods: a year such as 2026, a quarter such as 2026-Q4, a
/// month such as 2026-12 or a week such as 2026-W53. Each has a place among all periods of its
/// unit, by which one is counted on from another.
/// </summary>
internal static partial class Periods
{
    [GeneratedRegex(@"^(?<year>[0-9]{4})(-(?<part>Q?|W?)(?<number>[0-9]{1,2}))?\z")]
    private static partial Regex Form();

    /// <summary>The place of the period that the name gives among those of the unit, or null where it names none of them.</summary>
    public static int? PlaceOf(string name, string unit)
    {
        var match = Form().Match(name);
        if (!match.Success || !int.TryParse(match.Groups["year"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int year) || year is < 2 or >= 9000)
            return null;
        if (!match.Groups["number"].Success)
            return unit == "year" ? year : null;
        string part = match.Groups["part"].Value, digits = match.Groups["number"].Value;
        int number = int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        return (unit, part) switch
        {
            ("quarter", "Q") when digits.Length == 1 && number is >= 1 and <= 4 => year * 4 + number - 1,
            ("month", "") when digits.Length == 2 && number is >= 1 and <= 12 => year * 12 + number - 1,
            ("week", "W") when digits.Length == 2 && number >= 1 && number <= ISOWeek.GetWeeksInYear(year) =>
                DateOnly.FromDateTime(ISOWeek.ToDateTime(year, number, DayOfWeek.Monday)).DayNumber / 7,
            _ => null,
        };
    }

    /// <summary>The name of the period at the place.</summary>
    public static string NameOf(int place, string unit)
    {
        switch (unit)
        {
            case "year": return place.ToString("0000", CultureInfo.InvariantCulture);
            case "quarter": return string.Create(CultureInfo.InvariantCulture, $"{place / 4:0000}-Q{place % 4 + 1}");
            case "month": return string.Create(CultureInfo.InvariantCulture, $"{place / 12:0000}-{place % 12 + 1:00}");
            default:
                // Day 0 of the count of days is a Monday, so that a week's place is its Monday's number in weeks.
                var monday = DateOnly.FromDayNumber(place * 7).ToDateTime(TimeOnly.MinValue);
                return string.Create(CultureInfo.InvariantCulture, $"{ISOWeek.GetYear(monday):0000}-W{ISOWeek.GetWeekOfYear(monday):00}");
        }
    }

    /// <summary>How the names of the unit's periods are written, for a refusal.</summary>
    public static string FormOf(string unit) => unit switch
    {
        "year" => "by its year, such as 2027",
        "quarter" => "by its year and quarter, such as 2027-Q1",
        "month" => "by its year and month, such as 2027-01",
        _ => "by its year and week, such as 2027-W05",
    };
}
