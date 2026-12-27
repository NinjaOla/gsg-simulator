namespace WeatherSim;

/// <summary>
/// Where a day is in the planet's year. Climate is described by averages of twelve parts of the year. On Earth, with 365 days, those are the months
/// of the calendar. Any other year is cut into twelve parts of nearly the same length, and its first day is 1 January 2000.
/// </summary>
/// <param name="Index">0 to 11.</param>
/// <param name="Day">Day within the part, from 1.</param>
/// <param name="Days">Days in the part.</param>
public readonly record struct YearPart(int Index, int Day, int Days)
{
    /// <summary>Stands for Earth's calendar, leap years included.</summary>
    public const int Earth = 365;
    public const int Count = 12;
    static readonly DateOnly First = new(2000, 1, 1);

    public static YearPart Of(DateOnly date, int yearDays)
    {
        if (yearDays == Earth) return new(date.Month - 1, date.Day, DateTime.DaysInMonth(date.Year, date.Month));
        int day = DayOf(date, yearDays), part = day * Count / yearDays, from = Start(part);
        return new(part, day - from + 1, Start(part + 1) - from);
        int Start(int p) => (p * yearDays + Count - 1) / Count;
    }

    static int DayOf(DateOnly date, int yearDays) => ((date.DayNumber - First.DayNumber) % yearDays + yearDays) % yearDays;

    /// <summary>Days since the year began, as if it had 365. 1 January = 0 on Earth. The seasons are at the same place in it on every planet.</summary>
    public static double Season(DateTime now, int yearDays)
    {
        if (yearDays == Earth) return (now - new DateTime(now.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalDays;
        return (DayOf(DateOnly.FromDateTime(now), yearDays) + now.TimeOfDay.TotalDays) * 365.25 / yearDays;
    }

    /// <summary>"Jan" on Earth, "1/12" elsewhere.</summary>
    public static string Name(int index, int yearDays) =>
        yearDays == Earth ? System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.AbbreviatedMonthNames[index] : $"{index + 1}/{Count}";
}
