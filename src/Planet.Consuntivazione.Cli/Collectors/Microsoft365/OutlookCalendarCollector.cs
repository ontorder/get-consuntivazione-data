using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Planet.Consuntivazione.Activities;

namespace Planet.Consuntivazione.Collectors.Microsoft365;

/// <summary>Reads the signed-in person's Outlook calendar. Emits subject and times only, no bodies or attendees.</summary>
public sealed class OutlookCalendarCollector : ICollector
{
    private const string GraphBase = "https://graph.microsoft.com/v1.0/";
    private const string UtcFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    public string Name => "outlook-calendar";

    public async IAsyncEnumerable<ActivityRecord> CollectAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await GraphSignIn.GetAccessTokenAsync(["Calendars.Read"], cancellationToken));

        // calendarView expands recurring meetings into their occurrences; times come back in UTC by default.
        var url = GraphBase + "me/calendarView"
            + $"?startDateTime={from.UtcDateTime.ToString(UtcFormat)}&endDateTime={to.UtcDateTime.ToString(UtcFormat)}"
            + "&$select=subject,start,end,isAllDay,isCancelled,webLink&$top=100";

        while (url is not null)
        {
            using var response = await http.GetAsync(url, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Graph calendarView returned {(int)response.StatusCode}: {ErrorCodeOf(body)}");

            using var doc = JsonDocument.Parse(body);
            foreach (var item in doc.RootElement.GetProperty("value").EnumerateArray())
            {
                if (item.GetProperty("isCancelled").GetBoolean())
                    continue;

                var start = ParseUtc(item.GetProperty("start"));
                // calendarView returns events overlapping the window; keep those starting inside [from, to).
                if (start < from || start >= to)
                    continue;

                yield return new ActivityRecord(
                    Source: Name,
                    Start: start.ToLocalTime(),
                    End: ParseUtc(item.GetProperty("end")).ToLocalTime(),
                    Category: item.GetProperty("isAllDay").GetBoolean() ? "all-day" : null,
                    Title: item.GetProperty("subject").GetString() ?? "",
                    Url: item.GetProperty("webLink").GetString());
            }

            url = doc.RootElement.TryGetProperty("@odata.nextLink", out var next) ? next.GetString() : null;
        }
    }

    // Graph: { "dateTime": "2026-12-14T09:00:00.0000000", "timeZone": "UTC" }
    private static DateTimeOffset ParseUtc(JsonElement dateTimeTimeZone) =>
        DateTimeOffset.Parse(
            dateTimeTimeZone.GetProperty("dateTime").GetString()!,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal);

    private static string ErrorCodeOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var error = doc.RootElement.GetProperty("error");
            return $"{error.GetProperty("code").GetString()} - {error.GetProperty("message").GetString()}";
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return "unreadable error body";
        }
    }
}
