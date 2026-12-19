using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Windows;
using Microsoft.Win32;

namespace MacDockLauncher.Views;

/// <summary>
/// MacDockLauncher の完全自己完結型GUIインストーラ／アンインストーラやで！
/// <para>
/// ファイル名に "Setup" が入ってたら（MacDockLauncher_Setup.exe）自動的にセットアップ画面が開いて、
/// %LocalAppData%\Programs\MacDockLauncher へのコピー・ショートカット・自動起動・
/// Windows「アプリと機能」へのアンインストール登録まで管理者権限なしでぜんぶやったるで！
/// </para>
/// </summary>
public partial class InstallerWindow : Window
{
    private const string AppName = "MacDockLauncher";
    private const string UninstallKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MacDockLauncher";
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

    public InstallerWindow()
    {
        InitializeComponent();
        InstallDirBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            AppName);
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void InstallBtn_Click(object sender, RoutedEventArgs e)
    {
        string installDir = (InstallDirBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(installDir))
        {
            MessageBox.Show(this, "インストール先フォルダを指定してください。", "エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        InstallBtn.IsEnabled = false;
        CancelBtn.IsEnabled = false;
        StatusText.Text = "インストールを実行しています...";

        try
        {
            string? sourceExe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(sourceExe) || !File.Exists(sourceExe))
            {
                throw new InvalidOperationException("セットアップ実行ファイルのパスを取得できませんでした。");
            }

            // 既存のMacDockLauncherが起動中であれば終了して上書き可能にする
            StopOtherInstances();

            Directory.CreateDirectory(installDir);
            string targetExe = Path.Combine(installDir, "MacDockLauncher.exe");
            File.Copy(sourceExe, targetExe, overwrite: true);

            // マルチファイル発行（PublishSingleFile=false）時は同梱の DLL / JSON / サブフォルダもすべてコピー
            string? setupDir = Path.GetDirectoryName(sourceExe);
            if (!string.IsNullOrEmpty(setupDir) &&
                !string.Equals(Path.GetFullPath(setupDir).TrimEnd('\\'), Path.GetFullPath(installDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                CopyCompanionRuntimeFiles(setupDir, installDir, Path.GetFileName(sourceExe));

                // 同フォルダまたは親フォルダ（インストール開始.batと同じ場所）に dock_config.json が同梱されていれば初期設定としてコピー
                string targetConfig = Path.Combine(installDir, "dock_config.json");
                if (!File.Exists(targetConfig))
                {
                    string bundledInApp = Path.Combine(setupDir, "dock_config.json");
                    string? parentDir = Path.GetDirectoryName(setupDir);
                    string? bundledInParent = string.IsNullOrEmpty(parentDir) ? null : Path.Combine(parentDir, "dock_config.json");
                    string? srcConfig = File.Exists(bundledInApp)
                        ? bundledInApp
                        : (!string.IsNullOrEmpty(bundledInParent) && File.Exists(bundledInParent) ? bundledInParent : null);
                    if (!string.IsNullOrEmpty(srcConfig))
                    {
                        File.Copy(srcConfig, targetConfig, overwrite: false);
                    }
                }
            }

            // スタートメニュー登録
            if (StartMenuCheck.IsChecked == true)
            {
                string startMenuPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    $"{AppName}.lnk");
                CreateShortcut(startMenuPath, targetExe, installDir, "Mac Dock風プログラムランチャー");
            }

            // デスクトップショートカット
            if (DesktopCheck.IsChecked == true)
            {
                string desktopPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    $"{AppName}.lnk");
                CreateShortcut(desktopPath, targetExe, installDir, "Mac Dock風プログラムランチャー");
            }

            // スタートアップ自動起動
            if (AutoStartCheck.IsChecked == true)
            {
                using RegistryKey? runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
                runKey?.SetValue(AppName, $"\"{targetExe}\"");
            }

            // Windows「アプリと機能」へのアンインストーラ登録
            RegisterUninstaller(installDir, targetExe);

            StatusText.Text = "✅ インストールが完了しました！";
            MessageBox.Show(
                this,
                $"MacDockLauncher のインストールが完了しました。\n\nインストール先:\n{installDir}",
                "インストール完了",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            if (LaunchAfterCheck.IsChecked == true)
            {
                Process.Start(new ProcessStartInfo(targetExe) { UseShellExecute = true, WorkingDirectory = installDir });
            }

            Close();
        }
        catch (Exception ex)
        {
            InstallBtn.IsEnabled = true;
            CancelBtn.IsEnabled = true;
            StatusText.Text = "インストールに失敗しました。";
            MessageBox.Show(this, $"インストール中にエラーが発生しました。\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public static void RunUninstall()
    {
        MessageBoxResult confirm = MessageBox.Show(
            "MacDockLauncher をこのPCからアンインストールしますか？\n（ショートカット・自動起動・プログラム本体を削除します）",
            "MacDockLauncher アンインストール",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            StopOtherInstances();

            // スタートアップ解除
            using (RegistryKey? runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true))
            {
                runKey?.DeleteValue(AppName, throwOnMissingValue: false);
            }

            // アンインストール情報削除
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false);

            // ショートカット削除
            string startMenuPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk");
            string desktopPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{AppName}.lnk");
            TryDeleteFile(startMenuPath);
            TryDeleteFile(desktopPath);

            // 自分自身のフォルダを終了後に遅延削除
            string? exePath = Environment.ProcessPath;
            string? installDir = string.IsNullOrEmpty(exePath) ? null : Path.GetDirectoryName(exePath);
            if (!string.IsNullOrEmpty(installDir) && Directory.Exists(installDir))
            {
                string cmd = $"/c ping 127.0.0.1 -n 3 > nul & rd /s /q \"{installDir}\"";
                Process.Start(new ProcessStartInfo("cmd.exe", cmd)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }

            MessageBox.Show("MacDockLauncher をアンインストールしました。", "アンインストール完了", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"アンインストール中にエラーが発生しました。\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void RegisterUninstaller(string installDir, string targetExe)
    {
        using RegistryKey? key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath);
        if (key is null)
        {
            return;
        }

        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", MacDockLauncher.Services.UpdateCheckService.GetCurrentVersionString());
        key.SetValue("Publisher", "MacDockLauncher");
        key.SetValue("InstallLocation", installDir);
        key.SetValue("DisplayIcon", targetExe);
        key.SetValue("UninstallString", $"\"{targetExe}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void CopyCompanionRuntimeFiles(string sourceDir, string targetDir, string setupExeName)
    {
        foreach (string file in Directory.EnumerateFiles(sourceDir))
        {
            string name = Path.GetFileName(file);
            if (name.Equals(setupExeName, StringComparison.OrdinalIgnoreCase) ||
                name.Equals("MacDockLauncher.exe", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("dock_config.json", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext is ".dll" or ".json" or ".xml" or ".dat" or ".ico" or ".png" or ".html")
            {
                File.Copy(file, Path.Combine(targetDir, name), overwrite: true);
            }
        }

        foreach (string subDir in Directory.EnumerateDirectories(sourceDir))
        {
            string subName = Path.GetFileName(subDir);
            if (string.IsNullOrWhiteSpace(subName))
            {
                continue;
            }

            string dstSubDir = Path.Combine(targetDir, subName);
            Directory.CreateDirectory(dstSubDir);
            foreach (string file in Directory.EnumerateFiles(subDir, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(subDir, file);
                string dst = Path.Combine(dstSubDir, rel);
                string? dstParent = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dstParent))
                {
                    Directory.CreateDirectory(dstParent);
                }
                File.Copy(file, dst, overwrite: true);
            }
        }
    }

    private static void StopOtherInstances()
    {
        int selfPid = Environment.ProcessId;
        foreach (Process p in Process.GetProcessesByName(AppName))
        {
            try
            {
                if (p.Id != selfPid)
                {
                    p.Kill();
                    p.WaitForExit(3000);
                }
            }
            catch
            {
                // 終了済みは無視
            }
            finally
            {
                p.Dispose();
            }
        }
        Thread.Sleep(250);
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

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string description)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(targetPath);
            link.SetWorkingDirectory(workingDir);
            link.SetDescription(description);
            ((IPersistFile)link).Save(shortcutPath, false);
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}

