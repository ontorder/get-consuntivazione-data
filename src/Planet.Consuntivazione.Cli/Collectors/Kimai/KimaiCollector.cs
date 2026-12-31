using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Planet.Consuntivazione.Activities;

namespace Planet.Consuntivazione.Collectors.Kimai;

/// <summary>Reads the current user's Kimai timesheet entries. Read-only.</summary>
public sealed class KimaiCollector : ICollector
{
    private const int PageSize = 500; // API maximum
    private const string DateTimeLocal = "yyyy-MM-dd'T'HH:mm:ss";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new KimaiDateTimeConverter() },
    };

    public const string SourceName = "kimai";

    public string Name => SourceName;

    public async IAsyncEnumerable<ActivityRecord> CollectAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Settings are loaded here, not in the constructor, so a missing secrets
        // file fails only this collector.
        var settings = KimaiSettings.Load();
        using var http = new HttpClient { BaseAddress = settings.ApiUrl };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);

        // The begin/end filters are interpreted in the Kimai user's own timezone.
        var me = await GetAsync<User>(http, "users/me", cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(me.Body.Timezone);
        var begin = TimeZoneInfo.ConvertTime(from, zone).ToString(DateTimeLocal);
        var end = TimeZoneInfo.ConvertTime(to, zone).ToString(DateTimeLocal);

        var page = 1;
        int totalPages;
        do
        {
            var query = $"timesheets?begin={begin}&end={end}&full=true&orderBy=begin&order=ASC&size={PageSize}&page={page}";
            var response = await GetAsync<Timesheet[]>(http, query, cancellationToken);
            totalPages = response.TotalPages;

            foreach (var entry in response.Body)
            {
                // Kimai's "end" filter is inclusive of entries starting exactly at it; our range is [from, to).
                if (entry.Begin >= to)
                    continue;

                yield return new ActivityRecord(
                    Source: Name,
                    Start: entry.Begin,
                    End: entry.End, // null while the entry is still running
                    Category: CategoryOf(entry),
                    Title: entry.Description ?? "",
                    Url: new Uri(settings.ApiUrl, $"timesheets/{entry.Id}").ToString());
            }
        } while (++page <= totalPages);
    }

    private static string CategoryOf(Timesheet entry) =>
        string.Join(" / ", new[] { entry.Project?.Customer?.Name, entry.Project?.Name, entry.Activity?.Name }
            .Where(part => !string.IsNullOrEmpty(part)));

    private static async Task<(T Body, int TotalPages)> GetAsync<T>(HttpClient http, string relativeUrl, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(relativeUrl, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var hint = (int)response.StatusCode is 401 or 403 ? " (check the API token in secrets/kimai.json)" : "";
            throw new HttpRequestException($"Kimai GET {relativeUrl.Split('?')[0]} returned {(int)response.StatusCode} {response.ReasonPhrase}{hint}");
        }

        var body = await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken)
            ?? throw new InvalidDataException($"Kimai GET {relativeUrl.Split('?')[0]} returned an empty body.");
        var totalPages = response.Headers.TryGetValues("X-Total-Pages", out var values) && int.TryParse(values.FirstOrDefault(), out var n) ? n : 1;
        return (body, totalPages);
    }

    // Only the fields this collector uses; the API returns many more.
    private sealed record User(string Timezone);
    private sealed record Timesheet(int Id, DateTimeOffset Begin, DateTimeOffset? End, string? Description, Project? Project, Named? Activity);
    private sealed record Project(string Name, Named? Customer);
    private sealed record Named(string Name);
}
