#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XicarusJei;

// Slot layout remains book v1. A cache hit for the same template may stay visible
// while its independent render signature is checked or a replacement is being drawn.
internal static class PhotoKey
{
    internal static bool Visible(Leaf leaf, string id, int perPage, int uploadedPages)
        => leaf != null
            && !leaf.None
            && leaf.W > 0
            && leaf.H > 0
            && leaf.Slot >= 0
            && perPage > 0
            && !string.IsNullOrEmpty(id)
            && string.Equals(leaf.Id, id, StringComparison.Ordinal)
            && leaf.Slot / perPage < uploadedPages;

    internal static UInt128 Of(string template, int width, int height, IEnumerable<(string tpl, string slot, string mark)> parts)
    {
        if (string.IsNullOrEmpty(template) || width <= 0 || height <= 0 || parts == null)
            throw new ArgumentException("Missing picture identity");
        var fields = new List<string>
        {
            "3",
            template,
            width.ToString(CultureInfo.InvariantCulture),
            height.ToString(CultureInfo.InvariantCulture)
        };
        // A refresh, a different registration order or another mod changing its DLL
        // must not invalidate unrelated pictures.
        foreach (var entry in parts.OrderBy(p => p.slot, StringComparer.Ordinal).ThenBy(p => p.tpl, StringComparer.Ordinal).ThenBy(
            p => p.mark,
            StringComparer.Ordinal))
        {
            fields.Add(entry.tpl ?? "");
            fields.Add(entry.slot ?? "");
            fields.Add(entry.mark ?? "");
        }

        return Mark.Of(fields);
    }
}
