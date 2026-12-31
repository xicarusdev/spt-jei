// Is the thing that is about to be given a whole thing? Looks at the finished item part by part.
using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

// one part of a built item and the places in it
public sealed class Part
{
    public string Id, Template, Name = "";
    public int Count = 1;
    public bool Gun;
    public string[] Never = Array.Empty<string>();
    public readonly List<Hole> Holes = new();
}

// a slot, a chamber or the inside of a magazine or a box. Max: how many go in. Least: how many have to be in it
public sealed class Hole
{
    public string Name = "";
    public bool Needed;
    public int Max = 1, Least;
    public readonly List<(Part part, bool fits)> In = new();
}

public static class Whole
{
    const int Most = 500;
    // null: whole. Else what is wrong with it
    public static string Wrong(Part root)
    {
        if (root == null)
            return "The item could not be made";
        var ids = new HashSet<string>();
        var all = new List<Part>();
        var open = new Stack<(Part part, bool gun)>();
        open.Push((root, false));
        while (open.Count > 0)
        {
            var(partP, gun) = open.Pop();
            if (partP == null || string.IsNullOrEmpty(partP.Id) || string.IsNullOrEmpty(partP.Template))
                return "One part is broken";
            if (!ids.Add(partP.Id))
                return $"{partP.Name} is in it twice";
            all.Add(partP);
            if (all.Count > Most)
                return "Too many parts";
            if (partP.Count < 1)
                return $"{partP.Name} has a wrong count of {partP.Count}";
            gun |= partP.Gun;
            foreach (var hole in partP.Holes)
            {
                if (gun && hole.Needed && hole.In.Count == 0)
                    return $"{hole.Name} is missing";
                if (hole.In.Sum(i => (long)(i.part?.Count ?? 0)) > hole.Max)
                    return $"Too much in {hole.Name}";
                if (hole.In.Sum(i => (long)(i.part?.Count ?? 0)) < hole.Least)
                    return $"{partP.Name} is not full";
                foreach (var(part, fits)in hole.In)
                {
                    if (!fits)
                        return $"{part?.Name} does not fit into {hole.Name}";
                    open.Push((part, gun));
                }
            }
        }

        foreach (var p in all)
            foreach (var n in p.Never)
                if (all.FirstOrDefault(o => !ReferenceEquals(o, p) && o.Template == n)is { } other)
                    return $"{p.Name} and {other.Name} do not go together";
        return null;
    }

    // the round for a gun or a magazine: what is in it already, else the usual one, else the first that goes both into the
    // magazine and into the chamber. null: none does
    public static string Round(
        IEnumerable<string> inside,
        string usual,
        IEnumerable<string> others,
        Func<string, bool> magazine,
        Func<string, bool> chamber)
    {
        foreach (var text in inside.Append(usual).Concat(others))
            if (!string.IsNullOrEmpty(text) && magazine(text) && chamber(text))
                return text;
        return null;
    }
}
