using System.Globalization;

namespace BallouBot.Core;

/// <summary>
/// Identifies the build that is running: the git commit and build time baked into the
/// Docker image by the deploy workflow (<c>BALLOUBOT_COMMIT</c>, <c>BALLOUBOT_BUILD_DATE</c>,
/// <c>BALLOUBOT_REPOSITORY</c>). Local runs without those variables report a dev build.
/// </summary>
public static class BuildInfo
{
    /// <summary>Gets the full commit SHA, or null for a local/dev build.</summary>
    public static string? Commit { get; } = Clean(Environment.GetEnvironmentVariable("BALLOUBOT_COMMIT"));

    /// <summary>Gets the UTC build time, or null if unknown.</summary>
    public static DateTimeOffset? BuildDate { get; } = ParseDate(Environment.GetEnvironmentVariable("BALLOUBOT_BUILD_DATE"));

    /// <summary>Gets the GitHub repository (<c>owner/name</c>) the image was built from, or null.</summary>
    public static string? Repository { get; } = Clean(Environment.GetEnvironmentVariable("BALLOUBOT_REPOSITORY"));

    /// <summary>Gets a one-line description, e.g. <c>BallouBot 9aa5b08 (built 2026-12-18 21:52 UTC)</c>.</summary>
    public static string Description => Describe(Commit, BuildDate);

    /// <summary>Gets a link to the running commit on GitHub, or null if unknown.</summary>
    public static string? CommitUrl => GetCommitUrl(Repository, Commit);

    /// <summary>Shortens a commit SHA to 7 characters, as git and GitHub display it.</summary>
    public static string ShortCommit(string commit) => commit.Length > 7 ? commit[..7] : commit;

    /// <summary>Builds the one-line build description.</summary>
    public static string Describe(string? commit, DateTimeOffset? buildDate)
    {
        var version = commit is null ? "dev build" : ShortCommit(commit);
        return buildDate is null
            ? $"BallouBot {version}"
            : $"BallouBot {version} (built {buildDate.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC)";
    }

    /// <summary>Builds the GitHub link for a commit, or null if either part is missing.</summary>
    public static string? GetCommitUrl(string? repository, string? commit) =>
        repository is null || commit is null ? null : $"https://github.com/{repository}/commit/{commit}";

    /// <summary>Parses an ISO-8601 build time; returns null if empty or invalid.</summary>
    public static DateTimeOffset? ParseDate(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            ? date
            : null;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
