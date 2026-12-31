using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Planet.Consuntivazione.Activities;

namespace Planet.Consuntivazione.Collectors.Atg;

/// <summary>
/// Reads ATG's interval files directly. Read-only.
/// <para>
/// <c>oh.xml</c> defines terms (<c>gerarchie/termine</c>) and hierarchies (<c>istanze/gerarchia</c>,
/// an ordered list of terms). Each hierarchy id is a folder holding <c>0.xml</c>, <c>1.xml</c>, ...
/// with <c>&lt;record inizio fine&gt;comment&lt;/record&gt;</c>; an empty <c>fine</c> is a running interval.
/// </para>
/// </summary>
public sealed class AtgCollector : ICollector
{
    // Local time without offset. Single-digit parts occur in old data (e.g. "2014-03-7T10:00:00").
    private const string TimestampFormat = "yyyy-M-d'T'H:m:s";

    /// <summary>Separator between terms in a hierarchy name.</summary>
    public const string TermSeparator = " / ";

    public const string SourceName = "atg";

    public string Name => SourceName;

    public async IAsyncEnumerable<ActivityRecord> CollectAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var settings = AtgSettings.Load();
        var hierarchyNames = await ReadHierarchyNamesAsync(Path.Combine(settings.DataFolder, "oh.xml"), cancellationToken);

        foreach (var (hierarchyId, name) in hierarchyNames)
        {
            var folder = Path.Combine(settings.DataFolder, hierarchyId);
            if (!Directory.Exists(folder))
                continue;

            foreach (var file in Directory.EnumerateFiles(folder, "*.xml"))
            {
                // Interval files are named by sequence number; skip anything else.
                if (!int.TryParse(Path.GetFileNameWithoutExtension(file), out _))
                    continue;

                // A file last written before the range cannot hold intervals that start inside it.
                if (File.GetLastWriteTime(file) < from.LocalDateTime)
                    continue;

                await using var stream = File.OpenRead(file);
                var doc = await XDocument.LoadAsync(stream, LoadOptions.None, cancellationToken);

                foreach (var record in doc.Root!.Elements("record"))
                {
                    var start = ParseLocal((string?)record.Attribute("inizio"), file);
                    // Same rule as the other collectors: an interval belongs to the range it starts in.
                    if (start < from || start >= to)
                        continue;

                    var fine = (string?)record.Attribute("fine");
                    yield return new ActivityRecord(
                        Source: Name,
                        Start: start,
                        End: string.IsNullOrEmpty(fine) ? null : ParseLocal(fine, file),
                        Category: name,
                        Title: record.Value.Trim());
                }
            }
        }
    }

    /// <summary>Hierarchy id to display name: its terms in weight order, e.g. "planet / garavot80 / backend".</summary>
    private static async Task<Dictionary<string, string>> ReadHierarchyNamesAsync(string ohPath, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(ohPath);
        var root = (await XDocument.LoadAsync(stream, LoadOptions.None, cancellationToken)).Root!;

        var terms = root.Element("gerarchie")!.Elements("termine")
            .ToDictionary(t => (string)t.Attribute("id")!, t => t.Value.Trim());

        return root.Element("istanze")!.Elements("gerarchia").ToDictionary(
            h => (string)h.Attribute("id")!,
            h => string.Join(TermSeparator, h.Elements("campo")
                .OrderBy(c => (int)c.Attribute("peso")!)
                .Select(c => terms.GetValueOrDefault((string)c.Attribute("id")!, "?"))));
    }

    private static DateTimeOffset ParseLocal(string? text, string file) =>
        DateTime.TryParseExact(text, TimestampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            ? new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local))
            : throw new FormatException($"{file}: unrecognised timestamp \"{text}\".");
}
