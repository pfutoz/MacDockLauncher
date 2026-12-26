using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// Dockの設定ファイル（dock_config.json）の読み書き・エクスポート・インポートを担当する係やで。
/// <para>
/// ポータブル運用しやすいように、EXEと同じフォルダに書き込めるならそこへ保存するで。
/// Program Files みたいに書き込まれへん場所に置かれたときは、空気読んで %AppData%\MacDockLauncher\ へ逃がす仕様や！
/// </para>
/// </summary>
public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string ConfigPath { get; }

    public ConfigService(string? customConfigPath = null)
    {
        ConfigPath = string.IsNullOrWhiteSpace(customConfigPath)
            ? ResolveDefaultConfigPath()
            : customConfigPath;
    }

    public DockConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                DockConfig? config = JsonSerializer.Deserialize<DockConfig>(json, JsonOptions);
                if (config is not null)
                {
                    Normalize(config);
                    return config;
                }
            }
        }
        catch
        {
            // 破損時は安全にデフォルト設定へフォールバック
        }

        DockConfig defaultConfig = CreateDefaultConfig();
        Save(defaultConfig);
        return defaultConfig;
    }

    public void Save(DockConfig config)
    {
        Normalize(config);
        string? dir = Path.GetDirectoryName(ConfigPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(ConfigPath, json);
    }

    public void ExportTo(string filePath, DockConfig config)
    {
        Normalize(config);
        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(filePath, json);
    }

    public DockConfig ImportFrom(string filePath)
    {
        string json = File.ReadAllText(filePath);
        DockConfig? config = JsonSerializer.Deserialize<DockConfig>(json, JsonOptions);
        if (config is null)
        {
            throw new InvalidDataException("設定JSONの解析に失敗しました。");
        }

        Normalize(config);
        return config;
    }

    public static DockConfig CreateDefaultConfig()
    {
        return new DockConfig
        {
            Edge = DockEdge.Top,
            MonitorIndex = 0,
            BaseIconSize = 48.0,
            MaxMagnification = 1.65,
            EnableMagnification = true,
            ShowDelayMs = 120,
            HideDelayMs = 420,
            AlwaysVisible = false,
            Theme = DockTheme.DarkGlass,
            BackgroundOpacity = 0.75,
            ShowStartButton = true,
            ShowWindowsSettings = true,
            ShowRecycleBin = true,
            ShowRecentStack = true,
            ShowSystemTray = true,
            RecentMaxCount = 12,
            Items = DefaultPresetService.BuildDefaultItems()
        };
    }

    private static void Normalize(DockConfig config)
    {
        config.BaseIconSize = Math.Clamp(config.BaseIconSize, 28.0, 96.0);
        config.MaxMagnification = Math.Clamp(config.MaxMagnification, 1.0, 4.5);
        config.ShowDelayMs = Math.Clamp(config.ShowDelayMs, 0, 2000);
        config.HideDelayMs = Math.Clamp(config.HideDelayMs, 50, 5000);
        config.BackgroundOpacity = Math.Clamp(config.BackgroundOpacity, 0.25, 0.98);
        config.RecentMaxCount = Math.Clamp(config.RecentMaxCount, 4, 30);
        config.Items ??= new List<DockItem>();
        foreach (DockItem item in config.Items)
        {
            NormalizeItem(item);
        }
    }

    private static void NormalizeItem(DockItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Id))
        {
            item.Id = Guid.NewGuid().ToString("N");
        }
        item.Children ??= new List<DockItem>();
        foreach (DockItem child in item.Children)
        {
            NormalizeItem(child);
        }
    }

    public static bool ShouldUseAppDataForBaseDir(string? baseDir)
    {
        if (string.IsNullOrWhiteSpace(baseDir))
        {
            return true;
        }

        string normalized = Path.GetFullPath(baseDir).TrimEnd('\\') + "\\";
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

    private static string ResolveDefaultConfigPath()
    {
        string baseDir = AppContext.BaseDirectory;
        string appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MacDockLauncher",
            "dock_config.json");

        // Program Files 配下にインストールされている場合は、管理者権限での起動時も含め
        // 常に %AppData%\MacDockLauncher\dock_config.json を使用する（アップデート直後の初期化防止）
        if (ShouldUseAppDataForBaseDir(baseDir))
        {
            return appDataPath;
        }

        string portablePath = Path.Combine(baseDir, "dock_config.json");
        try
        {
            // 実行フォルダが書き込み可能ならポータブル配置を使用
            string probe = Path.Combine(baseDir, ".write_test_" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return portablePath;
        }
        catch
        {
            return appDataPath;
        }
    }
}

