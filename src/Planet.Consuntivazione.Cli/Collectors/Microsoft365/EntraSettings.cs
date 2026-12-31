using System.Text.Json;
using Planet.Consuntivazione.Secrets;

namespace Planet.Consuntivazione.Collectors.Microsoft365;

/// <summary>Identifies the Entra app registration, read from <c>secrets/entra.json</c>. Neither value is secret.</summary>
public sealed record EntraSettings(string ClientId, string TenantId)
{
    private const string FileName = "entra.json";

    /// <summary>Loads <c>{ "clientId": "...", "tenantId": "..." }</c>; other fields in the file are ignored.</summary>
    public static EntraSettings Load()
    {
        var path = SecretsFolder.LocateFile(FileName);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return new EntraSettings(ReadString(doc, "clientId", path), ReadString(doc, "tenantId", path));
    }

    private static string ReadString(JsonDocument doc, string name, string path) =>
        doc.RootElement.TryGetProperty(name, out var value) && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new InvalidDataException($"{path}: missing \"{name}\".");
}
