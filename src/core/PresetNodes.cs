#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace XicarusJei;

public sealed class PresetNode
{
    [JsonPropertyName("t")]
    public string Template { get; set; } = "";

    [JsonPropertyName("p")]
    public int Parent { get; set; }

    [JsonPropertyName("s")]
    public string Slot { get; set; } = "";
}

// Canonical identity ignores fresh item IDs and row order. A slot change, a replacement
// deep in the tree or a different parent must invalidate an old picture and a pending grant.
internal static class PresetNodes
{
    internal static bool Id(string? value)
        => value is { Length: 24 }
            && value != "000000000000000000000000"
            && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    internal static List<PresetNode> Order(IReadOnlyList<PresetNode> raw)
    {
        if (raw is not { Count: > 0 and <= 500 })
            throw Reasons.Broken("Invalid preset size");
        var children = new List<int>? [raw.Count];
        int root = -1;
        for (int i = 0; i < raw.Count; ++i)
        {
            var node = raw[i];
            if (node == null || !Id(node.Template))
                throw Reasons.Broken("Invalid preset part");
            if (node.Parent == -1)
            {
                if (root != -1 || !string.IsNullOrEmpty(node.Slot))
                    throw Reasons.Broken("Invalid preset root");
                root = i;
                continue;
            }

            if (node.Parent < 0
                || node.Parent >= raw.Count
                || node.Parent == i
                || node.Slot is not { Length: > 0 and <= 128 }
                || node.Slot.Any(c => char.IsControl(c) || char.IsSurrogate(c))
                || string.IsNullOrWhiteSpace(node.Slot))
                throw Reasons.Broken("Invalid slot on " + node.Template);
            var list = children[node.Parent] ??= new();
            if (list.Any(j => string.Equals(raw[j].Slot, node.Slot, StringComparison.OrdinalIgnoreCase)))
                throw Reasons.Broken("Duplicate slot " + node.Slot);
            list.Add(i);
        }

        if (root < 0)
            throw Reasons.Broken("Missing preset root");
        var ordered = new List<PresetNode>(raw.Count);
        void Visit(int index, int parent, int depth)
        {
            if (depth > 30)
                throw Reasons.Broken("Deep preset tree");
            var source = raw[index];
            int at = ordered.Count;
            ordered.Add(new PresetNode { Template = source.Template, Slot = source.Slot ?? "", Parent = parent });
            if (children[index] is not { } list)
                return;
            list.Sort((x, y) => string.CompareOrdinal(raw[x].Slot, raw[y].Slot));
            foreach (var child in list)
                Visit(child, at, depth + 1);
        }

        Visit(root, -1, 0);
        if (ordered.Count != raw.Count)
            throw Reasons.Broken("Disconnected preset");
        return ordered;
    }

    internal static string Key(IReadOnlyList<PresetNode> raw)
    {
        var ordered = Order(raw);
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, System.Text.Encoding.UTF8, true);
        writer.Write("JEI.Attachments.1");
        writer.Write(ordered.Count);
        foreach (var presetNode in ordered)
        {
            writer.Write(presetNode.Template);
            writer.Write(presetNode.Parent);
            writer.Write(presetNode.Slot);
        }

        writer.Flush();
        return Convert.ToHexStringLower(SHA256.HashData(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length))));
    }
}
