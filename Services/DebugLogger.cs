using System;
using System.IO;

namespace MacDockLauncher.Services;

/// <summary>
/// 「なんか落ちた！」「固まった！」ってときに犯人を一発で見つけるためのログを
/// %LocalAppData%\MacDockLauncher\debug.log に記録しとく係やで。
/// </summary>
public static class DebugLogger
{
    private static readonly object Sync = new();
    private const long MaxLogBytes = 2 * 1024 * 1024;

    public static string LogFilePath
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MacDockLauncher");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "debug.log");
        }
    }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Error(string context, Exception ex) => Write("ERROR", context, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        lock (Sync)
        {
            try
            {
                string path = LogFilePath;
                if (File.Exists(path) && new FileInfo(path).Length > MaxLogBytes)
                {
                    string prev = path + ".old";
                    if (File.Exists(prev))
                    {
                        File.Delete(prev);
                    }
                    File.Move(path, prev);
                }

                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";
                if (ex is not null)
                {
                    line += Environment.NewLine + ex;
                }
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch
            {
                // ログ書き込み失敗は無視
            }
        }
    }
}

