using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace MacDockLauncher.Services;

public readonly record struct RecycleBinStatus(long ItemCount, long TotalBytes)
{
    public bool IsFull => ItemCount > 0;
}

/// <summary>
/// Windows のごみ箱と完全に同じ機能（状態取得・開く・ごみ箱へ移動・空にする・プロパティ）を提供するサービスやで。
/// </summary>
public static class RecycleBinService
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const uint SEE_MASK_INVOKEIDLIST = 0x0000000C;
    private const int SW_SHOW = 5;

    public static RecycleBinStatus QueryStatus()
    {
        try
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            int hr = SHQueryRecycleBin(null, ref info);
            if (hr == 0)
            {
                return new RecycleBinStatus(Math.Max(0, info.i64NumItems), Math.Max(0, info.i64Size));
            }
        }
        catch
        {
            // 取得失敗時は空扱い
        }

        return new RecycleBinStatus(0, 0);
    }

    public static string FormatTooltip(RecycleBinStatus status)
    {
        if (!status.IsFull)
        {
            return "ごみ箱（空）";
        }

        return $"ごみ箱（{status.ItemCount:N0} 項目 / {FormatByteSize(status.TotalBytes)}）";
    }

    public static string FormatByteSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        string[] units = { "KB", "MB", "GB", "TB" };
        double value = bytes / 1024.0;
        int unitIdx = 0;
        while (value >= 1024.0 && unitIdx < units.Length - 1)
        {
            value /= 1024.0;
            unitIdx++;
        }

        return $"{value:0.#} {units[unitIdx]}";
    }

    public static void OpenRecycleBin()
    {
        Process.Start(new ProcessStartInfo("explorer.exe", "shell:RecycleBinFolder")
        {
            UseShellExecute = true
        });
    }

    /// <summary>
    /// 指定されたファイル／フォルダを Windows のごみ箱へ移動します（FOF_ALLOWUNDO により復元可能）。
    /// </summary>
    public static bool MoveToRecycleBin(IEnumerable<string> paths, IntPtr ownerHwnd)
    {
        string[] validPaths = paths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .ToArray();

        if (validPaths.Length == 0)
        {
            return false;
        }

        // SHFileOperation はダブル NUL 終端文字列を要求する
        string doubleNullPaths = string.Join('\0', validPaths) + "\0\0";
        var op = new SHFILEOPSTRUCT
        {
            hwnd = ownerHwnd,
            wFunc = FO_DELETE,
            pFrom = doubleNullPaths,
            fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION)
        };

        int result = SHFileOperation(ref op);
        return result == 0 && !op.fAnyOperationsAborted;
    }

    /// <summary>
    /// Windows 標準の確認ダイアログ・効果音付きでごみ箱を空にします。
    /// </summary>
    public static bool EmptyRecycleBin(IntPtr ownerHwnd)
    {
        int hr = SHEmptyRecycleBin(ownerHwnd, null, 0);
        return hr == 0;
    }

    /// <summary>
    /// Windows 標準のごみ箱プロパティダイアログを開きます。
    /// </summary>
    public static void OpenProperties(IntPtr ownerHwnd)
    {
        var info = new SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
            fMask = SEE_MASK_INVOKEIDLIST,
            hwnd = ownerHwnd,
            lpVerb = "properties",
            lpFile = "::{645FF040-5081-101B-9F08-00AA002F954E}",
            nShow = SW_SHOW
        };

        ShellExecuteEx(ref info);
    }

    // 64bit Windows では既定の 8 バイトアライメント（合計 24 バイト）が必須（Pack=4 だと 20 バイトになり失敗する）
    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHELLEXECUTEINFO
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpVerb;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpFile;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpParameters;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIcon;
        public IntPtr hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO lpExecInfo);
}
