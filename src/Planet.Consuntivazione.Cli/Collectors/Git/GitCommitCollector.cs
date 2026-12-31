using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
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

        // hash -> commit; the first clone to supply a commit wins, later clones only add branches.
        var commits = new ConcurrentDictionary<string, Commit>();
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
                    // --branches --remotes rather than --all: --all also walks refs/stash, and each
                    // stash is three internal commits ("WIP on", "index on", "untracked files on").
                    List<string> arguments = ["log", "--branches", "--remotes", $"--since={from.ToString("o", CultureInfo.InvariantCulture)}",
                        $"--format=%H{FieldSeparator}%aI{FieldSeparator}%s"];
                    arguments.AddRange(settings.AuthorEmails.Select(email => $"--author=<{Regex.Escape(email)}>"));

                    foreach (var line in (await RunGitAsync(clone, arguments, allowFailure: false, ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var fields = line.TrimEnd('\r').Split(FieldSeparator, 3);
                        var authored = DateTimeOffset.Parse(fields[1], CultureInfo.InvariantCulture);
                        if (authored < from || authored >= to)
                            continue;

                        var commit = commits.GetOrAdd(fields[0], hash => new Commit(
                            repository,
                            authored.ToLocalTime(),
                            fields[2],
                            origin.Contains("github.com", StringComparison.OrdinalIgnoreCase)
                                ? $"https://github.com/{repository}/commit/{hash}"
                                : null));

                        // Clones differ in which branches they have and how far each one is, so every
                        // clone that has the commit says which of its branches contain it.
                        var refs = await RunGitAsync(clone,
                            ["for-each-ref", $"--contains={fields[0]}", $"--format=%(refname){FieldSeparator}%(symref)", "refs/heads", "refs/remotes"],
                            allowFailure: false, ct);
                        commit.AddBranches(refs.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(r => r.TrimEnd('\r')));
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
            yield return new ActivityRecord(
                Source: Name,
                Start: commit.Authored,
                End: null,
                Category: commit.BranchLabel is { } branch ? $"{commit.Repository}@{branch}" : commit.Repository,
                Title: commit.Subject,
                Url: commit.Url);
    }

    private sealed class Commit(string repository, DateTimeOffset authored, string subject, string? url)
    {
        private static readonly string[] UsualMainBranches = ["main", "master"];

        private readonly SortedSet<string> _branches = new(StringComparer.Ordinal);
        private readonly HashSet<string> _mainBranches = new(UsualMainBranches, StringComparer.Ordinal);

        public string Repository => repository;
        public DateTimeOffset Authored => authored;
        public string Subject => subject;
        public string? Url => url;

        /// <summary>Lines of "refname\x1fsymref" for the refs that contain this commit.</summary>
        public void AddBranches(IEnumerable<string> refLines)
        {
            lock (_branches)
            {
                foreach (var line in refLines)
                {
                    var fields = line.Split(FieldSeparator, 2);
                    // refs/remotes/origin/HEAD is not a branch: it points at the remote's main branch.
                    if (fields.Length == 2 && fields[1].Length > 0)
                        _mainBranches.Add(BranchNameOf(fields[1]));
                    else
                        _branches.Add(BranchNameOf(fields[0]));
                }
            }
        }

        /// <summary>
        /// The main branch when the commit is on it (every later branch contains it too, which says
        /// nothing); otherwise the branches that contain it, e.g. "ac104" or "ac104,ac104-fix".
        /// </summary>
        public string? BranchLabel
        {
            get
            {
                lock (_branches)
                {
                    if (_branches.Count == 0)
                        return null;
                    return _branches.FirstOrDefault(_mainBranches.Contains) ?? string.Join(',', _branches);
                }
            }
        }

        /// <summary>"refs/heads/ac104" and "refs/remotes/origin/ac104" -> "ac104".</summary>
        private static string BranchNameOf(string refName)
        {
            if (refName.StartsWith("refs/heads/", StringComparison.Ordinal))
                return refName["refs/heads/".Length..];
            var afterRemotes = refName["refs/remotes/".Length..];
            return afterRemotes[(afterRemotes.IndexOf('/') + 1)..];
        }
    }

    /// <summary>"https://github.com/Planetsite/zodiac-garavot.git" -> "Planetsite/zodiac-garavot"; null when there is no usable origin.</summary>
    private static string? RepositoryNameOf(string origin)
    {
        var match = OriginPattern().Match(origin);
        return match.Success ? $"{match.Groups["owner"].Value}/{match.Groups["name"].Value}" : null;
    }

    private static Task<string> RunGitAsync(string workingDirectory, IEnumerable<string> arguments, bool allowFailure, CancellationToken cancellationToken) =>
        ExternalProgram.RunAsync("git", workingDirectory, arguments, allowFailure, cancellationToken);

    // https://host/owner/name(.git) and git@host:owner/name(.git)
    [GeneratedRegex(@"[/:](?<owner>[^/:]+)/(?<name>[^/]+?)(?:\.git)?/?$")]
    private static partial Regex OriginPattern();
}
