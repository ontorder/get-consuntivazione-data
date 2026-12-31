using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Planet.Consuntivazione.Activities;

namespace Planet.Consuntivazione.Collectors.GitHub;

/// <summary>
/// Reads what happened on the issues, pull requests and discussions that involve me (author,
/// assignee, mention or commenter): opened, comments, reviews, closed, merged. Everybody's events
/// on those items are reported, like received mail; mine say "by me". Titles only, no comment
/// text. Goes through <c>gh</c>, which holds the sign-in. Read-only.
/// </summary>
public sealed class GitHubCollector : ICollector
{
    private const string DeletedAccount = "ghost";

    // Comments and reviews are taken from the newest end, so a very long thread loses old events, not this week's.
    private const string IssuesQuery = """
        query($q: String!, $cursor: String) {
          viewer { login }
          search(query: $q, type: ISSUE, first: 40, after: $cursor) {
            pageInfo { hasNextPage endCursor }
            nodes {
              __typename
              ... on Issue {
                number title url createdAt closedAt author { login } repository { nameWithOwner }
                comments(last: 100) { nodes { author { login } createdAt url } }
              }
              ... on PullRequest {
                number title url createdAt closedAt mergedAt author { login } repository { nameWithOwner }
                comments(last: 100) { nodes { author { login } createdAt url } }
                reviews(last: 50) { nodes { author { login } submittedAt state url } }
              }
            }
          }
        }
        """;

    private const string DiscussionsQuery = """
        query($q: String!, $cursor: String) {
          viewer { login }
          search(query: $q, type: DISCUSSION, first: 20, after: $cursor) {
            pageInfo { hasNextPage endCursor }
            nodes {
              __typename
              ... on Discussion {
                number title url createdAt closedAt author { login } repository { nameWithOwner }
                comments(last: 50) { nodes { author { login } createdAt url
                  replies(last: 30) { nodes { author { login } createdAt url } } } }
              }
            }
          }
        }
        """;

    public string Name => "github";

    public async IAsyncEnumerable<ActivityRecord> CollectAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var settings = GitHubSettings.Load();

        foreach (var owner in settings.Owners)
        {
            // Anything with an event in the range was updated on or after its first day; the
            // exact range is applied to each event below.
            var search = $"org:{owner} involves:@me updated:>={from.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

            foreach (var query in new[] { IssuesQuery, DiscussionsQuery })
            {
                string? cursor = null;
                do
                {
                    using var page = await RunQueryAsync(query, search, cursor, cancellationToken);
                    var data = page.RootElement.GetProperty("data");
                    var me = data.GetProperty("viewer").GetProperty("login").GetString()!;
                    var result = data.GetProperty("search");

                    foreach (var item in result.GetProperty("nodes").EnumerateArray())
                        foreach (var record in EventsOf(item, me))
                            if (record.Start >= from && record.Start < to)
                                yield return record;

                    var pageInfo = result.GetProperty("pageInfo");
                    cursor = pageInfo.GetProperty("hasNextPage").GetBoolean() ? pageInfo.GetProperty("endCursor").GetString() : null;
                }
                while (cursor is not null);
            }
        }
    }

    private IEnumerable<ActivityRecord> EventsOf(JsonElement item, string me)
    {
        if (!item.TryGetProperty("number", out var number))
            yield break; // a result type the query does not describe

        var kind = item.GetProperty("__typename").GetString() switch
        {
            "PullRequest" => "pr",
            "Discussion" => "discussion",
            _ => "issue",
        };
        var what = $"{kind} #{number.GetInt32()}";
        var title = item.GetProperty("title").GetString();
        var repository = item.GetProperty("repository").GetProperty("nameWithOwner").GetString();
        var url = item.GetProperty("url").GetString();

        ActivityRecord Event(JsonElement at, string text, string? eventUrl) => new(
            Source: Name,
            Start: at.GetDateTimeOffset().ToLocalTime(),
            End: null,
            Category: repository,
            Title: $"{text}: {title}",
            Url: eventUrl);

        yield return Event(item.GetProperty("createdAt"), $"{what} opened by {Who(item, me)}", url);

        var merged = item.TryGetProperty("mergedAt", out var mergedAt) && mergedAt.ValueKind == JsonValueKind.String;
        if (merged)
            yield return Event(mergedAt, $"{what} merged", url);
        else if (item.TryGetProperty("closedAt", out var closedAt) && closedAt.ValueKind == JsonValueKind.String)
            yield return Event(closedAt, $"{what} closed", url);

        foreach (var comment in item.GetProperty("comments").GetProperty("nodes").EnumerateArray())
        {
            yield return Event(comment.GetProperty("createdAt"), $"comment by {Who(comment, me)} on {what}", comment.GetProperty("url").GetString());

            if (comment.TryGetProperty("replies", out var replies))
                foreach (var reply in replies.GetProperty("nodes").EnumerateArray())
                    yield return Event(reply.GetProperty("createdAt"), $"reply by {Who(reply, me)} on {what}", reply.GetProperty("url").GetString());
        }

        if (item.TryGetProperty("reviews", out var reviews))
            foreach (var review in reviews.GetProperty("nodes").EnumerateArray())
                if (review.GetProperty("submittedAt").ValueKind == JsonValueKind.String)
                    yield return Event(
                        review.GetProperty("submittedAt"),
                        $"review by {Who(review, me)} ({review.GetProperty("state").GetString()!.ToLowerInvariant().Replace('_', ' ')}) on {what}",
                        review.GetProperty("url").GetString());
    }

    /// <summary>"me" for the signed-in account, otherwise the login; a deleted account has no author.</summary>
    private static string Who(JsonElement node, string me)
    {
        var login = node.GetProperty("author") is { ValueKind: JsonValueKind.Object } author
            ? author.GetProperty("login").GetString()!
            : DeletedAccount;
        return string.Equals(login, me, StringComparison.OrdinalIgnoreCase) ? "me" : login;
    }

    private static async Task<JsonDocument> RunQueryAsync(string query, string search, string? cursor, CancellationToken cancellationToken)
    {
        List<string> arguments = ["api", "graphql", "-f", $"query={query}", "-f", $"q={search}"];
        if (cursor is not null)
            arguments.AddRange(["-f", $"cursor={cursor}"]);

        var output = await ExternalProgram.RunAsync("gh", workingDirectory: null, arguments, allowFailure: false, cancellationToken);
        return JsonDocument.Parse(output);
    }
}
