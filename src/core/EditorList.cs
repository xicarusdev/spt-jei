#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace XicarusJei;

public sealed class EditorRow
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Root { get; set; }
    public string Error { get; set; }
    public string Key { get; set; }
    public string[] Parts { get; set; }
}

public sealed class EditorList
{
    public int Version { get; set; }
    public List<EditorRow> Items { get; set; } = new();

    internal static EditorList Parse(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 16777216)
            throw new FormatException("No saved build response");
        var list = JsonSerializer.Deserialize<EditorList>(value);
        if (list?.Version != 1 || list.Items is not { Count: <= 4096 })
            throw new FormatException("Saved builds unavailable");
        var seen = new HashSet<string>();
        foreach (var row in list.Items)
        {
            if (row == null || !PresetNodes.Id(row.Id) || !seen.Add(row.Id) || row.Name?.Length > 140 || row.Error?.Length > 300)
                throw new FormatException("Invalid saved build");
            if (!string.IsNullOrEmpty(row.Error))
                continue;
            if (!PresetNodes.Id(row.Root)
                || row.Key is not { Length: 64 }
                || !row.Key.All(Uri.IsHexDigit)
                || row.Parts is not { Length: > 0 and <= 500 }
                || row.Parts.Any(p => !PresetNodes.Id(p))
                || !row.Parts.Contains(row.Root))
                throw new FormatException("Invalid saved build parts");
        }

        return list;
    }
}
