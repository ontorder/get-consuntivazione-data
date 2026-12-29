namespace Planet.Consuntivazione.Activities;

/// <summary>
/// One thing that happened, from any source. Every collector emits this shape
/// so the records can be merged into a single timeline.
/// </summary>
/// <param name="Source">Collector name, e.g. "atg", "github", "outlook".</param>
/// <param name="Start">When it happened, or when it began for records with a duration.</param>
/// <param name="End">End time for records with a duration (ATG, Kimai, meetings); null for point events.</param>
/// <param name="Category">Source-specific grouping: ATG category id, repository name, Kimai project.</param>
/// <param name="Title">Short human-readable description.</param>
/// <param name="Url">Link back to the item, when the source has one.</param>
public sealed record ActivityRecord(
    string Source,
    DateTimeOffset Start,
    DateTimeOffset? End,
    string? Category,
    string Title,
    string? Url = null)
{
    public TimeSpan? Duration => End - Start;
}
