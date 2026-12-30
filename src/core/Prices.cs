#nullable disable
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XicarusJei;

public sealed class PriceData
{
    [JsonPropertyName("version"), JsonPropertyOrder(-1)] public int Version { get; set; }
    [JsonPropertyName("stamp")] public string Stamp { get; set; }
    [JsonPropertyName("same")] public bool Same { get; set; }
    [JsonPropertyName("at"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long At { get; set; }
    [JsonPropertyName("traders")] public List<string> Traders { get; set; } = new();
    [JsonPropertyName("pays")] public List<double> Pays { get; set; } = new();
    [JsonPropertyName("items")] public Dictionary<string, long[]> Items { get; set; } = new();
}

public sealed class Prices
{
    public PriceData Data { get; } public Prices(PriceData d) => Data = d;
    public static Prices Read(string json, bool had = false)
    {
        var d = JsonSerializer.Deserialize<PriceData>(json) ?? throw new JsonException("empty answer"); if (d.Version != 1) throw new JsonException($"the server part has no prices (version {d.Version})");
        if (d.Same) return had ? null : throw new JsonException("nothing in the answer");
        if (d.Pays.Count != d.Traders.Count) throw new JsonException("traders"); foreach (var (id, p) in d.Items) if (p is not { Length: 4 } || p[2] >= d.Traders.Count) throw new JsonException("price of " + id); return new Prices(d);
    }
    public void Into(IEnumerable<Entry> all)
    {
        foreach (var e in all)
        {
            e.Flea = e.Sell = 0; e.Buyer = null; e.Offered = false; e.Sum = false; if (e.Kind != "item") continue; Data.Items.TryGetValue(e.Id, out var own); long book = 0;
            foreach (var id in e.Parts ?? new[] { e.Id }) if (Data.Items.TryGetValue(id, out var p)) { e.Flea += Math.Max(0, p[0]); book += Math.Max(0, p[1]); }
            if (own == null) continue; e.Offered = own[3] == 1 && own[0] > 0; e.Sum = e.Parts is { Length: > 1 };
            if (own[2] >= 0) { e.Sell = (long)(book * Data.Pays[(int)own[2]] / 100); if (e.Sell > 0) e.Buyer = Data.Traders[(int)own[2]]; }
        }
    }
}

public enum Sorting { Usual, Price, PerCell }
