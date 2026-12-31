#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace XicarusJei;

// The catalog owns plain data. Never use a template ID to look up a particular weapon build.
internal sealed class BuildIndex
{
    internal const string Mine = "mine";
    readonly Dictionary<string, Entry> roots;
    readonly Dictionary<string, ItemFact> info;
    readonly HashSet<string> blocked;
    readonly Dictionary<string, LinkPreset> builds = new();
    readonly Dictionary<string, Entry> art = new();
    readonly Dictionary<string, Entry> tiles = new();
    readonly Dictionary<string, List<Entry>> menus = new();
    readonly List<Entry> entries = new();
    internal IReadOnlyList<Entry> Entries => entries;

    // what is behind "This preset does not work", for the log
    internal readonly List<string> Faults = new();
    internal Entry Picture(string image) => image == null ? null : art.GetValueOrDefault(image);
    internal Entry Tile(string id, bool own) => tiles.GetValueOrDefault(Key(id, own));
    internal static string Key(string id, bool own) => (own ? "mine:" : "preset:") + id;
    internal IReadOnlyList<Entry> For(string root)
        => root != null && menus.TryGetValue(root, out var rows) ? rows : Array.Empty<Entry>();
    internal LinkPreset Find(Entry tile)
    {
        if (tile?.BuildId == null
            || tile.Broken
            || !tiles.TryGetValue(tile.Key, out var current)
            || current.Broken
            || current.BuildKey != tile.BuildKey
            || current.Id != tile.Id)
            return null;
        return builds[tile.Key];
    }

    internal Entry Match(Wish wish)
    {
        if (wish?.BuildId == null || wish.Copy != null)
            return null;
        var tile = Tile(wish.BuildId, wish.OwnBuild);
        return tile != null && !tile.Broken && tile.Id == wish.Id && tile.BuildKey == wish.BuildKey ? tile : null;
    }

    public BuildIndex(IEnumerable<Entry> basic, Dictionary<string, ItemFact> facts, LinkData links, IEnumerable<LinkPreset> saved)
    {
        roots = basic.Where(x => x.Kind == "item" && x.BuildId == null).GroupBy(x => x.Id).ToDictionary(
            g => g.Key,
            g => g.First());
        info = facts;
        blocked = links?.Unsafe ?? new();
        foreach (var local in saved ?? Enumerable.Empty<LinkPreset>())
            Add(local, true);
        foreach (var preset in (links?.Presets ?? new()).Concat(links?.InvalidPresets ?? new()))
            if (preset != null
                && !string.IsNullOrEmpty(preset.Root)
                && (roots.GetValueOrDefault(preset.Root)?.Group == "gun" || preset.Nodes?.Count > 0))
                Add(preset, false);
        foreach (var list in menus.Values)
            list.Sort((a, b) => a.OwnBuild != b.OwnBuild
                ? b.OwnBuild.CompareTo(a.OwnBuild)
                : a.Broken != b.Broken
                    ? a.Broken.CompareTo(b.Broken)
                    : !a.OwnBuild && builds[a.Key].Default != builds[b.Key].Default
                        ? builds[b.Key].Default.CompareTo(builds[a.Key].Default)
                        : ByLabel(a, b));
    }

    static int ByLabel(Entry a, Entry b)
    {
        var order = StringComparer.OrdinalIgnoreCase.Compare(a.Short, b.Short);
        return order != 0 ? order : StringComparer.Ordinal.Compare(a.Key, b.Key);
    }

    static string Clean(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        var clean = new string (value.Take(200).Where(c => c != '<' && c != '>' && !char.IsControl(c)).ToArray());
        if (clean.Length > 0 && char.IsHighSurrogate(clean[^1]))
            clean = clean[..^1];
        return clean.Trim();
    }

    internal string Explain(string problem) => Regex.Replace(Clean(problem), "[0-9a-f]{24}", m =>
    {
        var name = Clean(info?.GetValueOrDefault(m.Value)?.Name);
        return name.Length == 0 ? m.Value : name;
    });
    void Add(LinkPreset p, bool local)
    {
        if (p == null || !PresetNodes.Id(p.Id))
            return;
        var key = Key(p.Id, local);
        if (tiles.TryGetValue(key, out var duplicate))
        {
            duplicate.Broken = true;
            duplicate.Reason = Reasons.Preset;
            Faults.Add(key + " Duplicate build ID");
            return;
        }

        var root = p.Root ?? "";
        var basis = roots.GetValueOrDefault(root);
        string problem = Clean(p.Error);
        if (!string.IsNullOrEmpty(p.Detail))
            Faults.Add(key + " " + p.Detail);
        string fingerprint = "";
        string label = Clean(p.Name);
        if (label == "" || label == p.Id)
            label = (basis?.Short ?? "Build") + (p.Default ? " · Standard" : " · " + p.Id[^6..]);
        if (problem == "" && (basis == null || basis.Broken || basis.Group != "gun"))
            problem = "Missing weapon " + root;
        var templates = Array.Empty<string>();
        if (problem == "")
        {
            try
            {
                var nodes = PresetNodes.Order(p.Nodes);
                if (nodes[0].Template != root)
                    throw Reasons.Broken("Incorrect weapon " + root);
                templates = nodes.Select(n => n.Template).ToArray();
                if (!templates.Skip(1).Order().SequenceEqual((p.Parts ?? new()).Order()))
                    throw Reasons.Broken("Incomplete part list");
                foreach (var tpl in templates)
                {
                    if (!info.TryGetValue(tpl, out var part))
                        throw new FormatException("Missing part " + tpl);
                    if (part.Quest || part.Broken || !part.Model || blocked.Contains(tpl))
                        throw new FormatException("Cannot add part " + tpl);
                }

                fingerprint = PresetNodes.Key(nodes);
            }
            catch (FormatException bad)
            {
                problem = bad.Message;
                if (bad.InnerException != null)
                    Faults.Add(key + " " + Reasons.Detail(bad));
            }
        }

        // The 24-byte picture-book slot has a distinct non-Mongo prefix. The full
        // fingerprint is still verified for grants and the book validates the rendered key.
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(key + "|" + fingerprint));
        var image = "p" + Convert.ToHexStringLower(hash)[..23];
        if (art.TryGetValue(image, out var other))
        {
            other.Broken = true;
            other.Reason = problem = Reasons.Preset;
            Faults.Add(key + " Ambiguous picture key");
        }

        var entry = new Entry
        {
            Id = root,
            BuildId = p.Id,
            OwnBuild = local,
            BuildKey = fingerprint,
            Art = image,
            Short = label,
            Name = label + (basis == null ? "" : " · " + basis.Short),
            Group = "gun",
            Category = local ? "My builds" : "Presets",
            Mod = basis?.Mod ?? "",
            Order = local ? -2 : -1,
            Tint = basis?.Tint ?? Look.Side,
            Wide = basis?.Wide ?? 1,
            High = basis?.High ?? 1,
            Weight = basis?.Weight ?? 0,
            Parts = templates,
            Broken = problem != "",
            Reason = Explain(problem)
        };
        tiles[key] = entry;
        builds[key] = p;
        art[image] = entry;
        entries.Add(entry);
        if (!menus.TryGetValue(root, out var list))
            menus[root] = list = new();
        list.Add(entry);
    }

    internal static List<LinkPreset> MatchSaved(IEnumerable<LinkPreset> snapshot, EditorList proof)
    {
        var result = new List<LinkPreset>();
        var table = (snapshot ?? Enumerable.Empty<LinkPreset>())
            .Where(m => m != null && PresetNodes.Id(m.Id))
            .GroupBy(m => m.Id)
            .ToDictionary(g => g.Key, g => g.ToArray());
        foreach (var row in proof?.Items ?? new())
        {
            table.Remove(row.Id, out var matches);
            var client = matches is { Length: 1 } ? matches[0] : null;
            var linkPreset = new LinkPreset
            {
                Id = row.Id,
                Name = string.IsNullOrWhiteSpace(row.Name) ? client?.Name : row.Name,
                Root = row.Root ?? client?.Root ?? "",
                Own = true,
                Error = row.Error
            };
            if (string.IsNullOrEmpty(linkPreset.Error))
            {
                if (client == null)
                    (linkPreset.Error, linkPreset.Detail) = (Reasons.Preset, "Build missing in editor");
                else if (!string.IsNullOrEmpty(client.Error))
                    (linkPreset.Error, linkPreset.Detail) = (client.Error, client.Detail);
                else if (linkPreset.Root != client.Root)
                    (linkPreset.Error, linkPreset.Detail) = (Reasons.Preset, "Weapon changed " + linkPreset.Root);
                else
                    try
                    {
                        if (PresetNodes.Key(client.Nodes) != row.Key)
                        {
                            var counts = client.Nodes.Select(n => n.Template).ToList();
                            var missing = (row.Parts ?? []).FirstOrDefault(id => !counts.Remove(id));
                            linkPreset.Error = missing != null ? "Missing part " + missing : "Build changed";
                        }
                        else
                        {
                            linkPreset.Nodes = client.Nodes;
                            linkPreset.Parts = client.Parts;
                        }
                    }
                    catch (FormatException bad)
                    {
                        (linkPreset.Error, linkPreset.Detail) = (bad.Message, bad.InnerException?.Message);
                    }
            }

            result.Add(linkPreset);
        }

        foreach (var values in table.Values)
        {
            var linkPreset = values[0];
            result.Add(new LinkPreset
            {
                Id = linkPreset.Id,
                Name = linkPreset.Name,
                Root = linkPreset.Root,
                Own = true,
                Detail = linkPreset.Detail,
                Error = string.IsNullOrEmpty(linkPreset.Error) ? "This build is not saved yet" : linkPreset.Error
            });
        }

        return result;
    }
}
