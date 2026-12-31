#nullable enable
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI.Routing;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Loaders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Request;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils.Cloners;
using System.Text.Json.Serialization;

namespace XicarusJei;

// All changes below are to newly constructed items or deep copies only. No save references escape in the result.
internal sealed partial class StashPlan(
    IReadOnlyDictionary<MongoId, TemplateItem> templates,
    IReadOnlyDictionary<MongoId, Preset> presets,
    IStashSizes sizes,
    ICloner cloner,
    Func<string, bool> model,
    Func<MongoId, (MongoId Root, List<Item> Items)>? personal = null)
{
    internal readonly List<Item> Added = [], Changed = [];
    readonly Dictionary<MongoId, Item> existing = [];
    readonly Dictionary<MongoId, HashSet<MongoId>> families = [];
    readonly HashSet<MongoId> taken = [];
    readonly HashSet<MongoId> originals = [];
    static StashRefusal Bad(string why) => new(why);
    static StashRefusal Fault(string detail = "Invalid item") => StashRefusal.Fault(detail);
    static MongoId Id(string? raw)
    {
        if (raw is not { Length: 24 } || !MongoId.IsValidMongoId(raw) || raw == "000000000000000000000000")
            throw Fault("Invalid item ID");
        return new MongoId(raw);
    }

    static int Amount(double? value, int max)
    {
        if (value is not > 0 || value > max || value != Math.Truncate(value.Value))
            throw Fault("Invalid amount");
        return (int)value;
    }

    static int Count(Item row, int max) => Amount(row.Upd?.StackObjectsCount ?? 1, max);
    MongoId Fresh()
    {
        var id = new MongoId();
        if (id.IsEmpty || !taken.Add(id))
            throw Fault("Duplicate ID");
        return id;
    }

    HashSet<MongoId> Family(MongoId id)
    {
        if (families.TryGetValue(id, out var known))
            return known;
        var seen = new HashSet<MongoId>();
        for (var at = id; !at.IsEmpty;)
        {
            if (!seen.Add(at)
                || seen.Count > 64
                || !templates.TryGetValue(at, out var templateItem)
                || templateItem == null
                || templateItem.Id != at)
                throw Fault("Invalid item category");
            at = templateItem.Parent;
        }

        return families[id] = seen;
    }

    bool Is(MongoId id, MongoId kind) => Family(id).Contains(kind);
    TemplateItemProperties Props(MongoId id)
    {
        if (!templates.TryGetValue(id, out var templateItem)
            || templateItem?.Type != "Item"
            || templateItem.Id != id
            || templateItem.Properties is not { } templateItemProperties
            || templateItemProperties.QuestItem
            || templateItemProperties.StackMaxSize < 1
            || templateItemProperties.Width < 1
            || templateItemProperties.Height < 1
            || templateItemProperties.Prefab?.Path is not { Length: > 0 } key
            || !model(key))
            throw Bad("This item is not available");
        var mongoIds = Family(id);
        if (mongoIds.Contains(BaseClasses.INVENTORY)
            || mongoIds.Contains(BaseClasses.POCKETS)
            || mongoIds.Contains(BaseClasses.STASH)
            || mongoIds.Contains(BaseClasses.SORTING_TABLE)
            || mongoIds.Contains(BaseClasses.STATIONARY_CONTAINER)
            || mongoIds.Contains(BaseClasses.HIDEOUT_AREA_CONTAINER)
            || mongoIds.Contains(BaseClasses.STATIONARY_WEAPON)
            || mongoIds.Contains(BaseClasses.DOGTAGS))
            throw Bad("Unsupported item");
        return templateItemProperties;
    }

    internal List<Item> Prepare(PmcData pmc, StashWish w)
    {
        var inv = pmc.Inventory!;
        var stash = inv.Stash ?? throw Fault("Missing stash");
        if (stash.IsEmpty
            || w.Count < 0
            || w.X.HasValue != w.Y.HasValue
            || w.X < 0
            || w.Y < 0
            || (w.ParentId == null) != (w.SlotId == null)
            || (w.MergeCount != null && (w.MergeId == null || w.MergeCount < 1))
            || (w.MergeId != null && w.ParentId == null && (w.X.HasValue || w.Rotate))
            || (w.Apart && w.ParentId == null && (w.MergeId != null || w.X.HasValue || w.Rotate))
            || (w.CopyId != null && (w.Round != null || w.Count != 0)))
            throw Fault("Invalid placement or amount");
        foreach (var item in inv.Items!)
            if (item != null && !item.Id.IsEmpty && taken.Add(item.Id))
                existing[item.Id] = item; // broken rows of others stay as they are
        if (!existing.TryGetValue(stash, out var root)
            || (!string.IsNullOrEmpty(root.ParentId) && root.ParentId != "hideout")
            || !templates.TryGetValue(root.Template, out var stashTemplate)
            || stashTemplate?.Properties?.Grids?.FirstOrDefault()?.Name != "hideout")
            throw Fault("No main stash");
        var tpl = Id(w.Tpl);
        var templateItemProperties = Props(tpl);
        if (LinkBuilder.Handless(tpl, templateItemProperties, templates))
            throw Bad(Reasons.Useless);
        if (Is(tpl, "65649eb40bf0ed77b8044453"))
            throw Bad("Built in armor cannot be added by itself");
        if ((w.BuildId == null && (w.BuildKey != null || w.OwnBuild))
            || (w.BuildId != null && (w.CopyId != null || w.MergeId != null)))
            throw Fault("Invalid preset request");
        if (w.BuildId != null)
        {
            SelectBuild(w, tpl);
            Configure(w);
        }
        else if (w.CopyId != null)
        {
            var from = Id(w.CopyId);
            if (!existing.TryGetValue(from, out var original)
                || original.Template != tpl
                || from == stash
                || from == inv.Equipment)
                throw Bad("Original no longer available");
            var at = original;
            for (int n = 0;; n++)
            {
                var parent = Id(at.ParentId);
                if (parent == stash || (inv.Equipment == parent && existing.ContainsKey(parent)))
                    break;
                if (n > 30 || !existing.TryGetValue(parent, out at!))
                    throw Fault("Not an owned item");
            }

            CopyTree(original, inv.Items, false);
            if (templateItemProperties.StackMaxSize > 1)
                Added[0].Upd!.StackObjectsCount = templateItemProperties.StackMaxSize;
        }
        else
        {
            // Several mods may name a standard build for the same item. The first whole one counts, as in the game.
            var preset = presets.Values.FirstOrDefault(v => v != null
                && v.Encyclopedia == tpl
                && v.Items?.Count(i => i != null && i.Id == v.Parent && i.Template == tpl) == 1);
            if (preset != null)
                CopyTree(preset.Items.Single(i => i != null && i.Id == preset.Parent), preset.Items, true);
            else
                Added.Add(Make(tpl));
            Configure(w);
        }

        CheckTree();
        var next = inv.Items.ToList();
        var target = w.MergeId == null ? default(MongoId? ) : Id(w.MergeId);
        if (w.ParentId != null)
        {
            // A native "new item" can only have stash or equipment as its parent.
            // Validate the requested final address against this profile before making
            // a temporary row. In particular, a merge must be possible in full.
            var parent = Id(w.ParentId);
            bool nested = parent != stash && parent != inv.Equipment;
            if (nested != w.Apart || (nested && target.HasValue && w.MergeCount == null))
                throw Bad("JEI and its server part do not match. Update both");
            Exact(pmc, stash, w, next, target, templateItemProperties.StackMaxSize);
            if (nested)
                Place(pmc, stash, w with { X = null, Y = null, Rotate = false });
            next.AddRange(Added);
            return next;
        }

        if (!w.X.HasValue && !w.Apart && Merge(next, stash, templateItemProperties.StackMaxSize, target, prior: w.MergeCount))
            return next;
        if (target.HasValue)
            throw Bad("Cannot add to that stack");
        Place(pmc, stash, w);
        next.AddRange(Added);
        return next;
    }

    void CopyTree(Item original, List<Item> source, bool preset)
    {
        if (preset && (source.Count > 500 || !string.IsNullOrEmpty(original.ParentId)))
            throw Fault("Invalid preset root");
        var children = source.Where(i => !string.IsNullOrEmpty(i.ParentId)).ToLookup(i => i.ParentId!, StringComparer.Ordinal);
        void Copy(Item row, Item? parent, int depth)
        {
            if (depth > 30
                || Added.Count >= 500
                || row.Id.IsEmpty
                || !originals.Add(row.Id)
                || row.Upd?.Dogtag != null
                || (!preset && row.Upd?.UnlimitedCount == true))
                throw Fault("Unsafe or cyclic item tree");
            Count(row, Props(row.Template).StackMaxSize);
            var twin = cloner.Clone(row) ?? throw Fault();
            if (ReferenceEquals(twin, row) || (row.Upd != null && ReferenceEquals(row.Upd, twin.Upd)))
                throw Fault("Cannot isolate item");
            twin.Id = Fresh();
            twin.ParentId = parent?.Id.ToString();
            if (parent == null)
            {
                twin.SlotId = null;
                twin.Location = null;
            }

            var upd = twin.Upd ??= new();
            upd.SpawnedInSession = false;
            upd.UnlimitedCount = null;
            upd.OriginalStackObjectsCount = null;
            upd.BuyRestrictionCurrent = null;
            upd.BuyRestrictionMax = null;
            upd.SptPresetId = null;
            upd.PinLockState = null;
            Added.Add(twin);
            foreach (var child in children[row.Id.ToString()])
                Copy(child, twin, depth + 1);
        }

        Copy(original, null, 0);
        if (preset && Added.Count != source.Count)
            throw Fault("Detached preset part");
    }

    Item Make(MongoId tpl, Item? parent = null, string? slot = null, int count = 1) => new()
    {
        Id = Fresh(),
        Template = tpl,
        ParentId = parent?.Id.ToString(),
        SlotId = slot,
        Upd = new()
        {
            StackObjectsCount = count,
            SpawnedInSession = false
        }
    };

    // Only plain non-FIR stacks. Never consume a copy source as storage, even if the stash is full.
    static bool Plain(Item i)
    {
        if (!string.IsNullOrEmpty(i.Desc) || i.ExtensionData is { Count: > 0 })
            return false;
        if (i.Upd == null)
            return true;
        if (i.Upd.SpawnedInSession == true || i.Upd.UnlimitedCount == true)
            return false;
        foreach (var property in typeof(Upd).GetProperties())
        {
            if (property.Name is nameof(Upd.SpawnedInSession) or nameof(Upd.StackObjectsCount) or nameof(Upd.UnlimitedCount))
                continue;
            var value = property.GetValue(i.Upd);
            if (value != null && value is not System.Collections.IDictionary { Count: 0 })
                return false;
        }

        return true;
    }

    bool Merge(
        List<Item> next,
        MongoId stash,
        int max,
        MongoId? target,
        string slot = "hideout",
        int? prior = null,
        bool checkOnly = false)
    {
        var root = Added[0];
        if (max <= 1 || Added.Count != 1 || !Plain(root))
            return false;
        int remain = Count(root, max);
        for (int i = 0; i < next.Count; i++)
        {
            if (next[i] is not { } src)
                continue;
            if (src.ParentId != stash.ToString()
                || src.SlotId != slot
                || src.Location?.Value is not ItemLocation
                || src.Template != root.Template
                || originals.Contains(src.Id)
                || (target.HasValue && src.Id != target.Value))
                continue;
            if (src.Upd?.StackObjectsCount is { } held && (!(held >= 1) || held > max || held != Math.Truncate(held)))
            {
                if (target.HasValue)
                    throw Fault("That stack has an invalid amount");
                continue; // another mod's oversized or broken stack: never touched
            }

            int had = Count(src, max);
            if (prior.HasValue && prior.Value != had)
                throw Bad("That stack changed. Try again");
            if (had >= max || existing.Values.Any(x => x.ParentId == src.Id.ToString()))
                continue;
            var copy = cloner.Clone(src) ?? throw Fault();
            if (!Plain(copy))
                continue;
            int take = Math.Min(max - had, remain);
            if (target.HasValue && take != remain)
                throw Bad("Not enough room in that stack");
            if (checkOnly)
                return target.HasValue && take == remain;
            (copy.Upd ??= new()).StackObjectsCount = had + take;
            copy.Upd.SpawnedInSession = false;
            Changed.Add(copy);
            next[i] = copy;
            remain -= take;
            if (remain == 0)
            {
                Added.Clear();
                return true;
            }
        }

        if (!checkOnly)
            root.Upd!.StackObjectsCount = remain;
        return false;
    }

    sealed class Space(int width, int height)
    {
        internal const int MaxCells = 1048576;
        readonly bool[, ] occupied = width > 0 && height > 0 && (long)width * height <= MaxCells
            ? new bool[height, width]
            : throw Fault($"Invalid grid size {width} x {height}");
        internal bool Fits(int x, int y, int w, int h, bool vertical, bool mark)
        {
            if (vertical)
                (w, h) = (h, w);
            if (x < 0 || y < 0 || w < 1 || h < 1 || x > width - w || y > height - h)
                return false;
            for (int row = y; row < y + h; row++)
                for (int col = x; col < x + w; col++)
                {
                    if (occupied[row, col])
                        return false;
                    if (mark)
                        occupied[row, col] = true;
                }

            return true;
        }

        string? unclear;
        // the broken items of others that lie in this grid, named for the refusal
        internal string Why => unclear == null ? "" : " · check this item " + unclear;

        // what is already there. It is taken as it is: outside the grid or over another item does not stop anything
        internal void Mark(Item item, int w, int h, bool known)
        {
            var at = item.Location?.Value as ItemLocation;
            int x = at?.X ?? 0, y = at?.Y ?? 0;
            if (known && at?.R == ItemRotation.Vertical)
                (w, h) = (h, w);
            else if (!known || at == null || at.R != ItemRotation.Horizontal)
            {
                // Size or direction cannot be known: everything it could cover counts as taken.
                unclear ??= item.Template.ToString();
                if (!known)
                {
                    w = width;
                    h = Math.Max(10, h);
                }
                else
                    w = h = Math.Max(w, h);
            }

            for (int row = Math.Max(0, y); row < Math.Min((long)y + h, height); row++)
                for (int col = Math.Max(0, x); col < Math.Min((long)x + w, width); col++)
                    occupied[row, col] = true;
        }

        internal void Block(Item item, int w, int h)
        {
            if (item.Location?.Value is not ItemLocation { X: int x, Y: int y } loc
                || loc.R is not (ItemRotation.Horizontal or ItemRotation.Vertical)
                || !Fits(x, y, w, h, loc.R == ItemRotation.Vertical, true))
                throw Fault("Invalid existing grid placement");
        }
    }

    // Mods make the stash as tall as they like, some by many thousand rows. The board only has to reach past the lowest
    // item and the wanted place, the rest below is empty anyway.
    static int Rows(int width, int height, IEnumerable<Item> inside, StashWish w)
    {
        const int usual = 4096, spare = 256;
        if (width < 1 || height <= usual)
            return height;
        long lowest = w.Y ?? 0;
        foreach (var item in inside)
            if (item.Location?.Value is ItemLocation { Y: int y })
                lowest = Math.Max(lowest, y);
        return (int)Math.Min(Math.Min(height, Math.Max(usual, lowest + spare)), Math.Max(1, Space.MaxCells / width));
    }

    void Occupy(Space board, Item item, InventoryItemHash all)
    {
        if (templates.TryGetValue(item.Template, out var templateItem)
            && templateItem?.Properties is { Width: > 0, Height: > 0 } templateItemProperties)
        {
            try
            {
                var(w, h) = sizes.Of(item.Template, item.Id, all);
                if (w > 0 && h > 0)
                {
                    board.Mark(item, w, h, true);
                    return;
                }
            }
            catch (Exception error)when (error is not StashRefusal)
            {
            } // a part of it is missing
        }

        board.Mark(item, 0, 0, false);
    }

    void Place(PmcData pmc, MongoId stash, StashWish w)
    {
        var size = sizes.Stash(pmc);
        var inside = existing.Values.Where(x => x.ParentId == stash.ToString() && x.SlotId == "hideout").ToList();
        var rows = Rows(size.Width, size.Height, inside, w);
        var board = new Space(size.Width, rows);
        var byId = existing.Values.GetInventoryItemHash();
        foreach (var current in inside)
            Occupy(board, current, byId);

        var root = Added[0];
        var(wide, high) = sizes.Of(root.Template, root.Id, Added);
        bool Put(int x, int y, bool r)
        {
            if (!board.Fits(x, y, wide, high, r, false))
                return false;
            root.ParentId = stash.ToString();
            root.SlotId = "hideout";
            root.Location = new ItemLocationOrIndex(new ItemLocation
            {
                X = x,
                Y = y,
                R = r ? ItemRotation.Vertical : ItemRotation.Horizontal,
                IsSearched = true
            });
            return true;
        }

        if (w.X.HasValue)
        {
            if (Put(w.X.Value, w.Y!.Value, w.Rotate))
                return;
        }
        else
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < size.Width; x++)
                    if (Put(x, y, w.Rotate) || (wide != high && Put(x, y, !w.Rotate)))
                        return;
        throw Bad("No room in stash" + board.Why);
    }
}
