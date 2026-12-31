namespace Planet.Consuntivazione.Weeks;

/// <summary>Italian national public holidays. Local patron-saint days are not included.</summary>
public static class ItalianHolidays
{
    private static readonly (int Month, int Day)[] FixedDates =
    [
        (1, 1),   // Capodanno
        (1, 6),   // Epifania
        (4, 25),  // Liberazione
        (5, 1),   // Lavoro
        (6, 2),   // Repubblica
        (8, 15),  // Ferragosto
        (10, 4),  // San Francesco (national holiday again from 2026)
        (11, 1),  // Ognissanti
        (12, 8),  // Immacolata
        (12, 25), // Natale
        (12, 26), // Santo Stefano
    ];

    public static bool IsHoliday(DateOnly day) =>
        FixedDates.Contains((day.Month, day.Day))
        && (day is not { Month: 10, Day: 4 } || day.Year >= 2026)
        || day == EasterSunday(day.Year).AddDays(1); // Lunedì dell'Angelo

    public static bool IsWorkingDay(DateOnly day) =>
        day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !IsHoliday(day);

    /// <summary>Gregorian Easter (anonymous / Meeus-Jones-Butcher algorithm).</summary>
    public static DateOnly EasterSunday(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100;
        int d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4;
        int l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(year, month, day);
    }
}
