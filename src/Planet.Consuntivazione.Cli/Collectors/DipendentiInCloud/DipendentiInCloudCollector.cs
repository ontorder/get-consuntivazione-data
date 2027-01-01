using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Planet.Consuntivazione.Activities;
using Planet.Consuntivazione.Secrets;

namespace Planet.Consuntivazione.Collectors.DipendentiInCloud;

/// <summary>
/// Reads what I entered in Dipendenti in Cloud (overtime, permits, leave) from saved copies of
/// its <c>attendance/justifications</c> response in <c>secrets/dic/</c>. The site has no API for
/// employees, so <see cref="DipendentiInCloudBrowser"/> saves a copy of what the page loads;
/// copies saved by hand from the browser's network panel work too.
/// An entry is a request until the administration confirms it at month end; both count as
/// entered, and the title says which.
/// </summary>
public sealed class DipendentiInCloudCollector : ICollector
{
    public const string SourceName = "dic";
    public const string OvertimeCategory = "overtime";
    public const string PendingMark = "pending";

    private const string FolderName = "dic";
    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss";

    /// <summary>A copy this recent is not fetched again, so repeated runs do not keep opening the window.</summary>
    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(30);

    public string Name => SourceName;

    public async IAsyncEnumerable<ActivityRecord> CollectAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(SecretsFolder.Locate(), FolderName);
        Directory.CreateDirectory(folder);

        // Stale data is the dangerous case (an entry made since looks missing), so the copy is
        // refreshed unless one was saved moments ago. If that fails, older copies still answer.
        var lastSaved = new DirectoryInfo(folder).EnumerateFiles().Select(f => f.LastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
        if (DateTime.UtcNow - lastSaved > FreshFor)
        {
            try
            {
                await DipendentiInCloudBrowser.SaveCurrentEntriesAsync(folder, cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Console.Error.WriteLine($"  {Name}: could not refresh from the site, using saved copies ({e.Message.Split('\n')[0]})");
            }
        }

        // Saved copies overlap (one per week, each covering the visible month), so an entry is
        // taken from the newest file that has it: that one carries its current state.
        var entries = new Dictionary<long, ActivityRecord>();
        DateTime? newest = null;
        var files = 0;

        foreach (var file in new DirectoryInfo(folder).EnumerateFiles().OrderBy(f => f.LastWriteTimeUtc))
        {
            var text = await File.ReadAllTextAsync(file.FullName, cancellationToken);
            if (!TryParse(text, out var document))
                continue;

            using (document)
            {
                if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                    || !data.TryGetProperty("justifications", out var justifications))
                    continue; // another saved response, e.g. timetables

                files++;
                newest = file.LastWriteTime;

                var inFile = new Dictionary<long, ActivityRecord>();
                foreach (var item in justifications.EnumerateArray())
                    if (RecordOf(item) is { } record)
                        inFile[item.GetProperty("id").GetInt64()] = record;

                // A newer copy is the whole truth for the days it covers: an entry deleted or
                // replaced on the site is simply absent from it, so older copies must not bring
                // it back. The covered days come from the saved request address, or failing
                // that from the entries themselves.
                if ((CoveredDays(text) ?? SpanOf(inFile.Values)) is var (first, last))
                    foreach (var stale in entries.Where(e => DayOf(e.Value) >= first && DayOf(e.Value) <= last).Select(e => e.Key).ToList())
                        entries.Remove(stale);

                foreach (var (id, record) in inFile)
                    entries[id] = record;
            }
        }

        if (files == 0)
            throw new InvalidDataException($"secrets/{FolderName} holds no saved justifications response.");

        // The data is only as fresh as the last save; an entry made after it looks missing.
        Console.Error.WriteLine($"  {Name}: {files} saved response(s), newest from {newest:yyyy-MM-dd HH:mm}");

        foreach (var record in entries.Values.Where(r => r.Start >= from && r.Start < to).OrderBy(r => r.Start))
            yield return record;
    }

    /// <summary>A file saved from the browser's network panel may start with a line holding the request address.</summary>
    private static bool TryParse(string text, out JsonDocument document)
    {
        var start = text.IndexOf('{');
        if (start >= 0)
        {
            try
            {
                document = JsonDocument.Parse(text.AsMemory(start));
                return true;
            }
            catch (JsonException)
            {
            }
        }
        document = null!;
        return false;
    }

    private static DateOnly DayOf(ActivityRecord record) => DateOnly.FromDateTime(record.Start.LocalDateTime);

    /// <summary>The days named by <c>date_from</c> and <c>date_to</c> in the request address on the file's first line, if it has one.</summary>
    private static (DateOnly First, DateOnly Last)? CoveredDays(string text)
    {
        var address = text[..Math.Max(0, text.IndexOf('{'))];
        var match = Regex.Match(address, @"date_from=(\d{4}-\d{2}-\d{2}).*date_to=(\d{4}-\d{2}-\d{2})");
        return match.Success
            ? (DateOnly.ParseExact(match.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture),
               DateOnly.ParseExact(match.Groups[2].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture))
            : null;
    }

    private static (DateOnly First, DateOnly Last)? SpanOf(IReadOnlyCollection<ActivityRecord> records) =>
        records.Count == 0 ? null : (records.Min(DayOf), records.Max(DayOf));

    private ActivityRecord? RecordOf(JsonElement item)
    {
        // A request not yet confirmed has its times in the pending fields and none in the others.
        var pending = Text(item, "time_start") is null;
        var start = Text(item, pending ? "pending_time_start" : "time_start");
        var end = Text(item, pending ? "pending_time_end" : "time_end");
        if (start is null || end is null)
            return null;

        return new ActivityRecord(
            Source: Name,
            Start: Local(start),
            End: Local(end),
            Category: $"{Text(item, "category")} / {Text(item, "name")}",
            Title: pending ? $"{PendingMark} ({Text(item, "status")})" : Text(item, "status") ?? "",
            Url: null);
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static DateTimeOffset Local(string timestamp)
    {
        var local = DateTime.ParseExact(timestamp, TimestampFormat, CultureInfo.InvariantCulture);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }
}
