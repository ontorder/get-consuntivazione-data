using System.Text.Json;
using Planet.Consuntivazione.Secrets;

namespace Planet.Consuntivazione.Collectors.Git;

/// <summary>Where the local clones are and whose commits to collect, read from <c>secrets/git.json</c>.</summary>
/// <param name="Root">Folder whose direct subfolders are git clones.</param>
/// <param name="AuthorEmails">Commit author e-mail addresses that are "me".</param>
public sealed record GitSettings(string Root, IReadOnlyList<string> AuthorEmails)
{
    private const string FileName = "git.json";

    /// <summary>Loads <c>{ "root": "E:\\GIT", "authorEmails": ["me@example.com"] }</c>.</summary>
    public static GitSettings Load()
    {
        var path = SecretsFolder.LocateFile(FileName);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));

        var root = doc.RootElement.TryGetProperty("root", out var r) ? r.GetString() : null;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            throw new InvalidDataException($"{path}: \"root\" is missing or not an existing folder.");

        var emails = doc.RootElement.TryGetProperty("authorEmails", out var e) && e.ValueKind == JsonValueKind.Array
            ? e.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).ToList()
            : [];
        if (emails.Count == 0)
            throw new InvalidDataException($"{path}: \"authorEmails\" must list at least one address.");

        return new GitSettings(root, emails);
    }
}
