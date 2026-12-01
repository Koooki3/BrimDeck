using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace BrimDeck.Core.Activity;

public sealed record LocalGitFetchResult(
    ActivityReadState State,
    string CanonicalRepoId,
    string EffectiveAuthorFilter,
    IReadOnlyList<ActivityEvent> Events,
    DateOnly? CoverageStart,
    DateOnly? CoverageEnd,
    bool HasIncompleteCoverage,
    string Message);

// Strictly read-only local Git commits adapter (R05 / A25 / M3).
// - Uses ProcessStartInfo.ArgumentList (zero shell interpolation/injection) + `--no-optional-locks` + GIT_TERMINAL_PROMPT=0.
// - Never passes `-c safe.directory=*`, never executes checkout/fetch/push/hooks, never traverses whole disk.
// - Canonicalizes via `git rev-parse --git-common-dir` so worktrees of the same repo deduplicate by commit SHA.
// - Filters by user's configured Git author email (or repo/global `git config user.email`) by default (M3).
public sealed class LocalGitAdapter
{
    public const int MaxCommitsPerRead = 50_000;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(12);

    public async Task<LocalGitFetchResult> FetchAsync(
        ActivitySourceConfig config, DateOnly startDate, DateOnly endDate, CancellationToken ct)
    {
        var repoPath = (config.RepoPath ?? "").Trim();
        if (repoPath.Length == 0 || !Directory.Exists(repoPath))
            return new(ActivityReadState.Error, "", "", [], null, null, true,
                Loc.T("仓库目录不存在或未设置。", "Repository folder does not exist or is not configured."));

        var commonDirRes = await RunGitAsync(repoPath, ["--no-optional-locks", "rev-parse", "--path-format=absolute", "--git-common-dir"], DefaultTimeout, ct).ConfigureAwait(false);
        if (!commonDirRes.Ok)
        {
            string err = commonDirRes.Error;
            if (err.Contains("dubious ownership", StringComparison.OrdinalIgnoreCase))
                return new(ActivityReadState.Error, "", "", [], null, null, true,
                    Loc.T("Git 拒绝读取（dubious ownership），请先在本机 Git 中显式信任该目录。", "Git refused to read (dubious ownership). Explicitly mark the folder safe in Git first."));
            if (err.Contains("not a git repository", StringComparison.OrdinalIgnoreCase))
                return new(ActivityReadState.Error, "", "", [], null, null, true,
                    Loc.T("所选目录不是有效的 Git 仓库。", "Selected folder is not a valid Git repository."));
            return new(ActivityReadState.Error, "", "", [], null, null, true, err);
        }

        string canonicalGitDir = NormalizePathKey(commonDirRes.Output.Trim());
        string scope = $"git:{canonicalGitDir}";
        string projectName = Path.GetFileName(repoPath.TrimEnd('\\', '/'));

        // Default author filter: configured author(s), or repo/global `git config user.email` (M3).
        string authorFilter = (config.GitAuthor ?? "").Trim();
        if (authorFilter.Length == 0)
        {
            var emailRes = await RunGitAsync(repoPath, ["--no-optional-locks", "config", "--get", "user.email"], TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
            if (emailRes.Ok && !string.IsNullOrWhiteSpace(emailRes.Output))
                authorFilter = emailRes.Output.Trim();
        }

        var args = new List<string>
        {
            "--no-optional-locks",
            "log",
            $"--max-count={MaxCommitsPerRead + 1}",
            $"--since={startDate.AddDays(-1):yyyy-MM-dd}T00:00:00Z",
            $"--until={endDate.AddDays(1):yyyy-MM-dd}T23:59:59Z",
            "--format=%H%x1f%aI%x1f%ae%x1f%an%x1f%P"
        };
        if (config.GitAllBranches) args.Add("--all");
        if (!config.IncludeMerges) args.Add("--no-merges");

        var logRes = await RunGitAsync(repoPath, args, DefaultTimeout, ct).ConfigureAwait(false);
        if (!logRes.Ok)
        {
            // Empty repo with no commits yet is a valid empty repo, not an error.
            if (logRes.Error.Contains("does not have any commits yet", StringComparison.OrdinalIgnoreCase))
                return new(ActivityReadState.Ready, canonicalGitDir, authorFilter, [], startDate, endDate, false,
                    Loc.T("仓库尚无提交记录", "Repository has no commits yet"));
            return new(ActivityReadState.Error, canonicalGitDir, authorFilter, [], null, null, true, logRes.Error);
        }

        var authors = SplitAuthors(authorFilter);
        var (events, truncated) = ParseLogOutput(logRes.Output, scope, projectName, authors, config.IncludeMerges, MaxCommitsPerRead);
        string msg = truncated
            ? Loc.T($"已达到单次读取上限（{MaxCommitsPerRead:N0} 条提交），历史不完整", $"Reached per-read cap ({MaxCommitsPerRead:N0} commits); history is partial")
            : authors.Count > 0
                ? Loc.T($"已读取 {events.Count} 条本地提交（作者：{string.Join(", ", authors)}）", $"Read {events.Count} local commits (author: {string.Join(", ", authors)})")
                : Loc.T($"已读取 {events.Count} 条本地提交（全部作者）", $"Read {events.Count} local commits (all authors)");

        return new(ActivityReadState.Ready, canonicalGitDir, authorFilter, events, startDate, endDate, truncated, msg);
    }

    public static (IReadOnlyList<ActivityEvent> Events, bool Truncated) ParseLogOutput(
        string output, string scope, string projectName, IReadOnlyList<string> authorFilters, bool includeMerges, int maxCommits)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var events = new List<ActivityEvent>();
        bool truncated = false;
        int parsedLines = 0;

        using var reader = new StringReader(output);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            parsedLines++;
            if (parsedLines > maxCommits) { truncated = true; break; }

            var parts = line.Split('\x1f');
            if (parts.Length < 4) continue;
            var sha = parts[0].Trim();
            if (sha.Length < 7 || !seen.Add(sha)) continue;
            if (!DateTimeOffset.TryParse(parts[1].Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var authorTime))
                continue;
            var email = parts[2].Trim();
            var name = parts[3].Trim();
            var parents = parts.Length >= 5 ? parts[4].Trim() : "";
            if (!includeMerges && parents.Contains(' ')) continue;

            if (authorFilters.Count > 0 && !MatchesAuthor(email, name, authorFilters)) continue;

            events.Add(new ActivityEvent(
                StableEventId: sha,
                ScopeKey: scope,
                Timestamp: authorTime,
                PrimaryDomain: ActivityMetric.LocalGitCommits,
                Count: 1,
                Project: projectName));
        }

        return (events, truncated);
    }

    private static List<string> SplitAuthors(string raw)
        => raw.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
              .Where(s => s.Length > 0 && s != "*").ToList();

    private static bool MatchesAuthor(string email, string name, IReadOnlyList<string> filters)
    {
        foreach (var f in filters)
            if (string.Equals(email, f, StringComparison.OrdinalIgnoreCase) || string.Equals(name, f, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static string NormalizePathKey(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd('\\', '/').ToLowerInvariant(); }
        catch { return path.TrimEnd('\\', '/').ToLowerInvariant(); }
    }

    private static async Task<(bool Ok, string Output, string Error)> RunGitAsync(
        string workingDirectory, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GCM_INTERACTIVE"] = "never";
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        Process? proc;
        try { proc = Process.Start(psi); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            return (false, "", Loc.T("本机未检测到 git 可执行文件（已优雅降级，不影响其他功能）。", "git executable was not found on PATH."));
        }
        if (proc is null) return (false, "", Loc.T("无法启动 git 进程。", "Failed to start git process."));

        using (proc)
        {
            // Drain stdout & stderr concurrently to avoid pipe deadlocks (M3).
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);
            try
            {
                var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
                var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                var stdout = await stdoutTask.ConfigureAwait(false);
                var stderr = await stderrTask.ConfigureAwait(false);
                if (proc.ExitCode != 0)
                    return (false, stdout, string.IsNullOrWhiteSpace(stderr) ? $"git exited with code {proc.ExitCode}" : stderr.Trim());
                return (true, stdout, stderr.Trim());
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                if (ct.IsCancellationRequested) throw;
                return (false, "", Loc.T("读取 Git 仓库超时。", "Reading Git repository timed out."));
            }
        }
    }
}
