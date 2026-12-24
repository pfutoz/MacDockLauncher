using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MacDockLauncher.Services;

public sealed record UpdateDownloadProgress(
    long BytesReceived,
    long? TotalBytes,
    string StatusText)
{
    public double Percentage => TotalBytes is > 0
        ? Math.Clamp((double)BytesReceived / TotalBytes.Value * 100.0, 0.0, 100.0)
        : 0.0;
}

/// <summary>
/// GitHub Releases の Inno Setup インストーラを安全にダウンロード・SHA-256検証し、
/// サイレント上書きアップデート＋自動再起動を実行するサービスやで。
/// </summary>
public static partial class AutoUpdateService
{
    private static readonly HttpClient DownloadHttp = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"MacDockLauncher/{UpdateCheckService.GetCurrentVersionString()}");
        return client;
    }

    public static string UpdateTempRoot => Path.Combine(Path.GetTempPath(), "MacDockLauncher_Update");

    /// <summary>
    /// インストーラをダウンロードし、SHA-256（提供時）とPEヘッダを検証してローカルEXEパスを返すで。
    /// </summary>
    public static async Task<string> DownloadAndVerifyInstallerAsync(
        UpdateCheckResult update,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!update.CanAutoUpdate || string.IsNullOrWhiteSpace(update.InstallerDownloadUrl))
        {
            throw new InvalidOperationException("自動アップデート用のインストーラURLが見つかりません。");
        }

        string safeVer = SanitizePathSegment(update.LatestVersion);
        string dir = Path.Combine(UpdateTempRoot, $"v{safeVer}");
        Directory.CreateDirectory(dir);

        string fileName = string.IsNullOrWhiteSpace(update.InstallerFileName)
            ? "MacDockLauncher_Setup.exe"
            : Path.GetFileName(update.InstallerFileName);
        string finalPath = Path.Combine(dir, fileName);
        string partPath = finalPath + ".part";

        // 1. インストーラ本体をストリーミングダウンロード
        progress?.Report(new UpdateDownloadProgress(0, update.InstallerSizeBytes, "インストーラをダウンロードしています..."));
        using (HttpResponseMessage resp = await DownloadHttp.GetAsync(
            update.InstallerDownloadUrl,
            HttpCompletionOption.ResponseHeadersRead,
            ct).ConfigureAwait(false))
        {
            resp.EnsureSuccessStatusCode();
            long? totalBytes = resp.Content.Headers.ContentLength ?? update.InstallerSizeBytes;

            await using Stream netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var fileStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            byte[] buffer = new byte[81920];
            long received = 0;
            int read;
            var sw = Stopwatch.StartNew();
            long lastReportMs = -200;

            while ((read = await netStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                received += read;

                if (sw.ElapsedMilliseconds - lastReportMs >= 120)
                {
                    lastReportMs = sw.ElapsedMilliseconds;
                    progress?.Report(new UpdateDownloadProgress(
                        received,
                        totalBytes,
                        FormatDownloadStatus(received, totalBytes)));
                }
            }

            progress?.Report(new UpdateDownloadProgress(received, totalBytes ?? received, FormatDownloadStatus(received, totalBytes ?? received)));
        }

        // 2. PE 実行ファイルヘッダ (MZ) 検証
        progress?.Report(new UpdateDownloadProgress(1, 1, "ダウンロードファイルを検証しています..."));
        if (!HasValidPeHeader(partPath))
        {
            TryDeleteFile(partPath);
            throw new InvalidDataException("ダウンロードされたファイルが有効な Windows インストーラではありません。");
        }

        // 3. SHA-256 整合性検証（Release に SHA256.txt がある場合）
        if (!string.IsNullOrWhiteSpace(update.Sha256DownloadUrl))
        {
            progress?.Report(new UpdateDownloadProgress(1, 1, "SHA-256 チェックサムを検証しています..."));
            string shaText = await DownloadHttp.GetStringAsync(update.Sha256DownloadUrl, ct).ConfigureAwait(false);
            if (TryParseSha256Text(shaText, fileName, out string? expectedHash) && !string.IsNullOrWhiteSpace(expectedHash))
            {
                bool ok = await VerifySha256Async(partPath, expectedHash, ct).ConfigureAwait(false);
                if (!ok)
                {
                    TryDeleteFile(partPath);
                    throw new InvalidDataException("SHA-256 チェックサムが一致しませんでした。ダウンロードが破損した可能性があります。");
                }
            }
        }

        File.Move(partPath, finalPath, overwrite: true);
        progress?.Report(new UpdateDownloadProgress(1, 1, "検証完了。インストーラを起動しています..."));
        return finalPath;
    }

    /// <summary>
    /// Inno Setup 6 のサイレント上書き更新＋自動再起動用コマンドライン引数を組み立てるで。
    /// </summary>
    public static string BuildInstallerArguments(string? currentAppDir, bool silent = true)
    {
        bool isAllUsersInstall = IsAllUsersInstallPath(currentAppDir);
        string scopeArg = isAllUsersInstall ? "/ALLUSERS" : "/CURRENTUSER";
        string silentArgs = silent
            ? "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /FORCECLOSEAPPLICATIONS /AUTOUPDATE=1"
            : "/CLOSEAPPLICATIONS /FORCECLOSEAPPLICATIONS";

        if (!string.IsNullOrWhiteSpace(currentAppDir))
        {
            string trimmed = currentAppDir.TrimEnd('\\');
            return $"{silentArgs} {scopeArg} /DIR=\"{trimmed}\"";
        }

        return $"{silentArgs} {scopeArg}";
    }

    /// <summary>
    /// 現在の配置先が Program Files 配下（全ユーザー向けインストール）かどうかを判定するで。
    /// </summary>
    public static bool IsAllUsersInstallPath(string? appDir)
    {
        if (string.IsNullOrWhiteSpace(appDir))
        {
            return false;
        }

        string normalized = Path.GetFullPath(appDir).TrimEnd('\\') + "\\";
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        if (!string.IsNullOrWhiteSpace(pf) &&
            normalized.StartsWith(pf.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(pf86) &&
            normalized.StartsWith(pf86.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 検証済みインストーラを起動するで。起動後に呼び出し側でアプリを正常終了させてな。
    /// </summary>
    public static void LaunchInstaller(string installerExePath, bool silent = true)
    {
        if (!File.Exists(installerExePath))
        {
            throw new FileNotFoundException("インストーラファイルが見つかりません。", installerExePath);
        }

        string? currentExe = Environment.ProcessPath;
        string? currentDir = string.IsNullOrWhiteSpace(currentExe) ? null : Path.GetDirectoryName(currentExe);
        string args = BuildInstallerArguments(currentDir, silent);

        DebugLogger.Info($"AutoUpdateService launching installer: \"{installerExePath}\" {args}");
        var psi = new ProcessStartInfo(installerExePath, args)
        {
            UseShellExecute = true
        };
        Process.Start(psi);
    }

    /// <summary>
    /// SHA256.txt の内容（`<hash>  MacDockLauncher_Setup.exe` やハッシュ単体）から 64桁16進ハッシュを抽出するで。
    /// </summary>
    public static bool TryParseSha256Text(string? sha256Text, string? targetFileName, out string? expectedHash)
    {
        expectedHash = null;
        if (string.IsNullOrWhiteSpace(sha256Text))
        {
            return false;
        }

        string[] lines = sha256Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        string? firstHash = null;

        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            Match m = Sha256HexRegex().Match(line);
            if (!m.Success)
            {
                continue;
            }

            string hex = m.Value.ToUpperInvariant();
            firstHash ??= hex;

            if (!string.IsNullOrWhiteSpace(targetFileName) &&
                line.Contains(targetFileName, StringComparison.OrdinalIgnoreCase))
            {
                expectedHash = hex;
                return true;
            }
        }

        if (firstHash is not null)
        {
            expectedHash = firstHash;
            return true;
        }

        return false;
    }

    public static async Task<bool> VerifySha256Async(string filePath, string expectedHexHash, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(expectedHexHash) || !File.Exists(filePath))
        {
            return false;
        }

        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        byte[] hashBytes = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        string actualHex = Convert.ToHexString(hashBytes);
        return actualHex.Equals(expectedHexHash.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static bool HasValidPeHeader(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length < 64)
            {
                return false;
            }

            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            int b0 = fs.ReadByte();
            int b1 = fs.ReadByte();
            return b0 == 'M' && b1 == 'Z';
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 前回のアップデートで残った一時ダウンロードフォルダを裏で静かにお掃除するで。
    /// </summary>
    public static void CleanupOldDownloads()
    {
        try
        {
            if (Directory.Exists(UpdateTempRoot))
            {
                Directory.Delete(UpdateTempRoot, recursive: true);
            }
        }
        catch
        {
            // ロック中などは無視して次回掃除
        }
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }
        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:F1} KB";
        }
        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }

    private static string FormatDownloadStatus(long received, long? total)
    {
        if (total is > 0)
        {
            double pct = Math.Clamp((double)received / total.Value * 100.0, 0.0, 100.0);
            return $"ダウンロード中... {FormatBytes(received)} / {FormatBytes(total.Value)} ({pct:F0}%)";
        }
        return $"ダウンロード中... {FormatBytes(received)}";
    }

    private static string SanitizePathSegment(string raw)
    {
        string cleaned = InvalidPathCharsRegex().Replace(raw ?? "latest", "_");
        return string.IsNullOrWhiteSpace(cleaned) ? "latest" : cleaned;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 無視
        }
    }

    [GeneratedRegex(@"\b[0-9a-fA-F]{64}\b")]
    private static partial Regex Sha256HexRegex();

    [GeneratedRegex(@"[^0-9A-Za-z._-]")]
    private static partial Regex InvalidPathCharsRegex();
}
