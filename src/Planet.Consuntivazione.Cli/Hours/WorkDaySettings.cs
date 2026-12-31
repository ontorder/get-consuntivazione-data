using System.Text.Json;
using Planet.Consuntivazione.Secrets;

namespace Planet.Consuntivazione.Hours;

/// <summary>The contractual work day, read from <c>secrets/workday.json</c>; what Dipendenti in Cloud assumes when nothing is entered.</summary>
/// <param name="StandardDay">Length of a standard work day.</param>
/// <param name="OvertimeThreshold">A day this close to the standard has nothing to enter.</param>
public sealed record WorkDaySettings(TimeSpan StandardDay, TimeSpan OvertimeThreshold)
{
    private const string FileName = "workday.json";

    /// <summary>Loads <c>{ "standardHours": 8, "overtimeThresholdMinutes": 10 }</c>.</summary>
    public static WorkDaySettings Load()
    {
        var path = SecretsFolder.LocateFile(FileName);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));

        if (!doc.RootElement.TryGetProperty("standardHours", out var hours) || !hours.TryGetDouble(out var standardHours) || standardHours <= 0)
            throw new InvalidDataException($"{path}: \"standardHours\" is missing or not a positive number.");
        if (!doc.RootElement.TryGetProperty("overtimeThresholdMinutes", out var minutes) || !minutes.TryGetDouble(out var thresholdMinutes) || thresholdMinutes < 0)
            throw new InvalidDataException($"{path}: \"overtimeThresholdMinutes\" is missing or negative.");

        return new WorkDaySettings(TimeSpan.FromHours(standardHours), TimeSpan.FromMinutes(thresholdMinutes));
    }
}
