#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XicarusJei;

internal static class PhotoKey
{
    internal static bool Visible(Leaf leaf,string id,int perPage,int uploadedPages) =>
        leaf!=null && !leaf.None && leaf.W>0 && leaf.H>0 && leaf.Slot>=0 && perPage>0 &&
        !string.IsNullOrEmpty(id) && string.Equals(leaf.Id,id,StringComparison.Ordinal) &&
        leaf.Slot/perPage<uploadedPages;

    internal static UInt128 Of(string template,int width,int height,
        IEnumerable<(string tpl,string slot,string mark)> parts)
    {
        if (string.IsNullOrEmpty(template) || width<=0 || height<=0 || parts==null)
            throw new ArgumentException("Missing picture identity");
        var fields=new List<string>{"3",template,width.ToString(CultureInfo.InvariantCulture),height.ToString(CultureInfo.InvariantCulture)};
        foreach(var p in parts.OrderBy(p=>p.slot,StringComparer.Ordinal)
            .ThenBy(p=>p.tpl,StringComparer.Ordinal).ThenBy(p=>p.mark,StringComparer.Ordinal))
        {
            fields.Add(p.tpl??"");
            fields.Add(p.slot??"");
            fields.Add(p.mark??"");
        }
        return Mark.Of(fields);
    }
}
