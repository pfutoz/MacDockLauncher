using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace MacDockLauncher.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DockItemType
{
    App,
    Folder,
    Url,
    Separator,
    Group
}

public sealed class DockItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DockItemType Type { get; set; } = DockItemType.App;
    public string Title { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public bool RunAsAdmin { get; set; }
    public string CustomIconPath { get; set; } = string.Empty;
    public List<DockItem> Children { get; set; } = new();

    public DockItem Clone() => new()
    {
        Id = Id,
        Type = Type,
        Title = Title,
        TargetPath = TargetPath,
        Arguments = Arguments,
        WorkingDirectory = WorkingDirectory,
        RunAsAdmin = RunAsAdmin,
        CustomIconPath = CustomIconPath,
        Children = Children?.Select(c => c.Clone()).ToList() ?? new List<DockItem>()
    };
}
