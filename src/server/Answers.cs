#nullable enable
// Keeps the finished answer. Made once, made again only when the tables are really different, always replaced as a whole; after
// a fault the last good one stays.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XicarusJei;

// aside: fields that belong to an answer but do not make it a new one, like its time
// mark: a number for everything the answer is made of, there is no other reason to make it again. build: the text, and whether
// everything in it could be found out (else it is tried again later)
public sealed class Answers(
    Func<ulong> mark,
    Func<(string json, bool whole)> build,
    Func<double> clock,
    Action<string> trouble,
    Func<string>? aside = null)
{
    static readonly JsonSerializerOptions Short = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    internal static string Serialize<T>(T data) => JsonSerializer.Serialize(data, Short);

    // Preserve the fast path for normal large answers. Object field order is not
    // part of the JSON protocol. An older or differently ordered v1 payload
    // must not silently disable recipes or item safety on the client.
    static string Envelope(string json)
    {
        if (json.StartsWith(First, StringComparison.Ordinal))
            return json;
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var obj = doc.RootElement;
        if (obj.ValueKind != JsonValueKind.Object
            || !obj.TryGetProperty("version", out var jsonElement)
            || jsonElement.ValueKind != JsonValueKind.Number
            || !jsonElement.TryGetInt32(out int version)
            || version != 1
            || obj.TryGetProperty("stamp", out _))
            throw new JsonException("unknown form");
        using var stream = new System.IO.MemoryStream();
        using (var utf8JsonWriter = new Utf8JsonWriter(stream))
        {
            utf8JsonWriter.WriteStartObject();
            utf8JsonWriter.WriteNumber("version", version);
            foreach (var jsonProperty in obj.EnumerateObject())
                if (!jsonProperty.NameEquals("version"))
                    jsonProperty.WriteTo(utf8JsonWriter);
            utf8JsonWriter.WriteEndObject();
        }

        string ordered = Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length));
        return ordered.StartsWith(First, StringComparison.Ordinal) ? ordered : throw new JsonException("unknown form");
    }

    public const double Again = 30;
    const string First = "{\"version\":1,";
    public const string None = "{\"version\":0}";
    sealed record Made(ulong Mark, string Json, string Stamp, bool Whole, double At);
    readonly Lock gate = new();
    volatile Made? last;

    // have: the stamp of what the asker has already
    public string Get(string? have)
    {
        // while one makes a new answer the others get the last one. Looked at once only: it may be filled in between, and then
        // nobody would have the lock
        var seen = last;
        if (seen == null)
            gate.Enter();
        else if (!gate.TryEnter())
            return Say(seen, have);
        try
        {
            var old = last;
            try
            {
                var now = mark();
                if (old == null || old.Mark != now || !old.Whole && clock() - old.At > Again)
                {
                    var(json, whole) = build();
                    json = Envelope(json);
                    var stamp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)), 0, 8);
                    last = old != null && old.Stamp == stamp ? old with
                    {
                        Mark = now,
                        Whole = whole,
                        At = clock()
                    }

                    : new Made(
                        now,
                        First + "\"stamp\":\"" + stamp + "\"," + aside?.Invoke() + json[First.Length..],
                        stamp,
                        whole,
                        clock());
                }
            }
            catch (Exception error)
            {
                trouble(error.Message);
            }

            return last is { } made ? Say(made, have) : None;
        }
        finally
        {
            gate.Exit();
        }
    }

    static string Say(Made m, string? have) => have == m.Stamp ? First + "\"same\":true}" : m.Json;
}
