using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

public sealed class RunningAppSnapshot
{
    private readonly Dictionary<string, IntPtr> _processToHwnd;

    public bool HasExplorerFolderWindow { get; }

    public RunningAppSnapshot(Dictionary<string, IntPtr> processToHwnd, bool hasExplorerFolderWindow)
    {
        _processToHwnd = processToHwnd;
        HasExplorerFolderWindow = hasExplorerFolderWindow;
    }

    public bool TryGetWindow(string normalizedProcessName, out IntPtr hwnd)
    {
        if (string.IsNullOrWhiteSpace(normalizedProcessName))
        {
            hwnd = IntPtr.Zero;
            return false;
        }

        if (normalizedProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase))
        {
            if (!HasExplorerFolderWindow)
            {
                hwnd = IntPtr.Zero;
                return false;
            }
            return _processToHwnd.TryGetValue("explorer_cabinet", out hwnd);
        }

        return _processToHwnd.TryGetValue(normalizedProcessName, out hwnd);
    }
}

/// <summary>
/// 現在起動中のアプリ（可視トップレベルウィンドウを持つプロセス）を軽量に検出して、
/// Dockアイコンの「起動中ドット」表示とクリック時の前面切替（最小化復元）を支えるサービスやで。
/// </summary>
public static class RunningAppDetector
{
    private const int SW_RESTORE = 9;
    private static readonly ConcurrentDictionary<string, string> LnkTargetProcessCache = new(StringComparer.OrdinalIgnoreCase);

    public static RunningAppSnapshot CaptureSnapshot()
    {
        var map = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
        bool hasCabinet = false;

        try
        {
            // 可視トップレベルウィンドウを列挙（最小化中のウィンドウも IsWindowVisible == true で拾える）
            var pidToName = new Dictionary<uint, string>();
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    pidToName[(uint)p.Id] = NormalizeProcessName(p.ProcessName);
                }
                catch
                {
                    // アクセス不可プロセスは無視
                }
                finally
                {
                    p.Dispose();
                }
            }

            uint selfPid = (uint)Environment.ProcessId;
            EnumWindows((hwnd, lParam) =>
            {
                _ = lParam;
                if (!IsWindowVisible(hwnd) || IsWindowCloaked(hwnd))
                {
                    return true;
                }

                // 最小化中でないのに幅・高さが0の隠しヘルパーウィンドウを除外
                if (!IsIconic(hwnd) && GetWindowRect(hwnd, out RECT rect))
                {
                    if ((rect.Right - rect.Left) <= 0 || (rect.Bottom - rect.Top) <= 0)
                    {
                        return true;
                    }
                }

                _ = GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid == 0 || pid == selfPid)
                {
                    return true;
                }

                var clsSb = new StringBuilder(64);
                _ = GetClassName(hwnd, clsSb, clsSb.Capacity);
                string cls = clsSb.ToString();

                // エクスプローラーのフォルダウィンドウ（デスクトップシェル Progman/Shell_TrayWnd と区別）
                if (cls.Equals("CabinetWClass", StringComparison.OrdinalIgnoreCase))
                {
                    hasCabinet = true;
                    map.TryAdd("explorer_cabinet", hwnd);
                    return true;
                }

                if (GetWindowTextLength(hwnd) <= 0)
                {
                    return true;
                }

                if (pidToName.TryGetValue(pid, out string? procName) && !string.IsNullOrWhiteSpace(procName))
                {
                    map.TryAdd(procName, hwnd);
                }

                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            // 取得失敗時は空スナップショット
        }

        return new RunningAppSnapshot(map, hasCabinet);
    }

    public static bool IsItemRunning(DockItem item, RunningAppSnapshot snapshot, out IntPtr activeHwnd)
    {
        activeHwnd = IntPtr.Zero;
        if (item is null || snapshot is null)
        {
            return false;
        }

        if (item.Type == DockItemType.Group)
        {
            if (item.Children is null)
            {
                return false;
            }

            foreach (DockItem child in item.Children)
            {
                if (child.Type == DockItemType.App && IsAppRunning(child, snapshot, out _))
                {
                    return true;
                }
            }
            return false;
        }

        if (item.Type == DockItemType.App)
        {
            return IsAppRunning(item, snapshot, out activeHwnd);
        }

        return false;
    }

    public static IReadOnlyList<string> GetRunningChildTitles(DockItem group, RunningAppSnapshot snapshot)
    {
        var result = new List<string>();
        if (group is null || group.Type != DockItemType.Group || group.Children is null || snapshot is null)
        {
            return result;
        }

        foreach (DockItem child in group.Children)
        {
            if (child.Type == DockItemType.App && IsAppRunning(child, snapshot, out _))
            {
                string title = string.IsNullOrWhiteSpace(child.Title) ? child.TargetPath : child.Title;
                if (!result.Contains(title, StringComparer.OrdinalIgnoreCase))
                {
                    result.Add(title);
                }
            }
        }

        return result;
    }

    public static string NormalizeProcessName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return string.Empty;
        }

        string trimmed = rawName.Trim().Trim('"');
        string file = Path.GetFileNameWithoutExtension(trimmed);
        return file.Trim().ToLowerInvariant();
    }

    public static string ResolveExpectedProcessName(DockItem item)
    {
        if (item is null || item.Type != DockItemType.App || string.IsNullOrWhiteSpace(item.TargetPath))
        {
            return string.Empty;
        }

        string path = item.TargetPath.Trim().Trim('"');
        if (path.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            return "systemsettings";
        }

        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".exe")
        {
            string proc = NormalizeProcessName(path);
            // explorer.exe shell:MyComputerFolder 等の引数付きショートカットは
            // 通常のフォルダウィンドウ開閉と同一視しない（Classicグループの誤点灯防止）
            if (proc.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(item.Arguments))
            {
                return string.Empty;
            }
            return proc;
        }

        if (ext == ".lnk")
        {
            return LnkTargetProcessCache.GetOrAdd(path, ResolveLnkProcessName);
        }

        return string.Empty;
    }

    public static bool TryActivateWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
        {
            return false;
        }

        if (IsIconic(hwnd))
        {
            ShowWindow(hwnd, SW_RESTORE);
        }

        return SetForegroundWindow(hwnd);
    }

    private static bool IsAppRunning(DockItem item, RunningAppSnapshot snapshot, out IntPtr activeHwnd)
    {
        activeHwnd = IntPtr.Zero;
        string procName = ResolveExpectedProcessName(item);
        if (string.IsNullOrEmpty(procName))
        {
            return false;
        }

        return snapshot.TryGetWindow(procName, out activeHwnd);
    }

    private static string ResolveLnkProcessName(string lnkPath)
    {
        try
        {
            if (!File.Exists(lnkPath))
            {
                return string.Empty;
            }

            var link = (IShellLinkW)new ShellLinkCom();
            try
            {
                ((IPersistFile)link).Load(lnkPath, 0);
                var sb = new StringBuilder(260);
                link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                string target = sb.ToString();
                if (!string.IsNullOrWhiteSpace(target) && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    return NormalizeProcessName(target);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }
        catch
        {
            // 解決失敗時は空
        }

        return string.Empty;
    }

    private const int DWMWA_CLOAKED = 14;

    private static bool IsWindowCloaked(IntPtr hwnd)
    {
        try
        {
            int hr = DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int));
            return hr == 0 && cloaked != 0;
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCom { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
    }
}
