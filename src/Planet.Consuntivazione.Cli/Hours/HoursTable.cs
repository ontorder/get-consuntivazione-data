using System.Globalization;
using Planet.Consuntivazione.Activities;
using Planet.Consuntivazione.Collectors.Atg;
using Planet.Consuntivazione.Collectors.Kimai;

namespace Planet.Consuntivazione.Hours;

/// <summary>Per-day comparison of ATG work time against Kimai, plus the overtime to enter in Dipendenti in Cloud, as a Markdown table.</summary>
public static class HoursTable
{
    /// <summary>
    /// Differences below this are noise and are not shown. ATG records seconds and Kimai whole
    /// minutes per entry, which over a day's entries adds up to one or two minutes
    /// (December 2026: 54-122 s on ordinary days, 5 minutes or more on days with a real deviation).
    /// </summary>
    private static readonly TimeSpan NoiseThreshold = TimeSpan.FromMinutes(3);

    public static void Write(TextWriter output, IReadOnlyCollection<ActivityRecord> records, DateTimeOffset from, DateTimeOffset to)
    {
        var atgWork = records.Where(r => r.Source == AtgCollector.SourceName && AtgWorkRule.IsWork(r.Category)).ToList();
        var kimai = records.Where(r => r.Source == KimaiCollector.SourceName).ToList();

        var workDay = WorkDaySettings.Load();

        output.WriteLine("| Day | ATG work | Kimai | Kimai - ATG | Overtime |");
        output.WriteLine("|---|---:|---:|---:|---:|");

        TimeSpan atgTotal = default, kimaiTotal = default, overtimeTotal = default;
        for (var day = DateOnly.FromDateTime(from.LocalDateTime); day < DateOnly.FromDateTime(to.LocalDateTime.AddTicks(-1)).AddDays(1); day = day.AddDays(1))
        {
            var atg = SumOn(atgWork, day);
            var kim = SumOn(kimai, day);
            if (atg == default && kim == default)
                continue; // nothing recorded anywhere, e.g. weekends

            atgTotal += atg;
            kimaiTotal += kim;

            // Overtime is what Dipendenti in Cloud needs entered: Kimai against the standard day.
            // A day with nothing in Kimai yet (today, usually) has no figure rather than "-8:00".
            var overtime = kim == default ? default : kim - workDay.StandardDay;
            if (overtime.Duration() < workDay.OvertimeThreshold)
                overtime = default;
            overtimeTotal += overtime;

            output.WriteLine($"| {day.ToString("ddd yyyy-MM-dd", CultureInfo.InvariantCulture)} | {Format(atg)} | {Format(kim)} | {FormatDiff(kim - atg)} | {FormatOvertime(overtime)} |");
        }
        output.WriteLine($"| **Total** | {Format(atgTotal)} | {Format(kimaiTotal)} | {FormatDiff(kimaiTotal - atgTotal)} | {FormatOvertime(overtimeTotal)} |");

        var running = atgWork.Concat(kimai).Where(r => r.End is null).ToList();
        if (running.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("Not counted, still running:");
            foreach (var r in running)
                output.WriteLine($"- {r.Source} {r.Start:yyyy-MM-dd HH:mm} {r.Category}");
        }
    }

    private static TimeSpan SumOn(IEnumerable<ActivityRecord> records, DateOnly day) =>
        records.Where(r => DateOnly.FromDateTime(r.Start.LocalDateTime) == day && r.Duration is not null)
            .Aggregate(TimeSpan.Zero, (sum, r) => sum + r.Duration!.Value);

    private static string Format(TimeSpan time) =>
        $"{(int)time.TotalHours}:{time.Minutes:00}";

    /// <summary>Empty when there is nothing to enter; negative when the day is short of the standard, which needs leave or a permit.</summary>
    private static string FormatOvertime(TimeSpan overtime) =>
        overtime == default ? "" : (overtime < TimeSpan.Zero ? "-" : "") + Format(overtime.Duration());

    /// <summary>Empty when the difference is noise, so a non-empty cell is something to look at.</summary>
    private static string FormatDiff(TimeSpan diff) =>
        diff.Duration() < NoiseThreshold ? "" : (diff < TimeSpan.Zero ? "-" : "+") + Format(diff.Duration());
}