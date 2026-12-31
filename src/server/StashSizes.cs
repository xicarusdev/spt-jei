#nullable enable
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace XicarusJei;

// how large things are, asked from the server itself
internal interface IStashSizes
{
    (int Width, int Height) Stash(PmcData pmc);
    (int Width, int Height) Of(MongoId tpl, MongoId id, InventoryItemHash all);
    (int Width, int Height) Of(MongoId tpl, MongoId id, List<Item> all);
}

internal sealed class HelperSizes(InventoryHelper helper) : IStashSizes
{
    public (int Width, int Height) Stash(PmcData pmc)
    {
        var itemSize = helper.GetStashSize(pmc);
        return (itemSize.Width, itemSize.Height);
    }

    public (int Width, int Height) Of(MongoId tpl, MongoId id, InventoryItemHash all)
    {
        var itemSize = helper.GetItemSizeFromHash(tpl, id, all);
        return (itemSize.Width, itemSize.Height);
    }

    public (int Width, int Height) Of(MongoId tpl, MongoId id, List<Item> all)
    {
        var(w, h) = helper.GetItemSize(tpl, id, all);
        return (w, h);
    }
}
