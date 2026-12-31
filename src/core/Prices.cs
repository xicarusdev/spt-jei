#nullable disable
// What things are worth: the flea price out of the server's own table, whoever has written it there, and the trader who pays the
// most.
// A small answer of its own, so that new prices never make the links anew. The server part (server/PriceBuilder.cs) writes
// exactly this.
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XicarusJei;

public sealed class PriceData
{
    [JsonPropertyName("version"), JsonPropertyOrder(-1)]
    public int Version { get; set; }

    [JsonPropertyName("stamp")]
    public string Stamp { get; set; }

    [JsonPropertyName("same")]
    public bool Same { get; set; }

    // when the server saw these prices for the first time, seconds since 1970
    [JsonPropertyName("at"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long At { get; set; }

    [JsonPropertyName("traders")]
    public List<string> Traders { get; set; } = new();

    // how much of the handbook price each of them pays, in percent
    [JsonPropertyName("pays")]
    public List<double> Pays { get; set; } = new();

    // flea price, handbook price, number of the best trader or -1, 1: offered on the flea market
    [JsonPropertyName("items")]
    public Dictionary<string, long[]> Items { get; set; } = new();
}

public sealed class Prices
{
    public PriceData Data { get; }

    public Prices(PriceData d) => Data = d;
    // null: nothing new since the last time
    public static Prices Read(string json, bool had = false)
    {
        var priceData = JsonSerializer.Deserialize<PriceData>(json) ?? throw new JsonException("empty answer");
        if (priceData.Version != 1)
            throw new JsonException($"the server part has no prices (version {priceData.Version})");
        if (priceData.Same)
            return had ? null : throw new JsonException("nothing in the answer");
        if (priceData.Pays.Count != priceData.Traders.Count)
            throw new JsonException("traders");
        foreach (var(id, p)in priceData.Items)
            if (p is not { Length: 4 } || p[2] >= priceData.Traders.Count)
                throw new JsonException("price of " + id);
        return new Prices(priceData);
    }

    // writes them into the entries. A gun: all its parts added up, the trader who takes the gun pays for all of them
    public void Into(IEnumerable<Entry> all)
    {
        foreach (var entry in all)
        {
            entry.Flea = entry.Sell = 0;
            entry.Buyer = null;
            entry.Offered = false;
            entry.Sum = false;
            if (entry.Kind != "item")
                continue;
            Data.Items.TryGetValue(entry.Id, out var own);
            long book = 0;
            foreach (var id in entry.Parts ?? new[]
            {
                entry.Id
            }

            )
                if (Data.Items.TryGetValue(id, out var p))
                {
                    entry.Flea += Math.Max(0, p[0]);
                    book += Math.Max(0, p[1]);
                }

            if (own == null)
                continue;
            entry.Offered = own[3] == 1 && own[0] > 0;
            entry.Sum = entry.Parts is { Length: > 1 };
            if (own[2] >= 0)
            {
                entry.Sell = (long)(book * Data.Pays[(int)own[2]] / 100);
                if (entry.Sell > 0)
                    entry.Buyer = Data.Traders[(int)own[2]];
            }
        }
    }
}

// how the list is ordered
public enum Sorting
{
    Usual,
    Price,
    PerCell
}
