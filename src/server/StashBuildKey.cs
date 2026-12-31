#nullable enable
using System;
using System.Collections.Generic;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace XicarusJei;

internal static partial class StashBuildKey
{
    // Only already checked attachments belong here. Stripping feed contents is the
    // responsibility of Strip, which knows the slot definitions on the authority.
    internal static List<PresetNode> Nodes(IReadOnlyList<Item> items)
    {
        if (items is not { Count: > 0 and <= 500 })
            throw new FormatException("Invalid preset size");
        var lookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < items.Count; i++)
        {
            var row = items[i];
            if (row == null || row.Id.IsEmpty || !lookup.TryAdd(row.Id.ToString(), i))
                throw new FormatException("Duplicate preset part");
        }

        var nodes = new List<PresetNode>(items.Count);
        foreach (var row in items)
        {
            int parent = -1;
            if (!string.IsNullOrEmpty(row.ParentId) && !lookup.TryGetValue(row.ParentId, out parent))
                throw new FormatException("Detached preset part " + row.Template);
            nodes.Add(new PresetNode
            {
                Template = row.Template.ToString(),
                Parent = parent,
                Slot = parent < 0 ? "" : row.SlotId ?? ""
            });
        }

        return PresetNodes.Order(nodes);
    }

    internal static string? Of(IReadOnlyList<Item> items)
    {
        try
        {
            return PresetNodes.Key(Nodes(items));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
