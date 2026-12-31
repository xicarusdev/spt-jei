#nullable enable
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;

namespace XicarusJei;

internal static partial class StashBuildKey
{
    internal static (MongoId Root, List<Item> Items) Own(SptProfile? profile, PmcData pmc, MongoId id)
    {
        if (profile?.CharacterData?.PmcData == null || !ReferenceEquals(profile.CharacterData.PmcData, pmc))
            throw StashRefusal.Fault("Stash session changed");
        var hits = profile.UserBuildData?.WeaponBuilds?.Where(b => b != null && b.Id == id).Take(2).ToArray();
        if (hits is not { Length: 1 } || hits[0].Items == null)
            throw new StashRefusal("Saved build not found");
        return (hits[0].Root, hits[0].Items!);
    }

    // The same projection is used by the catalog and by the grant. Never modify source rows.
    // Ignore only verified leaf cartridges in genuine ammunition slots. Never prune a broken subtree.
    internal static IReadOnlyList<Item> Strip(IReadOnlyList<Item> raw, IReadOnlyDictionary<MongoId, TemplateItem> templates)
    {
        if (raw == null || raw.Count is < 1 or > 500)
            throw StashRefusal.Fault("Invalid preset size");
        var rows = new Dictionary<string, Item>(StringComparer.Ordinal);
        var parents = new HashSet<string>(StringComparer.Ordinal);
        var parts = new List<Item>(raw.Count);
        Item? root = null;
        foreach (var row in raw)
        {
            if (row == null || row.Id.IsEmpty || !rows.TryAdd(row.Id.ToString(), row))
                throw StashRefusal.Fault("Duplicate or missing preset part");
            if (string.IsNullOrEmpty(row.ParentId))
            {
                if (root != null)
                    throw StashRefusal.Fault("Multiple preset roots");
                root = row;
            }
            else
                parents.Add(row.ParentId);
        }

        var lineage = new Dictionary<MongoId, HashSet<MongoId>>();
        HashSet<MongoId> Family(MongoId id)
        {
            if (lineage.TryGetValue(id, out var known))
                return known;
            var path = new HashSet<MongoId>();
            for (var at = id; !at.IsEmpty;)
            {
                if (!path.Add(at)
                    || path.Count > 64
                    || !templates.TryGetValue(at, out var templateItem)
                    || templateItem == null
                    || templateItem.Id != at)
                    throw new StashRefusal("Missing part " + id);
                at = templateItem.Parent;
            }

            return lineage[id] = path;
        }

        TemplateItemProperties Props(Item row)
        {
            if (!templates.TryGetValue(row.Template, out var templateItem)
                || templateItem?.Type != "Item"
                || templateItem.Properties is not { QuestItem: false } templateItemProperties)
                throw new StashRefusal("Cannot add part " + row.Template);
            return templateItemProperties;
        }

        if (root == null || !Family(root.Template).Contains(BaseClasses.WEAPON))
            throw StashRefusal.Fault("Missing weapon root");
        var attached = new HashSet<(MongoId, string)>();
        foreach (var row in raw)
        {
            var attrs = Props(row);
            var family = Family(row.Template);
            if (row == root)
            {
                parts.Add(row);
                continue;
            }

            if (string.IsNullOrEmpty(row.ParentId)
                || !rows.TryGetValue(row.ParentId, out var holder)
                || string.IsNullOrEmpty(row.SlotId))
                throw StashRefusal.Fault("Detached preset part " + row.Template);
            var at = holder;
            for (int depth = 1; at != root; depth++)
                if (depth >= 30 || string.IsNullOrEmpty(at.ParentId) || !rows.TryGetValue(at.ParentId, out at!))
                    throw StashRefusal.Fault("Broken preset tree");
            var templateItemPropertiesHp = Props(holder);
            var name = row.SlotId;
            bool round = family.Contains(BaseClasses.AMMO);
            bool chamber = (templateItemPropertiesHp.Chambers ?? []).Any(s => s.Name == name);
            bool cartridges = (templateItemPropertiesHp.Cartridges ?? []).Any(s => s.Name == name);
            bool cylinder = name.StartsWith("camora_", StringComparison.Ordinal)
                && (templateItemPropertiesHp.Slots ?? []).Any(s => s.Name == name);
            if (chamber || cartridges || cylinder)
            {
                if (!round || parents.Contains(row.Id.ToString()) || row.Upd?.Dogtag != null)
                    throw StashRefusal.Fault("Invalid preset cartridge " + row.Template);
                continue;
            }

            var slot = (templateItemPropertiesHp.Slots ?? []).SingleOrDefault(s => s.Name == name);
            if (round
                || slot?.Properties?.Filters?.Any(f => f.Filter?.Overlaps(family) == true) != true
                || !attached.Add((holder.Id, name))
                || row.Location != null)
                throw new StashRefusal("Part does not fit " + row.Template);
            parts.Add(row);
        }

        foreach (var part in parts)
            foreach (var required in Props(part).Slots ?? [])
                if (required.Required
                    && required.Name != null
                    && !required.Name.StartsWith("camora_", StringComparison.Ordinal)
                    && !attached.Contains((part.Id, required.Name)))
                    throw new StashRefusal("This gun is missing parts", "Missing " + required.Name);
        return parts;
    }
}

// Message is for the player, Detail for the log
internal sealed class StashRefusal(string message, string? detail = null) : Exception(message)
{
    internal string? Detail => detail;
    // under a preset in the list
    internal string Caption => Message == Reasons.Item ? Reasons.Preset : Message;

    // nothing the player can do about it
    internal static StashRefusal Fault(string detail) => new(Reasons.Item, detail);
}
