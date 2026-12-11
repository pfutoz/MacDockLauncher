using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace MacDockLauncher.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DockEdge
{
    Top,
    Bottom,
    Left,
    Right
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DockTheme
{
    DarkGlass,
    LightGlass
}

public sealed class DockConfig
{
    public DockEdge Edge { get; set; } = DockEdge.Top;
    public int MonitorIndex { get; set; } = 0;
    public double BaseIconSize { get; set; } = 48.0;
    public double MaxMagnification { get; set; } = 1.65;
    public bool EnableMagnification { get; set; } = true;
    public int ShowDelayMs { get; set; } = 120;
    public int HideDelayMs { get; set; } = 420;
    public bool AlwaysVisible { get; set; } = false;
    public DockTheme Theme { get; set; } = DockTheme.DarkGlass;
    public double BackgroundOpacity { get; set; } = 0.72;
    public bool ShowRecentStack { get; set; } = true;
    public int RecentMaxCount { get; set; } = 12;
    public List<DockItem> Items { get; set; } = new();
}

