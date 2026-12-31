using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace XicarusJei;

// the player's own list, in the order it was made, in one small file in the mod's folder. An entry whose mod is away stays in
// the file
public sealed class Favorites
{
    readonly string file;
    readonly List<string> keys = new();
    readonly HashSet<string> set = new();
    public int Version { get; private set; }
    public IReadOnlyList<string> Keys => keys;
    // why the file could not be read or written, null: all well
    public string Trouble { get; private set; }

    public Favorites(string file)
    {
        this.file = file;
        try
        {
            if (file != null && File.Exists(file))
                foreach (var k in JsonSerializer.Deserialize<List<string>>(File.ReadAllText(file)) ?? new())
                    if (!string.IsNullOrEmpty(k) && set.Add(k))
                        keys.Add(k);
        }
        catch (Exception error)
        {
            Trouble = error.Message;
            try
            {
                File.Copy(file, file + ".bad", true);
            }
            catch
            {
            } // never lost by the next write
        }
    }

    public bool Has(Entry e) => e != null && set.Contains(e.Key);
    public bool Toggle(Entry e)
    {
        var on = set.Add(e.Key);
        if (on)
            keys.Add(e.Key);
        else
        {
            set.Remove(e.Key);
            keys.Remove(e.Key);
        }

        Version++;
        Save();
        return on;
    }

    public List<Entry> In(Catalog c) => keys.Select(c.Get).Where(e => e != null).ToList();
    void Save()
    {
        if (file == null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var next = file + ".new";
            File.WriteAllText(next, JsonSerializer.Serialize(keys));
            File.Move(next, file, true);
            Trouble = null;
        }
        catch (Exception error)
        {
            Trouble = error.Message;
        }
    }
}
