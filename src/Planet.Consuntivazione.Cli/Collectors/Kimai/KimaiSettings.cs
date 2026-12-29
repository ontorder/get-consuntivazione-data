using System.Text.Json;

namespace Planet.Consuntivazione.Collectors.Kimai;

/// <summary>Kimai API address and token, read from <c>secrets/kimai.json</c>.</summary>
public sealed record KimaiSettings(Uri ApiUrl, string ApiKey)
{
    private const string RelativePath = "secrets/kimai.json";

    /// <summary>
    /// Loads <c>secrets/kimai.json</c> (<c>{ "apikey": "...", "url": "..." }</c>), looking in the
    /// current directory and then each parent, so it works from the repo root or a build output folder.
    /// </summary>
    public static KimaiSettings Load()
    {
        var path = FindUpwards(Directory.GetCurrentDirectory())
            ?? throw new FileNotFoundException($"{RelativePath} not found in the current directory or any parent.");

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var apiKey = ReadString(doc, "apikey", path);
        var url = ReadString(doc, "url", path);

        // The server redirects http to https, which would send the token in clear text first.
        var builder = new UriBuilder(url.TrimEnd('/') + "/");
        if (builder.Scheme == Uri.UriSchemeHttp)
        {
            builder.Scheme = Uri.UriSchemeHttps;
            builder.Port = -1;
        }

        return new KimaiSettings(builder.Uri, apiKey);
    }

    private static string? FindUpwards(string startDirectory)
    {
        for (var dir = new DirectoryInfo(startDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, RelativePath);
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static string ReadString(JsonDocument doc, string name, string path) =>
        doc.RootElement.TryGetProperty(name, out var value) && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new InvalidDataException($"{path}: missing \"{name}\".");
}
