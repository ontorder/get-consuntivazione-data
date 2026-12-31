using System.Globalization;
using System.Text.Json;
using Planet.Consuntivazione.Activities;
using Planet.Consuntivazione.Collectors;
using Planet.Consuntivazione.Collectors.Atg;
using Planet.Consuntivazione.Collectors.Kimai;
using Planet.Consuntivazione.Collectors.Microsoft365;
using Planet.Consuntivazione.Hours;

// Usage: Consuntivazione.Cli [--from yyyy-MM-dd] [--to yyyy-MM-dd] [--only name,name] [--hours]
// --only limits the run to the named collectors, e.g. --only atg,kimai
// --hours prints a per-day table of ATG work time against Kimai instead of the records
// --check-graph tests each Microsoft Graph permission with one minimal read, then exits
// Defaults to the current week, Monday 00:00 local time up to now.
// Writes one JSON record per line to stdout, ordered by start time.

// Collectors get registered here as they are written.
ICollector[] collectors = [new AtgCollector(), new KimaiCollector(), new OutlookCalendarCollector()];

var now = DateTimeOffset.Now;
var daysSinceMonday = ((int)now.DayOfWeek + 6) % 7;
var from = new DateTimeOffset(now.Date.AddDays(-daysSinceMonday), now.Offset);
var to = now;
var hoursTable = false;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--from" when i + 1 < args.Length:
            from = ParseDay(args[++i]);
            break;

        case "--to" when i + 1 < args.Length:
            // --to is inclusive of the named day.
            to = ParseDay(args[++i]).AddDays(1);
            break;

        case "--only" when i + 1 < args.Length:
            var names = args[++i].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var unknown = names.Except(collectors.Select(c => c.Name)).ToArray();
            if (unknown.Length > 0)
            {
                Console.Error.WriteLine($"Unknown collector(s): {string.Join(", ", unknown)}. Available: {string.Join(", ", collectors.Select(c => c.Name))}");
                return 2;
            }
            collectors = [.. collectors.Where(c => names.Contains(c.Name))];
            break;

        case "--hours":
            hoursTable = true;
            break;

        case "--check-graph":
            Console.Error.WriteLine("Microsoft Graph permission check:");
            return await GraphPermissionCheck.RunAsync(Console.Out) ? 0 : 1;

        default:
            Console.Error.WriteLine($"Unknown or incomplete argument: {args[i]}");
            Console.Error.WriteLine("Usage: Consuntivazione.Cli [--from yyyy-MM-dd] [--to yyyy-MM-dd] [--only name,name] [--hours]");
            return 2;
    }
}

if (to <= from)
{
    Console.Error.WriteLine($"Empty range: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}");
    return 2;
}

Console.Error.WriteLine($"Range {from:yyyy-MM-dd HH:mm} -> {to:yyyy-MM-dd HH:mm}, {collectors.Length} collector(s)");

var records = new List<ActivityRecord>();
var failed = false;
foreach (var collector in collectors)
{
    try
    {
        var count = 0;
        await foreach (var record in collector.CollectAsync(from, to))
        {
            records.Add(record);
            count++;
        }
        Console.Error.WriteLine($"  {collector.Name}: {count} record(s)");
    }
    catch (Exception ex)
    {
        // One source failing (expired token, changed page) must not hide the others.
        failed = true;
        Console.Error.WriteLine($"  {collector.Name}: FAILED - {ex.Message}");
    }
}

if (hoursTable)
{
    HoursTable.Write(Console.Out, records, from, to);
}
else
{
    var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    foreach (var record in records.OrderBy(r => r.Start))
        Console.WriteLine(JsonSerializer.Serialize(record, json));
}

return failed ? 1 : 0;

static DateTimeOffset ParseDay(string text)
{
    var day = DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local);
    return new DateTimeOffset(local);
}
