using Planet.Consuntivazione.Activities;

namespace Planet.Consuntivazione.Collectors;

/// <summary>Reads one source and returns what happened in a time range.</summary>
public interface ICollector
{
    /// <summary>Stable lowercase name, also used as <see cref="ActivityRecord.Source"/>.</summary>
    string Name { get; }

    /// <summary>Returns records overlapping [from, to). Order is not guaranteed.</summary>
    IAsyncEnumerable<ActivityRecord> CollectAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default);
}
