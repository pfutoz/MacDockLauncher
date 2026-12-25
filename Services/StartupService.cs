using System;
using Microsoft.Win32;

namespace MacDockLauncher.Services;

/// <summary>
/// Windowsのスタートアップ（HKCU / HKLM の Run キー）への自動起動登録・解除を管理する係やで。
/// 全ユーザーインストール（HKLM）で登録済みのときに HKCU へ二重登録せんようにガードするで！
/// </summary>
public static class StartupService
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "MacDockLauncher";

    public static bool IsEnabled()
    {
        return IsRegisteredInKey(Registry.CurrentUser) || IsRegisteredInKey(Registry.LocalMachine);
    }

    public static bool IsAllUsersEnabled()
    {
        return IsRegisteredInKey(Registry.LocalMachine);
    }

    public static void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            // 全ユーザー向け（HKLM）にすでに登録済みなら、HKCU 側の重複だけ掃除して二重登録を防ぐ
            if (IsRegisteredInKey(Registry.LocalMachine))
            {
                DeleteFromKey(Registry.CurrentUser);
                return;
            }

            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                                     ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key is null)
            {
                return;
            }

            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                key.SetValue(AppValueName, $"\"{exePath}\"");
            }
        }
        else
        {
            DeleteFromKey(Registry.CurrentUser);
            // 管理者権限で実行中なら HKLM 側も解除（通常権限でアクセス不可なら無視）
            try
            {
                DeleteFromKey(Registry.LocalMachine);
            }
            catch (UnauthorizedAccessException)
            {
                // HKLM 削除には管理者権限が必要
            }
        }
    }

    private static bool IsRegisteredInKey(RegistryKey root)
    {
        try
        {
            using RegistryKey? key = root.OpenSubKey(RunKeyPath, writable: false);
            object? value = key?.GetValue(AppValueName);
            return value is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch
        {
            return false;
        }
    }

    private static void DeleteFromKey(RegistryKey root)
    {
        using RegistryKey? key = root.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(AppValueName, throwOnMissingValue: false);
    }
}

