#nullable enable
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XicarusJei;

// config.json next to the server dll. Read once at the start of the server
public sealed class ServerConfig
{
    // off: this server gives no items, whatever a client asks for
    [JsonPropertyName("AllowGiving")]
    public bool AllowGiving { get; set; } = true;

    [JsonIgnore]
    public string? Trouble { get; private set; }

    static readonly JsonSerializerOptions Loose = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true
    };

    // no file: the usual. A file that cannot be read may have said no, so it counts as no
    internal static ServerConfig Load(string file)
    {
        if (!File.Exists(file))
            return new();
        try
        {
            return JsonSerializer.Deserialize<ServerConfig>(File.ReadAllText(file), Loose) ?? throw new JsonException("empty");
        }
        catch (Exception error)
        {
            return new()
            {
                AllowGiving = false,
                Trouble = error.Message
            };
        }
    }

    // written at the first start and not part of the package: an update never switches on again what somebody switched off
    internal static ServerConfig Ensure(string file)
    {
        try
        {
            if (!File.Exists(file))
                File.WriteAllText(file, "{\n  \"AllowGiving\": true\n}\n");
        }
        catch (Exception error)when (error is IOException or UnauthorizedAccessException)
        {
        } // a folder that cannot be written: the usual

        return Load(file);
    }

    static readonly Lazy<ServerConfig> own = new(() => Ensure(Path.Combine(
        Path.GetDirectoryName(typeof(ServerConfig).Assembly.Location) ?? AppContext.BaseDirectory,
        "config.json")));
    internal static ServerConfig Own => own.Value;
}
