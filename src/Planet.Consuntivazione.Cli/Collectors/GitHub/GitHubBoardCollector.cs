using System.Runtime.CompilerServices;
using System.Text.Json;
using Planet.Consuntivazione.Activities;

namespace Planet.Consuntivazione.Collectors.GitHub;

/// <summary>
/// Reads the project boards of each owner: cards added, cards moved to another column, drafts
/// edited or turned into issues. GitHub keeps only the time of a card's last move, so an earlier
/// move in the same range is not seen. Also lists my cards that are being worked on today
/// (columns named in the settings), as records at the start of the range. Every board of the owner is read, so a new year's board
/// needs no setting. Titles only. Goes through <c>gh</c> (scope <c>read:project</c>). Read-only.
/// </summary>
public sealed class GitHubBoardCollector : ICollector
{
    private const string ColumnField = "Status";

    // Two changes made by one action (a card added straight into a column) carry times a moment apart.
    private static readonly TimeSpan SameAction = TimeSpan.FromMinutes(1);

    private const string BoardsQuery = """
        query($owner: String!) {
          organization(login: $owner) {
            projectsV2(first: 50, orderBy: { field: UPDATED_AT, direction: DESC }) {
              nodes { number title url updatedAt }
            }
          }
        }
        """;

    private const string CardsQuery = """
        query($owner: String!, $number: Int!, $cursor: String) {
          viewer { login }
          organization(login: $owner) {
            projectV2(number: $number) {
              items(first: 100, after: $cursor) {
                pageInfo { hasNextPage endCursor }
                nodes {
                  createdAt updatedAt creator { login }
                  column: fieldValueByName(name: "Status") {
                    ... on ProjectV2ItemFieldSingleSelectValue { name updatedAt creator { login } }
                  }
                  content {
                    __typename
                    ... on Issue { number title url createdAt assignees(first: 20) { nodes { login } } }
                    ... on PullRequest { number title url createdAt assignees(first: 20) { nodes { login } } }
                    ... on DraftIssue { title assignees(first: 20) { nodes { login } } }
                  }
                }
              }
            }
          }
        }
        """;

    public string Name => "github-boards";

    public async IAsyncEnumerable<ActivityRecord> CollectAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var settings = GitHubSettings.Load();

        foreach (var owner in settings.Owners)
        {
            using var boards = await RunQueryAsync(BoardsQuery, owner, number: null, cursor: null, cancellationToken);

            foreach (var board in boards.RootElement.GetProperty("data").GetProperty("organization").GetProperty("projectsV2").GetProperty("nodes").EnumerateArray())
            {
                // A board's own time follows its newest card, so an older board has nothing in the
                // range; it is still read when its cards in progress are wanted.
                if (settings.BoardColumnsInProgress.Count == 0 && board.GetProperty("updatedAt").GetDateTimeOffset() < from)
                    continue;

                string? cursor = null;
                do
                {
                    using var page = await RunQueryAsync(CardsQuery, owner, board.GetProperty("number").GetInt32(), cursor, cancellationToken);
                    var data = page.RootElement.GetProperty("data");
                    var me = data.GetProperty("viewer").GetProperty("login").GetString()!;
                    var cards = data.GetProperty("organization").GetProperty("projectV2").GetProperty("items");

                    foreach (var card in cards.GetProperty("nodes").EnumerateArray())
                    {
                        foreach (var record in EventsOf(card, board, me))
                            if (record.Start >= from && record.Start < to)
                                yield return record;

                        if (InProgress(card, board, me, settings.BoardColumnsInProgress, from) is { } standing)
                            yield return standing;
                    }

                    var pageInfo = cards.GetProperty("pageInfo");
                    cursor = pageInfo.GetProperty("hasNextPage").GetBoolean() ? pageInfo.GetProperty("endCursor").GetString() : null;
                }
                while (cursor is not null);
            }
        }
    }

    private IEnumerable<ActivityRecord> EventsOf(JsonElement card, JsonElement board, string me)
    {
        // The content is missing when the card points into a repository this sign-in cannot read.
        var content = card.GetProperty("content");
        var readable = content.ValueKind == JsonValueKind.Object && content.TryGetProperty("title", out _);
        var linked = readable && content.TryGetProperty("number", out _);
        var what = !readable ? "card"
            : !linked ? "draft"
            : $"{(content.GetProperty("__typename").GetString() == "PullRequest" ? "pr" : "issue")} #{content.GetProperty("number").GetInt32()}";
        var title = readable ? content.GetProperty("title").GetString() : "(not readable with this sign-in)";
        var url = linked ? content.GetProperty("url").GetString() : board.GetProperty("url").GetString();

        ActivityRecord Event(DateTimeOffset at, string text) => new(
            Source: Name,
            Start: at.ToLocalTime(),
            End: null,
            Category: board.GetProperty("title").GetString(),
            Title: $"{text}: {title}",
            Url: url);

        var added = card.GetProperty("createdAt").GetDateTimeOffset();
        var changed = card.GetProperty("updatedAt").GetDateTimeOffset();
        var column = card.GetProperty("column");
        var columnName = column.ValueKind == JsonValueKind.Object ? column.GetProperty("name").GetString() : null;
        DateTimeOffset? moved = columnName is null ? null : column.GetProperty("updatedAt").GetDateTimeOffset();

        yield return Event(added, $"{what} added by {Who(card, me)}{(columnName is null ? "" : $" (now in {columnName})")}");

        if (moved is { } movedAt && movedAt - added > SameAction)
            yield return Event(movedAt, $"{what} moved to {columnName} by {Who(column, me)}");

        DateTimeOffset? turnedIntoIssue = linked && content.GetProperty("createdAt").GetDateTimeOffset() is var issueCreated && issueCreated - added > SameAction
            ? issueCreated
            : null;
        if (turnedIntoIssue is { } turnedAt)
            yield return Event(turnedAt, $"draft turned into {what}");

        // A linked card also changes whenever its issue does, and the issue events come from the "github" collector.
        var alreadyTold = new[] { added, moved, turnedIntoIssue }.Any(at => at is { } told && (changed - told).Duration() <= SameAction);
        if (!linked && !alreadyTold)
            yield return Event(changed, $"{what} edited{(columnName is null ? "" : $" (in {columnName})")}");
    }

    /// <summary>
    /// A card assigned to me that sits in a "being worked on" column today. It is where things
    /// stand, not something that happened, so it has no time of its own: it is placed at the start
    /// of the range under the category "board / now", and says since when it is in that column.
    /// It describes today even when the range is an older week.
    /// </summary>
    private ActivityRecord? InProgress(JsonElement card, JsonElement board, string me, IReadOnlyList<string> columnsInProgress, DateTimeOffset from)
    {
        var column = card.GetProperty("column");
        var content = card.GetProperty("content");
        if (column.ValueKind != JsonValueKind.Object || content.ValueKind != JsonValueKind.Object || !content.TryGetProperty("title", out var title))
            return null;

        var columnName = column.GetProperty("name").GetString()!;
        if (!columnsInProgress.Contains(columnName, StringComparer.OrdinalIgnoreCase))
            return null;

        var mine = content.GetProperty("assignees").GetProperty("nodes").EnumerateArray()
            .Any(assignee => string.Equals(assignee.GetProperty("login").GetString(), me, StringComparison.OrdinalIgnoreCase));
        if (!mine)
            return null;

        var linked = content.TryGetProperty("number", out var number);
        var what = !linked ? "draft" : $"{(content.GetProperty("__typename").GetString() == "PullRequest" ? "pr" : "issue")} #{number.GetInt32()}";
        var since = column.GetProperty("updatedAt").GetDateTimeOffset().ToLocalTime();

        return new ActivityRecord(
            Source: Name,
            Start: from,
            End: null,
            Category: $"{board.GetProperty("title").GetString()} / now",
            Title: $"{what} in {columnName} since {since:yyyy-MM-dd}: {title.GetString()}",
            Url: linked ? content.GetProperty("url").GetString() : board.GetProperty("url").GetString());
    }

    /// <summary>"me" for the signed-in account, otherwise the login (a board's own automation has one too).</summary>
    private static string Who(JsonElement node, string me)
    {
        var login = node.GetProperty("creator") is { ValueKind: JsonValueKind.Object } creator
            ? creator.GetProperty("login").GetString()!
            : "ghost";
        return string.Equals(login, me, StringComparison.OrdinalIgnoreCase) ? "me" : login;
    }

    private static async Task<JsonDocument> RunQueryAsync(string query, string owner, int? number, string? cursor, CancellationToken cancellationToken)
    {
        List<string> arguments = ["api", "graphql", "-f", $"query={query}", "-f", $"owner={owner}"];
        if (number is { } boardNumber)
            arguments.AddRange(["-F", $"number={boardNumber}"]); // -F sends a number, -f a string
        if (cursor is not null)
            arguments.AddRange(["-f", $"cursor={cursor}"]);

        var output = await ExternalProgram.RunAsync("gh", workingDirectory: null, arguments, allowFailure: false, cancellationToken);
        return JsonDocument.Parse(output);
    }
}
