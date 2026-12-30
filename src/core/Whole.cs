using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

public sealed class Part { public string Id, Template, Name = ""; public int Count = 1; public bool Gun; public string[] Never = Array.Empty<string>(); public readonly List<Hole> Holes = new(); }
public sealed class Hole { public string Name = ""; public bool Needed; public int Max = 1, Least; public readonly List<(Part part, bool fits)> In = new(); }

public static class Whole
{
    const int Most = 500;
    public static string Wrong(Part root)
    {
        if (root == null) return "The item could not be made"; var ids = new HashSet<string>(); var all = new List<Part>(); var open = new Stack<(Part part, bool gun)>(); open.Push((root, false));
        while (open.Count > 0)
        {
            var (p, gun) = open.Pop(); if (p == null || string.IsNullOrEmpty(p.Id) || string.IsNullOrEmpty(p.Template)) return "One part is broken";
            if (!ids.Add(p.Id)) return $"{p.Name} is in it twice"; all.Add(p); if (all.Count > Most) return "Too many parts"; if (p.Count < 1) return $"{p.Name} has a wrong count of {p.Count}"; gun |= p.Gun;
            foreach (var h in p.Holes)
            {
                if (gun && h.Needed && h.In.Count == 0) return $"{h.Name} is missing"; if (h.In.Sum(i => (long)(i.part?.Count ?? 0)) > h.Max) return $"Too much in {h.Name}";
                if (h.In.Sum(i => (long)(i.part?.Count ?? 0)) < h.Least) return $"{p.Name} is not full";
                foreach (var (part, fits) in h.In) { if (!fits) return $"{part?.Name} does not fit into {h.Name}"; open.Push((part, gun)); }
            }
        }
        foreach (var p in all) foreach (var n in p.Never) if (all.FirstOrDefault(o => !ReferenceEquals(o, p) && o.Template == n) is { } other) return $"{p.Name} and {other.Name} do not go together";
        return null;
    }

    public static string Round(IEnumerable<string> inside, string usual, IEnumerable<string> others, Func<string, bool> magazine, Func<string, bool> chamber)
    {
        foreach (var r in inside.Append(usual).Concat(others)) if (!string.IsNullOrEmpty(r) && magazine(r) && chamber(r)) return r; return null;
    }
}
