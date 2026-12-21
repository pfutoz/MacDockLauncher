using System;
using System.Collections.Generic;
using System.Linq;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// グループ内の子アイコンを指定されたソート方法（手動・名前昇順・名前降順・種類別）で並び替える係やで。
/// </summary>
public static class GroupItemSorter
{
    public static List<DockItem> Sort(IReadOnlyList<DockItem>? items, GroupSortOrder order)
    {
        if (items is null || items.Count == 0)
        {
            return new List<DockItem>();
        }

        return order switch
        {
            GroupSortOrder.NameAsc => items
                .OrderBy(i => i.Title ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            GroupSortOrder.NameDesc => items
                .OrderByDescending(i => i.Title ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            GroupSortOrder.TypeThenName => items
                .OrderBy(GetTypeRank)
                .ThenBy(i => i.Title ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            _ => items.ToList()
        };
    }

    private static int GetTypeRank(DockItem item) => item.Type switch
    {
        DockItemType.App => 0,
        DockItemType.Folder => 1,
        DockItemType.Url => 2,
        DockItemType.Group => 3,
        _ => 4
    };
}
