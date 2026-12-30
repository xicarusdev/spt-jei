#nullable enable
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XicarusJei;

public sealed class Answers(Func<ulong> mark, Func<(string json, bool whole)> build, Func<double> clock, Action<string> trouble, Func<string>? aside = null)
{
    static readonly JsonSerializerOptions Short = new() { DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull };
    internal static string Serialize<T>(T data) => JsonSerializer.Serialize(data,Short);

    static string Envelope(string json)
    {
        if (json.StartsWith(First,StringComparison.Ordinal)) return json;
        using var doc=JsonDocument.Parse(json,new JsonDocumentOptions { AllowDuplicateProperties=false });
        var obj=doc.RootElement;
        if (obj.ValueKind!=JsonValueKind.Object || !obj.TryGetProperty("version",out var v) ||
            v.ValueKind!=JsonValueKind.Number || !v.TryGetInt32(out int version) || version!=1 ||
            obj.TryGetProperty("stamp",out _)) throw new JsonException("unknown form");
        using var stream=new System.IO.MemoryStream();
        using (var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("version",version);
            foreach(var p in obj.EnumerateObject()) if(!p.NameEquals("version")) p.WriteTo(w);
            w.WriteEndObject();
        }
        string ordered=Encoding.UTF8.GetString(stream.GetBuffer(),0,checked((int)stream.Length));
        return ordered.StartsWith(First,StringComparison.Ordinal)?ordered:throw new JsonException("unknown form");
    }

    public const double Again = 30; const string First = "{\"version\":1,"; public const string None = "{\"version\":0}";
    sealed record Made(ulong Mark, string Json, string Stamp, bool Whole, double At);
    readonly Lock gate = new(); volatile Made? last;

    public string Get(string? have)
    {
        var seen = last; if (seen == null) gate.Enter(); else if (!gate.TryEnter()) return Say(seen, have);
        try
        {
            var old = last;
            try
            {
                var now = mark(); if (old == null || old.Mark != now || !old.Whole && clock() - old.At > Again) { var (json, whole) = build(); json=Envelope(json); var stamp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)), 0, 8); last = old != null && old.Stamp == stamp ? old with { Mark = now, Whole = whole, At = clock() }
                    : new Made(now, First + "\"stamp\":\"" + stamp + "\"," + aside?.Invoke() + json[First.Length..], stamp, whole, clock()); }
            }
            catch (Exception e) { trouble(e.Message); }
            return last is { } made ? Say(made, have) : None;
        }
        finally { gate.Exit(); }
    }
    static string Say(Made m, string? have) => have == m.Stamp ? First + "\"same\":true}" : m.Json;
}
