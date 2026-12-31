using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Planet.Consuntivazione.Collectors.Microsoft365;

/// <summary>Read-only Microsoft Graph requests on behalf of the signed-in person.</summary>
public sealed class GraphReader : IDisposable
{
    private const string GraphBase = "https://graph.microsoft.com/v1.0/";
    private readonly HttpClient _http;

    private GraphReader(HttpClient http) => _http = http;

    /// <param name="permissions">Delegated permissions the caller needs, e.g. "Mail.Read".</param>
    public static async Task<GraphReader> SignInAsync(string[] permissions, CancellationToken cancellationToken = default)
    {
        var http = new HttpClient { BaseAddress = new Uri(GraphBase) };
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await GraphSignIn.GetAccessTokenAsync(permissions, cancellationToken));
        return new GraphReader(http);
    }

    /// <summary>GETs a single object.</summary>
    public async Task<JsonElement> GetAsync(string relativeUrl, CancellationToken cancellationToken = default)
    {
        using var doc = await SendAsync(relativeUrl, cancellationToken);
        return doc.RootElement.Clone();
    }

    /// <summary>GETs a collection, following <c>@odata.nextLink</c> until every page has been read.</summary>
    public async IAsyncEnumerable<JsonElement> GetAllAsync(string relativeUrl, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        for (var url = relativeUrl; url is not null;)
        {
            using var doc = await SendAsync(url, cancellationToken);
            foreach (var item in doc.RootElement.GetProperty("value").EnumerateArray())
                yield return item.Clone();

            url = doc.RootElement.TryGetProperty("@odata.nextLink", out var next) ? next.GetString() : null;
        }
    }

    private async Task<JsonDocument> SendAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(url, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // Report the path only: query strings can be long and nextLinks carry opaque tokens.
            var path = new Uri(_http.BaseAddress!, url).AbsolutePath;
            throw new HttpRequestException($"Graph GET {path} returned {(int)response.StatusCode}: {ErrorOf(body)}");
        }
        return JsonDocument.Parse(body);
    }

    private static string ErrorOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var error = doc.RootElement.GetProperty("error");
            return $"{error.GetProperty("code").GetString()} - {error.GetProperty("message").GetString()}";
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return "unreadable error body";
        }
    }

    public void Dispose() => _http.Dispose();
}
