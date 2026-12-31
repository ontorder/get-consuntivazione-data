using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Planet.Consuntivazione.Activities;

namespace Planet.Consuntivazione.Collectors.Git;

/// <summary>
/// Reads my commits from every local clone under one folder, on all branches (local and
/// remote-tracking), so fixes on old release branches are included. Several clones of the same
/// repository may be a few commits apart; each commit is reported once, by hash. Read-only.
/// </summary>
public sealed partial class GitCommitCollector : ICollector
{
    private const char FieldSeparator = '\x1f';
    private const int MaxParallelRepositories = 8;

    public string Name => "git";

    public async IAsyncEnumerable<ActivityRecord> CollectAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var settings = GitSettings.Load();
        var clones = Directory.EnumerateDirectories(settings.Root)
            .Where(dir => Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git")))
            .ToList();

        // hash -> record; the first clone to supply a commit wins, the rest are duplicates.
        var commits = new ConcurrentDictionary<string, ActivityRecord>();
        var failures = new ConcurrentBag<string>();

        await Parallel.ForEachAsync(
            clones,
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelRepositories, CancellationToken = cancellationToken },
            async (clone, ct) =>
            {
                try
                {
                    var origin = (await RunGitAsync(clone, ["remote", "get-url", "origin"], allowFailure: true, ct)).Trim();
                    var repository = RepositoryNameOf(origin) ?? Path.GetFileName(clone);

                    // --since compares the commit date, which is never earlier than the author date,
                    // so nothing authored in the range is lost; the exact range is applied below.
                    List<string> arguments = ["log", "--all", $"--since={from.ToString("o", CultureInfo.InvariantCulture)}",
                        $"--format=%H{FieldSeparator}%aI{FieldSeparator}%s"];
                    arguments.AddRange(settings.AuthorEmails.Select(email => $"--author=<{Regex.Escape(email)}>"));

                    foreach (var line in (await RunGitAsync(clone, arguments, allowFailure: false, ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var fields = line.TrimEnd('\r').Split(FieldSeparator, 3);
                        var authored = DateTimeOffset.Parse(fields[1], CultureInfo.InvariantCulture);
                        if (authored < from || authored >= to)
                            continue;

                        commits.TryAdd(fields[0], new ActivityRecord(
                            Source: Name,
                            Start: authored.ToLocalTime(),
                            End: null,
                            Category: repository,
                            Title: fields[2],
                            Url: origin.Contains("github.com", StringComparison.OrdinalIgnoreCase)
                                ? $"https://github.com/{repository}/commit/{fields[0]}"
                                : null));
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    failures.Add($"{Path.GetFileName(clone)}: {e.Message}");
                }
            });

        // A clone that cannot be read (e.g. ownership check) should not hide the others.
        foreach (var failure in failures.Order())
            Console.Error.WriteLine($"  git: skipped {failure}");

        foreach (var commit in commits.Values)
            yield return commit;
    }

    /// <summary>"https://github.com/Planetsite/zodiac-garavot.git" -> "Planetsite/zodiac-garavot"; null when there is no usable origin.</summary>
    private static string? RepositoryNameOf(string origin)
    {
        var match = OriginPattern().Match(origin);
        return match.Success ? $"{match.Groups["owner"].Value}/{match.Groups["name"].Value}" : null;
    }

    private static async Task<string> RunGitAsync(string workingDirectory, IEnumerable<string> arguments, bool allowFailure, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start git.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0 && !allowFailure)
            throw new InvalidOperationException($"git {start.ArgumentList[0]} exited with {process.ExitCode}: {(await error).Trim()}");
        return process.ExitCode == 0 ? await output : "";
    }

    // https://host/owner/name(.git) and git@host:owner/name(.git)
    [GeneratedRegex(@"[/:](?<owner>[^/:]+)/(?<name>[^/]+?)(?:\.git)?/?$")]
    private static partial Regex OriginPattern();
}
