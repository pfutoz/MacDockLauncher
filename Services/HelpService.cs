using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace MacDockLauncher.Services;

/// <summary>
/// EXE に埋め込まれたローカル HTML ヘルプ（docs/help.html）を展開して既定のブラウザで開く係やで。
/// 単一ファイル EXE でもオフライン環境でも 100% 確実に開けるで！
/// </summary>
public static class HelpService
{
    public const string ResourceName = "MacDockLauncher.help.html";

    public static string GetDefaultHelpFilePath()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MacDockLauncher");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "help.html");
    }

    public static string? TryExtractHelpHtml(string? customOutputPath = null)
    {
        try
        {
            Assembly asm = typeof(HelpService).Assembly;
            using Stream? stream = asm.GetManifestResourceStream(ResourceName);
            if (stream is null)
            {
                return null;
            }

            string outPath = string.IsNullOrWhiteSpace(customOutputPath)
                ? GetDefaultHelpFilePath()
                : customOutputPath;

            string? dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            stream.CopyTo(fs);
            return outPath;
        }
        catch (Exception ex)
        {
            DebugLogger.Error("HelpService.TryExtractHelpHtml", ex);
            return null;
        }
    }

    public static bool OpenHelp()
    {
        string? path = TryExtractHelpHtml();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            DebugLogger.Error("HelpService.OpenHelp", ex);
            return false;
        }
    }
}
