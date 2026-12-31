using System.Text.Json;
using Planet.Consuntivazione.Secrets;

namespace Planet.Consuntivazione.Collectors.Atg;

/// <summary>Where ATG keeps its data, read from <c>secrets/atg.json</c>.</summary>
/// <param name="DataFolder">The folder containing <c>oh.xml</c> and one numbered folder per hierarchy.</param>
public sealed record AtgSettings(string DataFolder)
{
    private const string FileName = "atg.json";

    /// <summary>Loads <c>{ "path": "C:\\...\\ore\\name" }</c>.</summary>
    public static AtgSettings Load()
    {
        var path = SecretsFolder.LocateFile(FileName);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var folder = doc.RootElement.TryGetProperty("path", out var value) ? value.GetString() : null;
        if (string.IsNullOrWhiteSpace(folder))
            throw new InvalidDataException($"{path}: missing \"path\".");
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"ATG data folder not found: {folder}");
        return new AtgSettings(folder);
    }
}
