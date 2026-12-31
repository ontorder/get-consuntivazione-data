using System.Globalization;
using System.Text.RegularExpressions;

namespace Planet.Consuntivazione.Weeks;

/// <summary>
/// A Monday-to-Sunday week, named <c>yyyy-M##W#</c> after the month in which it finishes.
/// A week finishes on its last working day: Friday, or earlier when Friday is a public holiday.
/// <c>W#</c> counts the weeks finishing in that month, so <c>2026-M12W5</c> is the week of
/// 28 December 2026, which finishes on Thursday 31 because Friday is 1 January.
/// The name depends only on the calendar, not on the day the report is run.
/// </summary>
public readonly partial record struct WorkWeek(DateOnly Monday)
{
    /// <summary>First day after the week (the next Monday), for half-open ranges.</summary>
    public DateOnly End => Monday.AddDays(7);

    /// <summary>Last working day, Monday to Friday. Falls back to Friday if all five are holidays.</summary>
    public DateOnly LastWorkingDay
    {
        get
        {
            for (var offset = 4; offset >= 0; offset--)
            {
                if (ItalianHolidays.IsWorkingDay(Monday.AddDays(offset)))
                    return Monday.AddDays(offset);
            }
            return Monday.AddDays(4);
        }
    }

    public string Label
    {
        get
        {
            var finish = LastWorkingDay;
            var number = 1;
            for (var earlier = Previous; SameMonth(earlier.LastWorkingDay, finish); earlier = earlier.Previous)
                number++;
            return $"{finish.Year}-M{finish.Month:00}W{number}";
        }
    }

    public WorkWeek Previous => new(Monday.AddDays(-7));

    public WorkWeek Next => new(Monday.AddDays(7));

    public static WorkWeek Containing(DateOnly day) =>
        new(day.AddDays(-(((int)day.DayOfWeek + 6) % 7)));

    /// <summary>Parses <c>2026-M12W4</c>, or <c>M12W4</c> for the given default year.</summary>
    public static bool TryParse(string text, int defaultYear, out WorkWeek week)
    {
        week = default;
        var match = LabelPattern().Match(text);
        if (!match.Success)
            return false;

        var year = match.Groups["y"].Success ? int.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture) : defaultYear;
        var month = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
        var number = int.Parse(match.Groups["w"].Value, CultureInfo.InvariantCulture);
        if (month is < 1 or > 12 || number < 1)
            return false;

        // Walk the weeks around the month and take the n-th one finishing in it.
        var target = new DateOnly(year, month, 1);
        var count = 0;
        for (var candidate = Containing(target); candidate.Monday <= target.AddMonths(1); candidate = candidate.Next)
        {
            if (!SameMonth(candidate.LastWorkingDay, target))
                continue;
            if (++count == number)
            {
                week = candidate;
                return true;
            }
        }
        return false; // e.g. W6, or W5 in a month with four weeks
    }

    public override string ToString() => Label;

    private static bool SameMonth(DateOnly a, DateOnly b) => a.Year == b.Year && a.Month == b.Month;

    [GeneratedRegex(@"^(?:(?<y>\d{4})-)?M(?<m>\d{1,2})W(?<w>\d)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LabelPattern();
}
