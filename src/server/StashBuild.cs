#nullable enable
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;

namespace XicarusJei;

internal sealed partial class StashPlan
{
    void SelectBuild(StashWish wish, MongoId tpl)
    {
        if (wish.BuildKey is not { Length: 64 } key
            || key.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            || !Is(tpl, BaseClasses.WEAPON))
            throw Fault("Invalid weapon preset");
        var id = Id(wish.BuildId);
        MongoId root;
        List<Item> rows;
        if (wish.OwnBuild)
            (root, rows) = personal?.Invoke(id) ?? throw Bad("No saved builds");
        else
        {
            if (!presets.TryGetValue(id, out var preset) || preset?.Id != id || preset.Items == null)
                throw Bad("This preset is not available");
            (root, rows) = (preset.Parent, preset.Items);
        }

        if (rows.Count is < 1 or > 500)
            throw Fault("Invalid preset size");
        var snapshot = cloner.Clone(rows) ?? throw Bad("This preset is not available");
        var parts = StashBuildKey.Strip(snapshot, templates);
        var weapon = parts.Single(i => string.IsNullOrEmpty(i.ParentId));
        if (weapon.Id != root || weapon.Template != tpl || !string.Equals(key, StashBuildKey.Of(parts), StringComparison.Ordinal))
            throw Bad("Preset changed. Try again");
        CopyTree(weapon, parts.ToList(), true);
        CheckTree();
    }
}
