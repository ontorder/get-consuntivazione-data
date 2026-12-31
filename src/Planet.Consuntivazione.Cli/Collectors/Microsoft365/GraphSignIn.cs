using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;
using Planet.Consuntivazione.Secrets;

namespace Planet.Consuntivazione.Collectors.Microsoft365;

/// <summary>
/// Signs in to Microsoft Graph as the current person (delegated access, no client secret).
/// The browser opens on first use; afterwards the cached token is renewed silently.
/// </summary>
public static class GraphSignIn
{
    private const string CacheFileName = "entra-token-cache.bin";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static IPublicClientApplication? _app;

    /// <summary>
    /// Returns a Microsoft Graph access token carrying the given delegated permissions
    /// (e.g. "Calendars.Read"), signing in interactively only when needed.
    /// </summary>
    /// <remarks>
    /// Each collector names the permissions it needs. Asking for "everything configured"
    /// (".default") does not work here: once any permission is consented, Entra returns only
    /// the consented ones and never prompts for the rest.
    /// </remarks>
    public static async Task<string> GetAccessTokenAsync(string[] permissions, CancellationToken cancellationToken = default) =>
        (await AcquireAsync(permissions, forceRefresh: false, cancellationToken)).AccessToken;

    /// <summary>
    /// Signs in asking for ".default" and returns the token together with every Graph permission
    /// it carries. ".default" means "whatever is already consented", so this lists what is
    /// granted without ever triggering a consent prompt for something that is not.
    /// </summary>
    public static async Task<(string AccessToken, IReadOnlySet<string> Granted)> GetGrantedPermissionsAsync(CancellationToken cancellationToken = default)
    {
        // Force a refresh: a cached token predates any consent given since it was issued.
        var result = await AcquireAsync([".default"], forceRefresh: true, cancellationToken);
        var granted = result.Scopes
            .Select(s => s.StartsWith(GraphResource, StringComparison.OrdinalIgnoreCase) ? s[GraphResource.Length..] : s)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (result.AccessToken, granted);
    }

    private const string GraphResource = "https://graph.microsoft.com/";

    private static async Task<AuthenticationResult> AcquireAsync(string[] permissions, bool forceRefresh, CancellationToken cancellationToken)
    {
        var scopes = permissions.Select(p => GraphResource + p).ToArray();

        // One sign-in at a time, so several collectors starting together open one browser window.
        await Gate.WaitAsync(cancellationToken);
        try
        {
            var app = _app ??= await BuildAsync();
            var account = (await app.GetAccountsAsync()).FirstOrDefault();
            if (account is not null)
            {
                try
                {
                    return await app.AcquireTokenSilent(scopes, account).WithForceRefresh(forceRefresh).ExecuteAsync(cancellationToken);
                }
                catch (MsalUiRequiredException)
                {
                    // Cached token expired or revoked: fall through to the browser.
                }
            }

            Console.Error.WriteLine("  Microsoft sign-in: opening the browser...");
            var result = await app.AcquireTokenInteractive(scopes)
                .WithUseEmbeddedWebView(false)
                .ExecuteAsync(cancellationToken);
            Console.Error.WriteLine($"  Microsoft sign-in: {result.Account.Username}, permissions: {string.Join(' ', result.Scopes.Order())}");
            return result;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<IPublicClientApplication> BuildAsync()
    {
        var settings = EntraSettings.Load();
        var app = PublicClientApplicationBuilder.Create(settings.ClientId)
            .WithAuthority(AzureCloudInstance.AzurePublic, settings.TenantId)
            .WithRedirectUri("http://localhost")
            .Build();

        // Encrypted with Windows DPAPI for the current Windows user; kept in the git-ignored secrets folder.
        var storage = new StorageCreationPropertiesBuilder(CacheFileName, SecretsFolder.Locate()).Build();
        var cache = await MsalCacheHelper.CreateAsync(storage);
        cache.RegisterCache(app.UserTokenCache);
        return app;
    }
}
