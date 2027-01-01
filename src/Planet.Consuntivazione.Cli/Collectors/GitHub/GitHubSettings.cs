using System.Text.Json;
using Planet.Consuntivazione.Secrets;

namespace Planet.Consuntivazione.Collectors.GitHub;

/// <summary>Which GitHub organizations or users to search, read from <c>secrets/github.json</c>. The sign-in itself belongs to <c>gh</c>.</summary>
/// <param name="Owners">Organization or user names whose repositories are searched.</param>
/// <param name="BoardColumnsInProgress">Board column names that mean "being worked on"; each board names its columns its own way. Empty: no card is reported as in progress.</param>
public sealed record GitHubSettings(IReadOnlyList<string> Owners, IReadOnlyList<string> BoardColumnsInProgress)
{
    private const string FileName = "github.json";

    /// <summary>Loads <c>{ "owners": ["Planetsite"], "boardColumnsInProgress": ["In corso"] }</c>.</summary>
    public static GitHubSettings Load()
    {
        var path = SecretsFolder.LocateFile(FileName);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));

        var owners = NamesIn(doc.RootElement, "owners");
        if (owners.Count == 0)
            throw new InvalidDataException($"{path}: \"owners\" must list at least one organization or user.");

        return new GitHubSettings(owners, NamesIn(doc.RootElement, "boardColumnsInProgress"));
    }

    private static List<string> NamesIn(JsonElement root, string property) =>
        root.TryGetProperty(property, out var names) && names.ValueKind == JsonValueKind.Array
            ? names.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).ToList()
            : [];
}
