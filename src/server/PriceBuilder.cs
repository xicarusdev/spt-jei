#nullable enable
// The flea price of every item as the server has it at this moment, whoever wrote it there, and which trader pays the most for
// it. Changes nothing. The form is ../core/Prices.cs, shared with the client.
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace XicarusJei;

public static class PriceBuilder
{
    // a number for all prices. It does not matter in which order they stand
    public static ulong Mark(IReadOnlyDictionary<MongoId, double>? flea, HandbookBase? handbook)
    {
        ulong sum = 14695981039346656037;
        void Add(MongoId id, double price, ulong kind)
        {
            var h = kind;
            foreach (var c in id.ToString())
                h = (h ^ c) * 1099511628211;
            h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(price)) * 1099511628211;
            sum += h ^ h >> 29;
        }

        foreach (var(id, p)in flea ?? new Dictionary<MongoId, double>())
            Add(id, p, 1);
        foreach (var i in handbook?.Items ?? [])
            if (i != null)
                Add(i.Id, i.Price ?? 0, 2);
        return sum;
    }

    public static ulong Rules(
        IReadOnlyDictionary<MongoId, TemplateItem> items,
        IEnumerable<KeyValuePair<MongoId, Trader>> traders)
    {
        ulong hash = 14695981039346656037UL;
        void Mix(ulong value) => hash = unchecked((hash ^ value) * 1099511628211UL);
        void Key(MongoId id) => Mix((uint)id.GetHashCode());
        void Values(IEnumerable<MongoId>? ids)
        {
            ulong h = 0;
            ulong count = 0;
            if (ids != null)
                foreach (var id in ids)
                {
                    count++;
                    h += unchecked((uint)id.GetHashCode() * 11400714819323198485UL);
                }

            Mix(count);
            Mix(h);
        }

        void Rule(ItemBuyData? data)
        {
            Values(data?.IdList);
            Values(data?.Category);
        }

        foreach (var(id, item)in items)
        {
            Key(id);
            if (item == null)
                continue;
            Key(item.Id);
            Key(item.Parent);
            Mix(item.Type == "Node" ? 1UL : 0);
            Mix(item.Properties?.CanSellOnRagfair == true ? 1UL : 0);
        }

        foreach (var(id, trader)in traders)
        {
            Key(id);
            var value = trader?.Base;
            if (value == null)
                continue;
            Mix(value.LoyaltyLevels is not { Count: > 0 } ? 1UL : value.ItemsBuy == null ? 2UL : 3UL);
            Mix(BitConverter.DoubleToUInt64Bits(value.LoyaltyLevels?.FirstOrDefault()?.BuyPriceCoefficient ?? 0));
            Rule(value.ItemsBuy);
            Rule(value.ItemsBuyProhibited);
        }

        return hash;
    }

    // a number for which items the flea market takes. Its own rules decide that, and a mod can change them at any time, so they
    // are asked
    public static ulong Taken(IReadOnlyDictionary<MongoId, TemplateItem> items, Func<MongoId, TemplateItem, bool> offered)
    {
        ulong h = 14695981039346656037;
        foreach (var(id, item)in items)
        {
            if (item == null || item.Type == "Node")
                continue;
            ulong got;
            try
            {
                got = offered(id, item) ? 1UL : 0;
            }
            catch
            {
                got = 2;
            }

            h = unchecked((h ^ got) * 1099511628211);
            h ^= h >> 29;
        }

        return h;
    }

    static long Worth(double x) => x > 0 && x < 100000000000000 ? (long)x : 0;
    public static PriceData Build(
        IReadOnlyDictionary<MongoId, TemplateItem> items,
        IReadOnlyDictionary<MongoId, double>? flea,
        HandbookBase? handbook,
        IEnumerable<KeyValuePair<MongoId, Trader>> traders,
        Func<MongoId, TemplateItem, bool> offered,
        Action<string> skipped)
    {
        var priceData = new PriceData
        {
            Version = 1
        };
        var buyers = new List<(TraderBase b, double pays)>();
        // what a trader pays at the first level, as SPT itself counts it when it looks for the highest price
        foreach (var(id, trader)in traders)
            try
            {
                if (trader?.Base is { ItemsBuy: not null, LoyaltyLevels.Count: > 0 } b
                    && 100 - b.LoyaltyLevels[0].BuyPriceCoefficient is> 0 and < 100000 and var pays)
                {
                    buyers.Add((b, pays));
                    priceData.Traders.Add(id.ToString());
                    priceData.Pays.Add(pays);
                }
            }
            catch (Exception error)
            {
                skipped("trader " + id + ": " + error.Message);
            }

        var book = new Dictionary<MongoId, double>();
        foreach (var i in handbook?.Items ?? [])
            if (i != null)
                book[i.Id] = i.Price ?? 0;
        foreach (var(id, item)in items)
        {
            if (item == null || item.Type == "Node")
                continue;
            var price = 0.0;
            flea?.TryGetValue(id, out price);
            var has = book.TryGetValue(id, out var worth);
            if (Worth(price) == 0 && !has)
                continue;
            try
            {
                var up = new List<MongoId>();
                for (var at = item; at != null && up.Count < 20; items.TryGetValue(at.Parent, out at))
                    up.Add(at.Id);
                var best = -1;
                for (var n = 0; n < buyers.Count; n++)
                    if ((best < 0 || buyers[n].pays > buyers[best].pays)
                        && Takes(buyers[n].b.ItemsBuy, up)
                        && !Takes(buyers[n].b.ItemsBuyProhibited, up))
                        best = n;
                priceData.Items[id.ToString()] = [Worth(price), Worth(worth), best, offered(id, item) ? 1 : 0];
            }
            catch (Exception error)
            {
                skipped("price of " + id + ": " + error.Message);
            }
        }

        return priceData;
    }

    // up: the item itself, then the classes above it
    static bool Takes(ItemBuyData? list, List<MongoId> up)
        => list != null && (list.IdList?.Contains(up[0]) == true || list.Category is { } mongoIds && up.Any(mongoIds.Contains));
}
