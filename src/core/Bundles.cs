// The list of the model files: whether a model is there at all, and a mark that changes when it or something it is made of
// changes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace XicarusJei;

public sealed class Bundles
{
    // a file that so many others use (shaders, common textures) says nothing about one item: it changes with every update of the
    // game
    public const int Common = 60;
    readonly record struct One(uint Crc, string[] Needs);
    readonly Dictionary<string, One> all = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> users = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> marks = new(StringComparer.OrdinalIgnoreCase);
    public int Count => all.Count;

    // the game's own list, StreamingAssets/Windows/Windows.json
    public static Bundles Read(byte[] json)
    {
        var bundles = new Bundles();
        using var jsonDocument = JsonDocument.Parse(json);
        foreach (var jsonProperty in jsonDocument.RootElement.EnumerateObject())
            bundles.Add(
                jsonProperty.Name,
                jsonProperty.Value.TryGetProperty("Crc", out var jsonElement) && jsonElement.TryGetUInt32(out var crc) ? crc : 0,
                jsonProperty.Value.TryGetProperty("Dependencies", out var jsonElementN)
                    && jsonElementN.ValueKind == JsonValueKind.Array
                    ? jsonElementN.EnumerateArray().Select(x => x.GetString()).Where(x => x != null).ToArray()
                    : Array.Empty<string>());
        return bundles;
    }

    // what a mod brings. A name that is there already is replaced
    public void Add(string name, uint crc, string[] needs)
    {
        if (all.TryGetValue(name, out var old))
            foreach (var nameN in old.Needs)
                users[nameN]--;
        all[name] = new One(crc, needs ?? Array.Empty<string>());
        foreach (var nameN in all[name].Needs)
            users[nameN] = users.GetValueOrDefault(nameN) + 1;
        marks.Clear();
    }

    public bool Has(string name) => !string.IsNullOrEmpty(name) && all.ContainsKey(name);
    public uint Crc(string name) => name != null && all.TryGetValue(name, out var one) ? one.Crc : 0;
    // itself and what it is made of
    readonly Dictionary<string, string> revisions = new(StringComparer.OrdinalIgnoreCase);
    internal void SetMarks(IReadOnlyDictionary<string, string> stamps)
    {
        revisions.Clear();
        if (stamps != null)
            foreach (var pair in stamps)
                if (!string.IsNullOrEmpty(pair.Key) && !string.IsNullOrEmpty(pair.Value))
                    revisions[pair.Key] = pair.Value;
        marks.Clear();
    }

    string Part(string path, uint crc)
    {
        // The SPT registration contains size, modified time and the server CRC even
        // when the client manifest does not supply a CRC for the modded bundle.
        string revision = crc == 0 ? revisions.GetValueOrDefault(path) : null;
        return path.ToLowerInvariant() + "=" + (revision ?? crc.ToString("x8"));
    }

    public string Mark(string name)
    {
        if (string.IsNullOrEmpty(name))
            return "";
        if (marks.TryGetValue(name, out var text))
            return text;
        if (!all.TryGetValue(name, out var main))
            return marks[name] = Part(name, 0) + " ?";
        var seen = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var open = new Stack<string>(main.Needs);
        while (open.Count > 0)
        {
            var dep = open.Pop();
            if (string.IsNullOrEmpty(dep) || seen.ContainsKey(dep) || string.Equals(dep, name, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!all.TryGetValue(dep, out var info))
            {
                if (revisions.ContainsKey(dep))
                    seen[dep] = Part(dep, 0);
                continue;
            }

            if (users.GetValueOrDefault(dep) > Common && !revisions.ContainsKey(dep))
                continue;
            seen[dep] = Part(dep, info.Crc);
            foreach (var child in info.Needs)
                open.Push(child);
        }

        return marks[name] = Part(name, main.Crc) + " " + string.Join(" ", seen.Values);
    }
}
