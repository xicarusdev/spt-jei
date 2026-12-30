#nullable enable
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XicarusJei;

public sealed class ServerConfig
{
    [JsonPropertyName("AllowGiving")] public bool AllowGiving { get; set; } = true;
    [JsonIgnore] public string? Trouble { get; private set; }

    static readonly JsonSerializerOptions Loose = new() { ReadCommentHandling=JsonCommentHandling.Skip, AllowTrailingCommas=true, PropertyNameCaseInsensitive=true };

    internal static ServerConfig Load(string file)
    {
        if (!File.Exists(file)) return new();
        try { return JsonSerializer.Deserialize<ServerConfig>(File.ReadAllText(file),Loose) ?? throw new JsonException("empty"); }
        catch (Exception e) { return new() { AllowGiving=false, Trouble=e.Message }; }
    }
    internal static ServerConfig Ensure(string file)
    {
        try { if (!File.Exists(file)) File.WriteAllText(file,"{\n  \"AllowGiving\": true\n}\n"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Load(file);
    }
    static readonly Lazy<ServerConfig> own = new(() => Ensure(Path.Combine(Path.GetDirectoryName(typeof(ServerConfig).Assembly.Location) ?? AppContext.BaseDirectory,"config.json")));
    internal static ServerConfig Own => own.Value;
}
