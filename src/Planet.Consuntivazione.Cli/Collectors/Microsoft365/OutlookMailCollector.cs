using System.Runtime.CompilerServices;
using System.Text.Json;
using Planet.Consuntivazione.Activities;

namespace Planet.Consuntivazione.Collectors.Microsoft365;

/// <summary>
/// Reads the signed-in person's mail, sent and received, from every folder and subfolder
/// except Deleted Items, Junk, Drafts and personal folders. Emits subject, the other party and the folder path;
/// never message bodies.
/// </summary>
public sealed class OutlookMailCollector : ICollector
{
    private const string UtcFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
    private const string SentFolder = "sentitems";
    private static readonly string[] ExcludedFolders = ["deleteditems", "junkemail", "drafts"];

    /// <summary>Folders holding personal mail, excluded by display name wherever they sit, with their subfolders.</summary>
    private static readonly HashSet<string> PersonalFolderNames = new(StringComparer.OrdinalIgnoreCase) { "me" };

    public string Name => "outlook-mail";

    public async IAsyncEnumerable<ActivityRecord> CollectAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var graph = await GraphReader.SignInAsync(["Mail.Read"], cancellationToken);
        var folders = await ReadFoldersAsync(graph, cancellationToken);

        // "me/messages" spans the whole mailbox, trash included, so folders are filtered here.
        // Sent messages carry a receivedDateTime too, so one query covers both directions.
        var url = "me/messages"
            + $"?$filter=receivedDateTime ge {from.UtcDateTime.ToString(UtcFormat)} and receivedDateTime lt {to.UtcDateTime.ToString(UtcFormat)}"
            + "&$select=subject,from,toRecipients,receivedDateTime,parentFolderId,webLink&$top=100";

        await foreach (var message in graph.GetAllAsync(url, cancellationToken))
        {
            // A folder missing from the map is one Graph does not list (hidden/system): skip it.
            if (!folders.TryGetValue(message.GetProperty("parentFolderId").GetString()!, out var folder) || folder.Excluded)
                continue;

            var subject = message.GetProperty("subject").GetString() ?? "";
            var title = folder.Sent
                ? $"to {string.Join(", ", message.GetProperty("toRecipients").EnumerateArray().Select(NameOf))}: {subject}"
                : $"from {(message.TryGetProperty("from", out var sender) ? NameOf(sender) : "?")}: {subject}";

            yield return new ActivityRecord(
                Source: Name,
                Start: message.GetProperty("receivedDateTime").GetDateTimeOffset().ToLocalTime(),
                End: null,
                Category: folder.Path,
                Title: title,
                Url: message.GetProperty("webLink").GetString());
        }
    }

    /// <summary>Every mail folder by id, with its full path and whether it sits under an excluded or the sent folder.</summary>
    private static async Task<Dictionary<string, Folder>> ReadFoldersAsync(GraphReader graph, CancellationToken cancellationToken)
    {
        var excludedIds = new HashSet<string>();
        foreach (var wellKnownName in ExcludedFolders)
            excludedIds.Add((await graph.GetAsync($"me/mailFolders/{wellKnownName}?$select=id", cancellationToken)).GetProperty("id").GetString()!);
        var sentId = (await graph.GetAsync($"me/mailFolders/{SentFolder}?$select=id", cancellationToken)).GetProperty("id").GetString()!;

        var folders = new Dictionary<string, Folder>();

        async Task WalkAsync(string url, string parentPath, bool excluded, bool sent)
        {
            await foreach (var item in graph.GetAllAsync(url + "?$select=id,displayName,childFolderCount&$top=100", cancellationToken))
            {
                var id = item.GetProperty("id").GetString()!;
                var displayName = item.GetProperty("displayName").GetString() ?? "";
                var folder = new Folder(
                    Path: parentPath + displayName,
                    Excluded: excluded || excludedIds.Contains(id) || PersonalFolderNames.Contains(displayName),
                    Sent: sent || id == sentId);
                folders[id] = folder;

                if (item.GetProperty("childFolderCount").GetInt32() > 0)
                    await WalkAsync($"me/mailFolders/{id}/childFolders", folder.Path + "/", folder.Excluded, folder.Sent);
            }
        }

        await WalkAsync("me/mailFolders", "", excluded: false, sent: false);
        return folders;
    }

    // { "emailAddress": { "name": "...", "address": "..." } }
    private static string NameOf(JsonElement recipient)
    {
        var address = recipient.GetProperty("emailAddress");
        var name = address.TryGetProperty("name", out var n) ? n.GetString() : null;
        return !string.IsNullOrWhiteSpace(name) ? name : address.GetProperty("address").GetString() ?? "?";
    }

    private sealed record Folder(string Path, bool Excluded, bool Sent);
}
