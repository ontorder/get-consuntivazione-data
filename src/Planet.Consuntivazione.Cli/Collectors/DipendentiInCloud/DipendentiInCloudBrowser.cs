using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Playwright;
using Planet.Consuntivazione.Secrets;

namespace Planet.Consuntivazione.Collectors.DipendentiInCloud;

/// <summary>
/// Opens the Dipendenti in Cloud calendar in an Edge window that belongs to this tool and saves
/// the entries the page itself loads. The window has its own profile under <c>secrets/</c>, so a
/// sign-in typed there once is reused until the site ends the session. The tool never sees the
/// password and never builds a request of its own: it only keeps a copy of what the page received.
/// </summary>
public static class DipendentiInCloudBrowser
{
    private const string CalendarUrl = "https://secure.dipendentincloud.it/it/app/attendance/main/calendar";
    private const string EntriesRequestPath = "/attendance/justifications";
    private const string ProfileFolderName = "dic-browser-profile";
    private const string InstalledEdge = "msedge";

    /// <summary>Long enough to type a password and a second factor.</summary>
    private static readonly TimeSpan SignInWait = TimeSpan.FromMinutes(5);

    /// <summary>The page is taken as done loading when no further answer arrives for this long.</summary>
    private static readonly TimeSpan QuietAfterLastAnswer = TimeSpan.FromSeconds(4);

    /// <summary>Saves the current entries into <paramref name="saveFolder"/> and returns the file path.</summary>
    public static async Task<string> SaveCurrentEntriesAsync(string saveFolder, CancellationToken cancellationToken)
    {
        var profile = Path.Combine(SecretsFolder.Locate(), ProfileFolderName);

        using var playwright = await Playwright.CreateAsync();
        await using var context = await playwright.Chromium.LaunchPersistentContextAsync(profile, new BrowserTypeLaunchPersistentContextOptions
        {
            Channel = InstalledEdge,
            Headless = false, // the sign-in page must be usable
        });

        // The page asks for entries more than once (my calendar, and a list about other people
        // that comes back empty), so every answer is kept and the fullest one is saved.
        var answers = new ConcurrentQueue<(string Url, string Body, DateTime At)>();
        context.Response += async (_, response) =>
        {
            if (response.Status != 200 || !response.Url.Contains(EntriesRequestPath, StringComparison.Ordinal))
                return;
            try
            {
                answers.Enqueue((response.Url, await response.TextAsync(), DateTime.UtcNow));
            }
            catch (PlaywrightException)
            {
                // the page moved on before the body was read; the next load will deliver it
            }
        };

        var page = context.Pages.FirstOrDefault() ?? await context.NewPageAsync();

        // Closing the window by hand should end the wait at once, not after the full sign-in time.
        var windowClosed = false;
        page.Close += (_, _) => windowClosed = true;
        context.Close += (_, _) => windowClosed = true;
        await page.GotoAsync(CalendarUrl);
        Console.Error.WriteLine("  dic: waiting for the calendar in the Edge window; sign in there if it asks");

        var deadline = DateTime.UtcNow + SignInWait;
        var returnedToCalendar = false;
        while (answers.IsEmpty || DateTime.UtcNow - answers.Max(a => a.At) < QuietAfterLastAnswer)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (windowClosed)
                throw new InvalidOperationException("The Edge window was closed before the calendar loaded its entries.");
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The Dipendenti in Cloud calendar did not load its entries in time (not signed in?).");

            // After a sign-in the site may land on its dashboard instead of the calendar.
            if (!returnedToCalendar && page.Url.Contains("/app/", StringComparison.Ordinal) && !page.Url.Contains("/attendance/", StringComparison.Ordinal))
            {
                returnedToCalendar = true;
                await page.GotoAsync(CalendarUrl);
            }
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        }

        var fullest = answers.MaxBy(a => EntryCountOf(a.Body));

        // First line: the address the page asked, which shows the dates the copy covers.
        Directory.CreateDirectory(saveFolder);
        var path = Path.Combine(saveFolder, $"justifications-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        await File.WriteAllTextAsync(path, fullest.Url + Environment.NewLine + fullest.Body, cancellationToken);
        return path;
    }

    private static int EntryCountOf(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.GetProperty("data").GetProperty("justifications").GetArrayLength();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return -1;
        }
    }
}
