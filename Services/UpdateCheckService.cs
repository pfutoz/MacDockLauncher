using System;
using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MacDockLauncher.Services;

public sealed record UpdateCheckResult(
    bool HasUpdate,
    string CurrentVersion,
    string LatestVersion,
    string TargetUrl,
    string? InstallerDownloadUrl = null,
    string? InstallerFileName = null,
    long? InstallerSizeBytes = null,
    string? Sha256DownloadUrl = null,
    string? ReleaseNotes = null)
{
    public bool CanAutoUpdate => HasUpdate && !string.IsNullOrWhiteSpace(InstallerDownloadUrl);
}

public sealed record ParsedReleaseInfo(
    string? TagName,
    string? HtmlUrl,
    string? Body,
    string? InstallerDownloadUrl,
    string? InstallerFileName,
    long? InstallerSizeBytes,
    string? Sha256DownloadUrl);

/// <summary>
/// GitHub リポジトリ（pfutoz/MacDockLauncher）に新しいバージョンが上がっていないか裏でこっそりチェックする係やで。
/// Releases → Tags → mainブランチの .csproj の順にフォールバック確認するから、リリース未作成でも検知できるで！
/// </summary>
public static partial class UpdateCheckService
{
    public const string RepoOwner = "pfutoz";
    public const string RepoName = "MacDockLauncher";
    public const string RepoUrl = $"https://github.com/{RepoOwner}/{RepoName}";
    public const string ReleasesUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    static UpdateCheckService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"MacDockLauncher/{GetCurrentVersionString()}");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static UpdateCheckResult? LatestCachedResult { get; private set; }

    public static string GetCurrentVersionString()
    {
        Version? v = Assembly.GetExecutingAssembly().GetName().Version;
        if (v is null)
        {
            return "1.5.0";
        }

        int build = Math.Max(0, v.Build);
        return $"{v.Major}.{v.Minor}.{build}";
    }

    public static string GetCurrentVersionDisplay()
    {
        Version? v = Assembly.GetExecutingAssembly().GetName().Version;
        if (v is not null && v.Major >= 2 && Math.Max(0, v.Build) == 0)
        {
            return $"v{v.Major}.{v.Minor:D2}";
        }
        return $"v{GetCurrentVersionString()}";
    }

    public static void OpenGitHubPage(string? url = null)
    {
        string target = string.IsNullOrWhiteSpace(url) ? RepoUrl : url;
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            DebugLogger.Error("OpenGitHubPage", ex);
        }
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync()
    {
        string current = GetCurrentVersionString();
        var fallback = new UpdateCheckResult(false, current, current, RepoUrl);

        try
        {
            // 1. GitHub Releases API
            ParsedReleaseInfo? release = await TryFetchLatestReleaseAsync().ConfigureAwait(false);
            if (release is not null && !string.IsNullOrWhiteSpace(release.TagName))
            {
                bool hasUpdate = IsNewerVersion(current, release.TagName);
                var res = new UpdateCheckResult(
                    hasUpdate,
                    current,
                    NormalizeVersionLabel(release.TagName),
                    string.IsNullOrWhiteSpace(release.HtmlUrl) ? ReleasesUrl : release.HtmlUrl,
                    release.InstallerDownloadUrl,
                    release.InstallerFileName,
                    release.InstallerSizeBytes,
                    release.Sha256DownloadUrl,
                    release.Body);
                LatestCachedResult = res;
                return res;
            }

            // 2. GitHub Tags API
            string? tagVer = await TryFetchLatestTagAsync().ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(tagVer))
            {
                bool hasUpdate = IsNewerVersion(current, tagVer);
                var res = new UpdateCheckResult(hasUpdate, current, NormalizeVersionLabel(tagVer), ReleasesUrl);
                LatestCachedResult = res;
                return res;
            }

            // 3. Fallback: main ブランチの MacDockLauncher.csproj から <Version> を確認
            string? csprojVer = await TryFetchCsprojVersionAsync().ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(csprojVer))
            {
                bool hasUpdate = IsNewerVersion(current, csprojVer);
                var res = new UpdateCheckResult(hasUpdate, current, NormalizeVersionLabel(csprojVer), RepoUrl);
                LatestCachedResult = res;
                return res;
            }
        }
        catch (Exception ex)
        {
            DebugLogger.Info($"UpdateCheckService skipped: {ex.Message}");
        }

        LatestCachedResult = fallback;
        return fallback;
    }

    public static bool TryParseVersion(string? raw, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        Match m = VersionNumberRegex().Match(raw.Trim());
        if (!m.Success)
        {
            return false;
        }

        string numeric = m.Value;
        if (!numeric.Contains('.'))
        {
            numeric += ".0";
        }

        if (!Version.TryParse(numeric, out Version? parsed))
        {
            return false;
        }

        // Major.Minor.Build.Revision を 0 正規化（1.5 と 1.5.0 を同一扱い）
        version = new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build),
            Math.Max(0, parsed.Revision));
        return true;
    }

    public static bool IsNewerVersion(string current, string latest)
    {
        if (!TryParseVersion(current, out Version? cur) || !TryParseVersion(latest, out Version? lat))
        {
            return false;
        }

        return lat! > cur!;
    }

    private static string NormalizeVersionLabel(string raw)
        => TryParseVersion(raw, out Version? v) && v is not null
            ? $"{v.Major}.{v.Minor}.{v.Build}"
            : raw.TrimStart('v', 'V').Trim();

    public static ParsedReleaseInfo? ParseReleaseJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        string? tag = root.TryGetProperty("tag_name", out JsonElement tagEl) ? tagEl.GetString() : null;
        string? url = root.TryGetProperty("html_url", out JsonElement urlEl) ? urlEl.GetString() : null;
        string? body = root.TryGetProperty("body", out JsonElement bodyEl) ? bodyEl.GetString() : null;

        string? installerUrl = null;
        string? installerName = null;
        long? installerSize = null;
        string? sha256Url = null;

        if (root.TryGetProperty("assets", out JsonElement assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assetsEl.EnumerateArray())
            {
                string? name = asset.TryGetProperty("name", out JsonElement nEl) ? nEl.GetString() : null;
                string? dlUrl = asset.TryGetProperty("browser_download_url", out JsonElement dEl) ? dEl.GetString() : null;
                long? size = asset.TryGetProperty("size", out JsonElement sEl) && sEl.TryGetInt64(out long sv) ? sv : null;

                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(dlUrl))
                {
                    continue;
                }

                if (name.Equals("MacDockLauncher_Setup.exe", StringComparison.OrdinalIgnoreCase) ||
                    (installerUrl is null && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.Contains("Setup", StringComparison.OrdinalIgnoreCase)))
                {
                    installerUrl = dlUrl;
                    installerName = name;
                    installerSize = size;
                }
                else if (name.Equals("SHA256.txt", StringComparison.OrdinalIgnoreCase) ||
                         (sha256Url is null && name.Contains("SHA256", StringComparison.OrdinalIgnoreCase)))
                {
                    sha256Url = dlUrl;
                }
            }
        }

        return new ParsedReleaseInfo(tag, url, body, installerUrl, installerName, installerSize, sha256Url);
    }

    private static async Task<ParsedReleaseInfo?> TryFetchLatestReleaseAsync()
    {
        try
        {
            using HttpResponseMessage resp = await Http.GetAsync(
                $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest").ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            return ParseReleaseJson(json);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> TryFetchLatestTagAsync()
    {
        try
        {
            using HttpResponseMessage resp = await Http.GetAsync(
                $"https://api.github.com/repos/{RepoOwner}/{RepoName}/tags?per_page=1").ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
            {
                JsonElement first = doc.RootElement[0];
                if (first.TryGetProperty("name", out JsonElement nameEl))
                {
                    return nameEl.GetString();
                }
            }
        }
        catch
        {
            // フォールバックへ
        }

        return null;
    }

    private static async Task<string?> TryFetchCsprojVersionAsync()
    {
        try
        {
            using HttpResponseMessage resp = await Http.GetAsync(
                $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/main/MacDockLauncher.csproj").ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            string xml = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Match m = CsprojVersionRegex().Match(xml);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }
        catch
        {
            return null;
        }
    }

    [GeneratedRegex(@"\d+(?:\.\d+){1,3}")]
    private static partial Regex VersionNumberRegex();

    [GeneratedRegex(@"<Version>\s*([^<\s]+)\s*</Version>", RegexOptions.IgnoreCase)]
    private static partial Regex CsprojVersionRegex();
}
