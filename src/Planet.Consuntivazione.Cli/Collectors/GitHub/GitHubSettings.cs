using System.Text.Json;
using Planet.Consuntivazione.Secrets;

namespace Planet.Consuntivazione.Collectors.GitHub;

/// <summary>Which GitHub organizations or users to search, read from <c>secrets/github.json</c>. The sign-in itself belongs to <c>gh</c>.</summary>
/// <param name="Owners">Organization or user names whose repositories are searched.</param>
public sealed record GitHubSettings(IReadOnlyList<string> Owners)
{
    private const string FileName = "github.json";

    /// <summary>Loads <c>{ "owners": ["Planetsite"] }</c>.</summary>
    public static GitHubSettings Load()
    {
        var path = SecretsFolder.LocateFile(FileName);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));

        var owners = doc.RootElement.TryGetProperty("owners", out var o) && o.ValueKind == JsonValueKind.Array
            ? o.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).ToList()
            : [];
        if (owners.Count == 0)
            throw new InvalidDataException($"{path}: \"owners\" must list at least one organization or user.");

        return new GitHubSettings(owners);
    }
}
