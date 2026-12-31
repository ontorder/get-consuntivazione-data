using System.Net.Http.Headers;
using System.Text.Json;

namespace Planet.Consuntivazione.Collectors.Microsoft365;

/// <summary>
/// Makes one minimal read per delegated permission the collectors rely on and reports
/// which ones Graph accepts. Prints status only, never the data returned.
/// </summary>
public static class GraphPermissionCheck
{
    private const string GraphBase = "https://graph.microsoft.com/v1.0/";

    private static readonly string[] Permissions =
    [
        "User.Read", "Mail.Read", "Calendars.Read", "Files.Read.All", "Sites.Read.All", "Chat.Read",
        "Team.ReadBasic.All", "Channel.ReadBasic.All", "ChannelMessage.Read.All", "Tasks.Read",
    ];

    /// <returns>True when every probe succeeded.</returns>
    public static async Task<bool> RunAsync(TextWriter output, CancellationToken cancellationToken = default)
    {
        var (token, granted) = await GraphSignIn.GetGrantedPermissionsAsync(cancellationToken);
        var missing = Permissions.Where(p => !granted.Contains(p)).ToArray();
        output.WriteLine($"  granted: {string.Join(", ", Permissions.Where(granted.Contains))}");
        output.WriteLine($"  missing: {(missing.Length == 0 ? "none" : string.Join(", ", missing))}");

        using var http = new HttpClient { BaseAddress = new Uri(GraphBase) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var allOk = missing.Length == 0;
        async Task<JsonDocument?> Probe(string permission, string what, string url)
        {
            using var response = await http.GetAsync(url, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                output.WriteLine($"  ok      {permission,-24} {what}");
                return JsonDocument.Parse(body);
            }

            allOk = false;
            output.WriteLine($"  {(int)response.StatusCode,-7} {permission,-24} {what}: {ErrorCodeOf(body)}");
            return null;
        }

        var day = DateTime.UtcNow.Date.ToString("yyyy-MM-dd");
        (await Probe("User.Read", "own profile", "me?$select=id"))?.Dispose();
        (await Probe("Mail.Read", "own mail", "me/messages?$top=1&$select=id"))?.Dispose();
        (await Probe("Calendars.Read", "own calendar", $"me/calendarView?startDateTime={day}T00:00:00Z&endDateTime={day}T23:59:59Z&$top=1&$select=id"))?.Dispose();
        (await Probe("Files.Read.All", "own drive", "me/drive?$select=id"))?.Dispose();
        (await Probe("Sites.Read.All", "root SharePoint site", "sites/root?$select=id"))?.Dispose();
        (await Probe("Chat.Read", "own chats", "me/chats?$top=1"))?.Dispose();
        (await Probe("Tasks.Read", "own Planner tasks", "me/planner/tasks?$top=1"))?.Dispose();

        // Channel reads need a team and a channel to point at, so they chain.
        using var teams = await Probe("Team.ReadBasic.All", "joined teams", "me/joinedTeams?$select=id");
        var teamId = FirstId(teams);
        if (teamId is null)
        {
            output.WriteLine("  skipped Channel.ReadBasic.All, ChannelMessage.Read.All: no team to test against");
            return allOk;
        }

        using var channels = await Probe("Channel.ReadBasic.All", "channels of first team", $"teams/{teamId}/channels?$select=id");
        var channelId = FirstId(channels);
        if (channelId is null)
        {
            output.WriteLine("  skipped ChannelMessage.Read.All: no channel to test against");
            return allOk;
        }

        (await Probe("ChannelMessage.Read.All", "messages of first channel", $"teams/{teamId}/channels/{Uri.EscapeDataString(channelId)}/messages?$top=1"))?.Dispose();
        return allOk;
    }

    private static string? FirstId(JsonDocument? list) =>
        list is not null && list.RootElement.GetProperty("value") is { } value && value.GetArrayLength() > 0
            ? value[0].GetProperty("id").GetString()
            : null;

    private static string ErrorCodeOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.GetProperty("error").GetProperty("code").GetString() ?? "unknown";
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return "unreadable error body";
        }
    }
}
