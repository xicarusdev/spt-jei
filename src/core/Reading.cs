// Reads one item of the game field by field. A field that is empty or fails costs only itself: the item stays, with what is
// known, and the log names the field.
using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

// one item as the game has it. Any of these may be empty or throw
public interface ITemplate
{
    string Id { get; }

    string Name { get; }

    string Short { get; }

    string Inner { get; }

    // the classes above it, nearest first
    IEnumerable<string> Up { get; }

    int Wide { get; }

    int High { get; }

    float Weight { get; }

    bool Quest { get; }

    bool Model { get; }

    // it can be sold on the flea market; the color behind it; false: its model is in no list of files, it can never load
    bool CanSell { get; }

    uint Tint { get; }

    bool Loads { get; }

    // the game's standard build of a gun, only asked for guns
    object Build { get; }

    (int wide, int high) SizeOf(object build);
    float WeightOf(object build);
    // the templates in it, itself first
    string[] PartsOf(object build);
}

public sealed class Reading
{
    public const string Builds = "standard build";
    const int Shown = 5;
    sealed class Gap
    {
        public int Count;
        public string Why;
        public readonly List<string> Ids = new();
    }

    readonly SortedDictionary<string, Gap> gaps = new(StringComparer.Ordinal);
    readonly HashSet<string> items = new();
    // how many items have this field empty
    public int Empty(string field) => gaps.TryGetValue(field, out var gap) ? gap.Count : 0;
    // how many items have any field empty
    public int Gaps => items.Count;

    // one line for each field, however many items it is
    public IEnumerable<string> Lines()
        => gaps.Select(g => $"{g.Key} empty for {g.Value.Count} {(g.Value.Count == 1 ? "item" : "items")}: {string.Join(", ", g.Value.Ids)}{(g.Value.Count > Shown ? ", ..." : "")}{(g.Value.Why == null ? "" : $" ({g.Value.Why})")}");

    void Missing(string id, string field, Exception e)
    {
        if (!gaps.TryGetValue(field, out var gap))
            gaps[field] = gap = new();
        gap.Count++;
        gap.Why ??= Short(e);
        items.Add(id);
        if (gap.Ids.Count < Shown)
            gap.Ids.Add(id);
    }

    // the game's errors carry their whole trace in the message, the first line says it
    public static string Short(Exception e)
    {
        if (e == null)
            return null;
        var line = (e.Message ?? "").Split('\n')[0].Trim();
        return line.Length == 0 ? e.GetType().Name : line;
    }

    T Get<T>(string id, string field, Func<T> get, T other)
    {
        try
        {
            var item = get();
            if (item != null)
                return item;
            Missing(id, field, null);
        }
        catch (Exception error)
        {
            Missing(id, field, error);
        }

        return other;
    }

    // null only when the item has no id, nothing can be done with it then
    public ItemFact Read(ITemplate t)
    {
        var id = Get("?", "id", () => t.Id, "");
        if (id.Length == 0)
            return null;
        var up = new List<string>();
        Get(id, "parents", () =>
        {
            foreach (var text in t.Up)
            {
                if (string.IsNullOrEmpty(text) || up.Count >= 64 || up.Contains(text))
                    return null;
                up.Add(text);
            }

            return up.Count > 0 ? up : null;
        }, up);
        var itemFact = new ItemFact
        {
            Id = id,
            Up = up.ToArray(),
            Quest = Get(id, "quest mark", () => t.Quest, false),
            Model = Get(id, "model", () => t.Model, true)
        };
        itemFact.Wide = Get<int?>(id, "width", () => t.Wide is> 0 and var w ? w : null, 1).Value;
        itemFact.High = Get<int?>(id, "height", () => t.High is> 0 and var h ? h : null, 1).Value;
        itemFact.Weight = Get(id, "weight", () => t.Weight, 0f);
        itemFact.Short = Get(id, "short name", () => t.Short, null);
        itemFact.Name = Get(id, "name", () => t.Name, null);
        itemFact.CanSell = Get(id, "flea mark", () => t.CanSell, true);
        itemFact.Tint = Get(id, "color", () => t.Tint, itemFact.Tint);
        itemFact.Broken = !Get(id, "model file", () => t.Loads, true);
        // without its name it is called by what else is known. An item that has no name in the game's own table is another case,
        // that one gives its key back
        bool MissingText(string s)
            => string.IsNullOrWhiteSpace(s)
                || s == id + " Name"
                || s == id + " ShortName"
                || s.StartsWith("!!!", StringComparison.Ordinal);
        if (MissingText(itemFact.Short))
            itemFact.Short = null;
        if (MissingText(itemFact.Name))
        {
            string inner = null;
            try
            {
                inner = t.Inner;
            }
            catch
            {
            }

            itemFact.Name = new[]
            {
                itemFact.Short,
                inner
            }.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "? " + id;
        }

        itemFact.Short ??= itemFact.Name;
        if (!float.IsFinite(itemFact.Weight) || itemFact.Weight < 0)
            itemFact.Weight = 0;
        // a gun is shown and given as the game's standard build, so it counts with all its parts
        if (itemFact.Quest || !up.Contains(Items.Kinds[0].classes[0]))
            return itemFact;
        var build = Get(id, Builds, () => t.Build, null);
        if (build == null)
            return itemFact;
        var size = Get<(int wide, int high)?>(
            id,
            "size of the standard build",
            () => t.SizeOf(build)is { wide: > 0, high: > 0 } s ? s : null,
            (itemFact.Wide, itemFact.High)).Value;
        itemFact.Wide = size.wide;
        itemFact.High = size.high;
        itemFact.Weight = Get(id, "weight of the standard build", () => t.WeightOf(build), itemFact.Weight);
        if (!float.IsFinite(itemFact.Weight) || itemFact.Weight < 0)
            itemFact.Weight = 0;
        itemFact.Parts = Get(id, "parts of the standard build", () => t.PartsOf(build), null);
        return itemFact;
    }
}

// when to read the list. The game has its items at the choice of the character, but its standard builds only once one is chosen,
// however long that takes.
// So no clock and no number of tries: the list is read when the builds are there, without them only when somebody looks at it,
// and then again as soon as they come
public sealed class Waiting
{
    string read;
    bool whole;
    // data: names the game's tables that are there now. there: the builds can be used. looked: the browser is open
    public bool Go(string data, Func<bool> there, bool looked)
    {
        var same = data == read;
        if (same && whole)
            return false;
        var full = there();
        if (!full && (same || !looked))
            return false;
        read = data;
        whole = full;
        return true;
    }

    // other tables than those the list was made from, and nothing read from them yet
    public bool Waits(string data) => data != read;
}
