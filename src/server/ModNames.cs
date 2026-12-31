#nullable enable
// Which mod an item comes from, for "@mod" in the search and the line in the tooltip. The server knows it for items made through
// its own service.
// For all others the mods' own files say it: a definition of the item, its name in a language file, its number in a dll, its
// model.
// A mod that only mentions an item (loot lists, prices, patches) is never taken for its maker. Where two mods could be, none is
// named. Reads files, writes nothing.
using System.Text;
using System.Text.Json;

namespace XicarusJei;

public static class ModNames
{
    // a mod with items is small. What is larger is a library or a pack of data and names no item
    const long MostDll = 8 << 20, MostJson = 32 << 20;
    // what a mod's files say about an item
    [Flags]
    enum Proof
    {
        None = 0,
        Dll = 1,
        Named = 2,
        Model = 4,
        Made = 8
    }

    // known: id -> mod as the server knows it. folders: mod name -> folder. models: id -> the mod whose model the item has
    public static Dictionary<string, string> Find(
        ISet<string> modded,
        IReadOnlyDictionary<string, string> known,
        IEnumerable<KeyValuePair<string, string>> folders,
        Action<string> skipped,
        IReadOnlyDictionary<string, string>? models = null)
    {
        var r = new Dictionary<string, string>();
        foreach (var id in modded)
            if (known.TryGetValue(id, out var text))
                r[id] = text;
        var open = new HashSet<string>(modded.Where(i => !r.ContainsKey(i)));
        if (open.Count == 0)
            return r;
        var all = new Dictionary<string, Dictionary<string, Proof>>();
        void Say(string id, string mod, Proof p)
        {
            if (!all.TryGetValue(id, out var lookup))
                all[id] = lookup = new();
            lookup[mod] = lookup.GetValueOrDefault(mod) | p;
        }

        foreach (var(mod, folder)in folders)
        {
            if (string.IsNullOrWhiteSpace(mod)
                || !Directory.Exists(folder)
                || (new DirectoryInfo(folder).Attributes & FileAttributes.ReparsePoint) != 0)
                continue;
            foreach (var file in Directory.EnumerateFiles(
                folder,
                "*",
                new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                    MaxRecursionDepth = 16
                }))
            {
                var dll = file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                if (!dll
                    && !file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".jsonc", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".json5", StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    if (new FileInfo(file).Length > (dll ? MostDll : MostJson))
                        continue;
                    var bytes = File.ReadAllBytes(file);
                    void Found(string id, Proof p) => Say(id, mod, p);
                    // text in a dll is two bytes a letter, at even or odd places
                    if (dll)
                    {
                        Scan(Encoding.Unicode.GetString(bytes), open, Found, true);
                        if (bytes.Length > 1)
                            Scan(Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1), open, Found, true);
                        Scan(Encoding.Latin1.GetString(bytes), open, Found, true);
                    }
                    else
                    {
                        Scan(Encoding.UTF8.GetString(bytes), open, Found, false);
                        if (Path.GetFileNameWithoutExtension(file).ToLowerInvariant()is { Length: 24 } own && open.Contains(own))
                            Say(own, mod, Proof.Made);
                    }
                }
                catch (Exception error)
                {
                    skipped($"{Path.GetFileName(file)}: {error.Message}");
                }
            }
        }

        if (models != null)
            foreach (var(id, mod)in models)
                if (open.Contains(id))
                    Say(id, mod, Proof.Model);
        foreach (var(id, lookup)in all)
            if (Maker(lookup)is { } mod)
                r[id] = mod;
        return r;
    }

    // the one that has a definition, else the one that knows everything the others know and more. Null: not certain
    static string? Maker(Dictionary<string, Proof> by)
    {
        var makers = by.Where(m => (m.Value & Proof.Made) != 0).ToList();
        if (makers.Count == 0)
            makers = by.ToList();
        foreach (var(mod, has)in makers)
            if (makers.All(o => o.Key == mod || (has & o.Value) == o.Value && has != o.Value))
                return mod;
        return null;
    }

    // a definition has a few of these words near the id, a mention has none
    static readonly string[] Definition =
    [
        "_props",
        "_parent",
        "itemTplToClone",
        "overrideProperties",
        "parentId",
        "handbookParentId",
        "itemToClone",
        "cloneId",
        "\"clone",
        "\"locales\"",
        "newItem"
    ];
    static readonly string[] OwnId =
    [
        "\"_id\"",
        "\"id\"",
        "\"newId\"",
        "\"newItemId\"",
        "\"itemId\"",
        "\"newItemTpl\"",
        "\"tpl\""
    ];
    static void Scan(string s, HashSet<string> open, Action<string, Proof> found, bool dll)
    {
        for (int i = 0, run = 0; i <= s.Length; i++)
        {
            if (i < s.Length && char.IsAsciiHexDigit(s[i]))
            {
                run++;
                continue;
            }

            // several ids can stand without anything between them only by accident: then none of them is meant
            if (run == 24 && s.Substring(i - 24, 24).ToLowerInvariant()is var id && open.Contains(id))
            {
                if (dll)
                    found(id, Proof.Dll);
                else if (i < s.Length
                    && s[i] == ' '
                    && s.AsSpan(i + 1)is var name
                    && (name.StartsWith("Name\"") || name.StartsWith("ShortName\"")))
                    found(id, Proof.Named);
                else
                {
                    var after = i;
                    while (after < s.Length && (s[after] is '"' or ' ' or '\t' or '\r' or '\n'))
                        after++;
                    var here = after + 1 < s.Length && s[after] == ':' && s.AsSpan(after + 1).TrimStart().StartsWith("{");
                    var from = Math.Max(0, i - 24 - 24);
                    var before = s.AsSpan(from, i - 24 - from).TrimEnd(" \t\r\n\":");
                    var key = before.LastIndexOf('"');
                    var inside = false;
                    if (!here && key >= 0)
                    {
                        var word = string.Concat(before[key..], "\"");
                        inside = OwnId.Any(o => o.Equals(word, StringComparison.OrdinalIgnoreCase));
                    }

                    if (here ? Defines(s, after, after, 0) : inside && Defines(s, Begin(s, i - 26), after, 1))
                        found(id, Proof.Made);
                }
            }

            run = 0;
        }
    }

    // where the object begins that this place is in
    static int Begin(string s, int at)
    {
        var deep = 0;
        var stop = Math.Max(0, at - 6000);
        for (; at > stop; at--)
        {
            if (s[at] == '}')
                deep++;
            else if (s[at] == '{' && --deep < 0)
                break;
        }

        return Math.Max(at, 0);
    }

    // looked at up to the end of the same object, never further than a few thousand letters
    static bool Defines(string s, int first, int at, int deep)
    {
        var end = Math.Min(s.Length, at + 6000);
        var to = at;
        for (var text = false; to < end; to++)
        {
            var c = s[to];
            if (c == '"' && s[to - 1] != '\\')
                text = !text;
            if (text)
                continue;
            if (c == '{')
                deep++;
            else if (c == '}' && --deep <= 0)
                break;
        }

        var part = s.AsSpan(first, to - first);
        foreach (var word in Definition)
            if (part.Contains(word, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    // the ids the game itself has: the first names in the server's own items.json, without keeping the 30 MB
    public static HashSet<string> Vanilla(string itemsJson)
    {
        var texts = new HashSet<string>();
        var read = new Utf8JsonReader(
            File.ReadAllBytes(itemsJson),
            new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        while (read.Read())
            if (read.TokenType == JsonTokenType.PropertyName && read.CurrentDepth == 1)
                texts.Add(read.GetString()!);
        return texts;
    }
}
