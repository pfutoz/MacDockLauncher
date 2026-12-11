using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// Dock設定ファイル（dock_config.json）の読み込み・保存・エクスポート・インポートを担うサービスです。
/// <para>
/// ポータブル運用を優先し、実行ファイルと同じフォルダに書き込み可能であれば同フォルダに保存します。
/// Program Files等の書き込み不可領域では自動的に %AppData%\MacDockLauncher\dock_config.json へフォールバックします。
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
            ShowRecentStack = true,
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

    private static string ResolveDefaultConfigPath()
    {
        string baseDir = AppContext.BaseDirectory;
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
            string appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MacDockLauncher");
            return Path.Combine(appData, "dock_config.json");
        }
    }
}

