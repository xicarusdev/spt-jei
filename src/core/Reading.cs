using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

public interface ITemplate
{
    string Id { get; } string Name { get; } string Short { get; } string Inner { get; }
    IEnumerable<string> Up { get; }
    int Wide { get; } int High { get; } float Weight { get; } bool Quest { get; } bool Model { get; }
    bool CanSell { get; } uint Tint { get; } bool Loads { get; }
    object Build { get; } (int wide, int high) SizeOf(object build); float WeightOf(object build);
    string[] PartsOf(object build);
}

public sealed class Reading
{
    public const string Builds = "standard build"; const int Shown = 5;
    sealed class Gap { public int Count; public string Why; public readonly List<string> Ids = new(); }
    readonly SortedDictionary<string, Gap> gaps = new(StringComparer.Ordinal); readonly HashSet<string> items = new();
    public int Empty(string field) => gaps.TryGetValue(field, out var g) ? g.Count : 0;
    public int Gaps => items.Count;
    public IEnumerable<string> Lines() => gaps.Select(g => $"{g.Key} empty for {g.Value.Count} {(g.Value.Count == 1 ? "item" : "items")}: {string.Join(", ", g.Value.Ids)}{(g.Value.Count > Shown ? ", ..." : "")}{(g.Value.Why == null ? "" : $" ({g.Value.Why})")}");

    void Missing(string id, string field, Exception e)
    {
        if (!gaps.TryGetValue(field, out var g)) gaps[field] = g = new(); g.Count++; g.Why ??= Short(e); items.Add(id); if (g.Ids.Count < Shown) g.Ids.Add(id);
    }
    public static string Short(Exception e) { if (e == null) return null; var line = (e.Message ?? "").Split('\n')[0].Trim(); return line.Length == 0 ? e.GetType().Name : line; }

    T Get<T>(string id, string field, Func<T> get, T other)
    {
        try { var v = get(); if (v != null) return v; Missing(id, field, null); } catch (Exception e) { Missing(id, field, e); } return other;
    }

    public ItemFact Read(ITemplate t)
    {
        var id = Get("?", "id", () => t.Id, ""); if (id.Length == 0) return null;
        var up = new List<string>(); Get(id, "parents", () => { foreach (var u in t.Up) { if (string.IsNullOrEmpty(u) || up.Count>=64 || up.Contains(u)) return null; up.Add(u); } return up.Count > 0 ? up : null; }, up);
        var f = new ItemFact { Id = id, Up = up.ToArray(), Quest = Get(id, "quest mark", () => t.Quest, false), Model = Get(id, "model", () => t.Model, true) };
        f.Wide = Get<int?>(id, "width", () => t.Wide is > 0 and var w ? w : null, 1).Value; f.High = Get<int?>(id, "height", () => t.High is > 0 and var h ? h : null, 1).Value; f.Weight = Get(id, "weight", () => t.Weight, 0f);
        f.Short = Get(id, "short name", () => t.Short, null); f.Name = Get(id, "name", () => t.Name, null);
        f.CanSell = Get(id, "flea mark", () => t.CanSell, true); f.Tint = Get(id, "color", () => t.Tint, f.Tint); f.Broken = !Get(id, "model file", () => t.Loads, true);
        bool MissingText(string s)=>string.IsNullOrWhiteSpace(s) || s==id+" Name" || s==id+" ShortName" || s.StartsWith("!!!",StringComparison.Ordinal);
        if (MissingText(f.Short)) f.Short=null;
        if (MissingText(f.Name)) { string inner = null; try { inner = t.Inner; } catch { } f.Name = new[] { f.Short, inner }.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "? " + id; }
        f.Short ??= f.Name;
        if (!float.IsFinite(f.Weight) || f.Weight<0) f.Weight=0;
        if (f.Quest || !up.Contains(Items.Kinds[0].classes[0])) return f; var build = Get(id, Builds, () => t.Build, null); if (build == null) return f;
        var size = Get<(int wide, int high)?>(id, "size of the standard build", () => t.SizeOf(build) is { wide: > 0, high: > 0 } s ? s : null, (f.Wide, f.High)).Value; f.Wide = size.wide; f.High = size.high;
        f.Weight = Get(id, "weight of the standard build", () => t.WeightOf(build), f.Weight);
        if (!float.IsFinite(f.Weight) || f.Weight<0) f.Weight=0; f.Parts = Get(id, "parts of the standard build", () => t.PartsOf(build), null); return f;
    }
}

public sealed class Waiting
{
    string read; bool whole;
    public bool Go(string data, Func<bool> there, bool looked)
    {
        var same = data == read; if (same && whole) return false;
        var full = there(); if (!full && (same || !looked)) return false;
        read = data; whole = full; return true;
    }
    public bool Waits(string data) => data != read;
}
