using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace XicarusJei;

public sealed class Bundles
{
    public const int Common = 60;
    readonly record struct One(uint Crc, string[] Needs);
    readonly Dictionary<string, One> all = new(StringComparer.OrdinalIgnoreCase); readonly Dictionary<string, int> users = new(StringComparer.OrdinalIgnoreCase); readonly Dictionary<string, string> marks = new(StringComparer.OrdinalIgnoreCase);
    public int Count => all.Count;
    public static Bundles Read(byte[] json)
    {
        var b = new Bundles(); using var d = JsonDocument.Parse(json);
        foreach (var e in d.RootElement.EnumerateObject()) b.Add(e.Name, e.Value.TryGetProperty("Crc", out var c) && c.TryGetUInt32(out var crc) ? crc : 0, e.Value.TryGetProperty("Dependencies", out var n) && n.ValueKind == JsonValueKind.Array ? n.EnumerateArray().Select(x => x.GetString()).Where(x => x != null).ToArray() : Array.Empty<string>());
        return b;
    }
    public void Add(string name, uint crc, string[] needs)
    {
        if (all.TryGetValue(name, out var old)) foreach (var n in old.Needs) users[n]--; all[name] = new One(crc, needs ?? Array.Empty<string>()); foreach (var n in all[name].Needs) users[n] = users.GetValueOrDefault(n) + 1; marks.Clear();
    }
    public bool Has(string name) => !string.IsNullOrEmpty(name) && all.ContainsKey(name);
    public uint Crc(string name) => name != null && all.TryGetValue(name, out var o) ? o.Crc : 0;
    readonly Dictionary<string,string> revisions=new(StringComparer.OrdinalIgnoreCase);
    internal void SetMarks(IReadOnlyDictionary<string,string> stamps)
    {
        revisions.Clear();
        if(stamps!=null)
            foreach(var pair in stamps)
                if(!string.IsNullOrEmpty(pair.Key) && !string.IsNullOrEmpty(pair.Value)) revisions[pair.Key]=pair.Value;
        marks.Clear();
    }
    string Part(string path,uint crc)
    {
        string revision=crc==0?revisions.GetValueOrDefault(path):null;
        return path.ToLowerInvariant()+"="+(revision??crc.ToString("x8"));
    }
    public string Mark(string name)
    {
        if(string.IsNullOrEmpty(name))return "";
        if(marks.TryGetValue(name,out var m))return m;
        if(!all.TryGetValue(name,out var main))return marks[name]=Part(name,0)+" ?";
        var seen=new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var open=new Stack<string>(main.Needs);
        while(open.Count>0)
        {
            var dep=open.Pop();
            if(string.IsNullOrEmpty(dep) || seen.ContainsKey(dep) || string.Equals(dep,name,StringComparison.OrdinalIgnoreCase))continue;
            if(!all.TryGetValue(dep,out var info))
            {
                if(revisions.ContainsKey(dep)) seen[dep]=Part(dep,0);
                continue;
            }
            if(users.GetValueOrDefault(dep)>Common && !revisions.ContainsKey(dep))continue;
            seen[dep]=Part(dep,info.Crc);
            foreach(var child in info.Needs)open.Push(child);
        }
        return marks[name]=Part(name,main.Crc)+" "+string.Join(" ",seen.Values);
    }
}
