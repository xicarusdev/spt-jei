#nullable enable
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Ragfair;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Modding;
using SPTarkov.Server.Core.Utils;
using Path = System.IO.Path;
using Range = SemanticVersioning.Range;
using Version = SemanticVersioning.Version;

namespace XicarusJei;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = About.Id;
    public string Name { get; init; } = About.Name;
    public string Author { get; init; } = About.Author;
    public List<string>? Contributors { get; init; } = [];
    public Version Version { get; init; } = new(About.Version);
    public Range SptVersion { get; init; } = new("~5.0.0");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; } = [];
    public Dictionary<string, Range>? ModDependencies { get; init; } = new();
    public string? Url { get; init; } = About.Url.Length > 0 ? About.Url : null;
    public string License { get; init; } = About.License.Length > 0 ? About.License : "not set yet";
}

[Injectable(TypePriority = int.MaxValue)]
public sealed class Begin(LinkService links) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancel)
    {
        links.Begin();
        return Task.CompletedTask;
    }
}

public record LinksRequest : IRequestData
{
    [JsonPropertyName("have")]
    public string? Have { get; set; }
}

// three questions: /xicarus/jei/links, how things hang together, /prices, that changes by itself while the server runs, and
// /english, the English names for a game in another language. Reads the tables, never a profile
[Injectable]
public class LinkRouter(JsonUtil json, LinkService links)
    : StaticRouter(
        json,
        [
            new RouteAction(
                "/xicarus/jei/links",
                (url, request, session, output, ct) => new ValueTask<object>(links.Answer((request as LinksRequest)?.Have)),
                typeof(LinksRequest)),
            new RouteAction(
                "/xicarus/jei/prices",
                (url, request, session, output, ct) => new ValueTask<object>(links.Prices((request as LinksRequest)?.Have)),
                typeof(LinksRequest)),
            new RouteAction(
                "/xicarus/jei/english",
                (url, request, session, output, ct) => new ValueTask<object>(links.English((request as LinksRequest)?.Have)),
                typeof(LinksRequest))
        ]);

[Injectable(InjectionType.Singleton)]
public class LinkService(
    TemplateTable templates,
    GlobalTable globals,
    HideoutTable hideout,
    TradersTable traders,
    ModItemCacheService modItems,
    IReadOnlyList<SptMod> mods,
    RagfairServerHelper ragfair,
    ILogger<LinkService> log,
    SPTarkov.Server.Core.Loaders.BundleLoader bundles,
    SPTarkov.Server.Core.Services.Locales.LocaleService words)
{
    Answers? answers, prices, english;
    ModScan? scanned;
    bool resolving;
    Dictionary<string, string> madeBy = [];
    ModScan Scan
        => LazyInitializer.EnsureInitialized(
            ref scanned,
            () => new ModScan(
                Vanilla,
                todo => ModNames.Find(
                    todo,
                    new Dictionary<string, string>(),
                    mods.Where(Whole).Select(m => new KeyValuePair<string, string>(m.ModMetadata.Name, m.Directory)),
                    Warn,
                    Models(todo)),
                Warn,
                known =>
    {
        try
        {
            return Unnamed(known).todo;
        }
        catch (Exception error)
        {
            Warn("Mod names: " + error.Message);
            return[];
        }
    }));

    static bool Whole(SptMod? m)
        => m?.ModMetadata is { } modMetadata
            && !string.IsNullOrWhiteSpace(modMetadata.ModGuid)
            && !string.IsNullOrWhiteSpace(modMetadata.Name);
    static string Folder(string? path) => Path.GetFileName((path ?? "").Replace('\\', '/').TrimEnd('/'));
    // id -> the mod that brings its model file
    Dictionary<string, string> Models(HashSet<string> todo)
    {
        var made = new Dictionary<string, string>();
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var owner = mods.Where(Whole).GroupBy(m => Folder(m.Directory), StringComparer.OrdinalIgnoreCase).ToDictionary(
            g => g.Key,
            g => g.First().ModMetadata.Name,
            StringComparer.OrdinalIgnoreCase);
        foreach (var bundleInfo in bundles.GetBundles())
            if (bundleInfo?.FileName is { Length: > 0 } text && owner.TryGetValue(Folder(bundleInfo.ModPath), out var name))
                files[text.Replace('\\', '/')] = name;
        foreach (var(id, item)in templates.Items)
            if (item?.Properties?.Prefab?.Path is { Length: > 0 } textP
                && todo.Contains(id.ToString())
                && files.TryGetValue(textP.Replace('\\', '/'), out var textM))
                made[id.ToString()] = textM;
        return made;
    }

    public string English(string? have)
        => LazyInitializer.EnsureInitialized(ref english, () => new Answers(() => (ulong)templates.Items.Count + 1, () =>
    {
        var englishD = new English
        {
            Version = LinkData.Now
        };
        var all = words.GetLocaleDb("en");
        foreach (var(id, item)in templates.Items)
        {
            if (item == null || item.Type == "Node")
                continue;
            var key = id.ToString();
            var name = all.GetValueOrDefault(key + " Name");
            var brief = all.GetValueOrDefault(key + " ShortName");
            if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(brief))
                englishD.Names[key] = (name ?? brief) + "\n" + (brief ?? name);
        }

        return (Answers.Serialize(englishD), true);
    }, () => Environment.TickCount64 / 1000.0, why => log.LogError("JEI, no English names: {Why}", why))).Get(have);
    static HashSet<string> Vanilla()
    {
        string Table(string file)
        {
            var own = Path.Combine(AppContext.BaseDirectory, "SPT_Data", "database", "templates", file);
            return File.Exists(own) ? own : Path.Combine(Environment.CurrentDirectory, "SPT_Data", "database", "templates", file);
        }

        var ids = ModNames.Vanilla(Table("items.json"));
        ids.UnionWith(ModNames.Vanilla(Table("quests.json")));
        return ids;
    }

    // at the start of the server, when all mods have made their items
    internal void Begin()
    {
        if (ServerConfig.Own.Trouble is { } why)
            Warn("config.json cannot be read, so giving is off: " + why);
        else if (!ServerConfig.Own.AllowGiving)
            log.LogInformation("JEI: giving is off");
        try
        {
            Mods();
        }
        catch (Exception error)
        {
            Warn("Mod names: " + error.Message);
        }
    }

    readonly HashSet<string> hidden = new(StringComparer.Ordinal);
    readonly HashSet<string> seenWarnings = new(StringComparer.Ordinal);
    void Warn(string message)
    {
        lock (seenWarnings)
            if (seenWarnings.Count < 256 && seenWarnings.Add(message))
                log.LogWarning("JEI: {Reason}", message);
    }

    ulong OwnerKey()
    {
        ulong hash = 0;
        foreach (var sptMod in mods.Where(Whole))
        {
            var meta = sptMod.ModMetadata;
            hash = unchecked(hash * 1099511628211UL + (uint)HashCode.Combine(meta.ModGuid, meta.Name, meta.Version));
        }

        try
        {
            foreach (var(name, set)in modItems.GetAllCachedModItemIds())
                if (set != null)
                    foreach (var id in set)
                        hash += unchecked((uint)HashCode.Combine(name, id) * 11400714819323198485UL);
        }
        catch (Exception error)
        {
            Warn("Mod registrations: " + error.GetType().Name);
        }

        return hash;
    }

    // the server keeps the stations that mods add in a list of their own
    IEnumerable<SPTarkov.Server.Core.Models.Eft.Hideout.HideoutArea> Areas()
        => (hideout.Areas ?? []).Concat(hideout.CustomAreas ?? []);
    ulong LinkMark()
        => LinkBuilder.Mark(
            templates.Items,
            templates.Handbook,
            hideout.Production?.Recipes,
            Areas(),
            traders,
            templates.Quests.Values)
            ^ LinkBuilder.PresetMark(globals.ItemPresets)
            ^ OwnerKey()
            ^ Scan.Version * 0x9E3779B97F4A7C15UL
            ^ Packs();
    // the registered bundles, a mod can add one later
    ulong Packs()
    {
        ulong hash = 14695981039346656037UL;
        void Mix(ulong v) => hash = unchecked((hash ^ v) * 1099511628211UL);
        foreach (var bundleInfo in bundles.GetBundles())
        {
            if (bundleInfo == null)
                continue;
            foreach (var c in bundleInfo.FileName ?? "")
                Mix(c);
            Mix((ulong)bundleInfo.Size);
            Mix((ulong)bundleInfo.ModifiedUtcTicks);
            Mix((ulong)bundleInfo.Crc);
        }

        return hash;
    }

    public string Answer(string? have)
        => LazyInitializer.EnsureInitialized(
            ref answers,
            () => new Answers(
                LinkMark,
                Build,
                () => Environment.TickCount64 / 1000.0,
                why => log.LogError("JEI, no new links: {Why}", why))).Get(have);

    // read at the time of asking. Whoever writes prices into the table, this mod knows nobody
    public string Prices(string? have)
        => LazyInitializer.EnsureInitialized(
            ref prices,
            () => new Answers(
                () => PriceBuilder.Mark(templates.Prices, templates.Handbook)
                    ^ PriceBuilder.Rules(templates.Items, traders)
                    ^ PriceBuilder.Taken(templates.Items, Offered),
                Worth,
                () => Environment.TickCount64 / 1000.0,
                why => log.LogError("JEI, no new prices: {Why}", why),
                () => "\"at\":" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() + ",")).Get(have);
    bool Offered(SPTarkov.Server.Core.Models.Common.MongoId id, SPTarkov.Server.Core.Models.Eft.Common.Tables.TemplateItem item)
        => ragfair.IsItemValidRagfairItem(new(true, item));
    (string, bool) Worth()
    {
        var stopwatch = Stopwatch.StartNew();
        var priceData = PriceBuilder.Build(templates.Items, templates.Prices, templates.Handbook, traders, Offered, Warn);
        log.LogInformation(
            "JEI: {Count} prices, {Traders} traders, in {Ms} ms",
            priceData.Items.Count,
            priceData.Traders.Count,
            stopwatch.ElapsedMilliseconds);
        return (Answers.Serialize(priceData), true);
    }

    (string, bool) Build()
    {
        var stopwatch = Stopwatch.StartNew();
        var skipped = 0;
        var whole = true;
        void Skip(string why)
        {
            skipped++;
            Warn(why);
        }

        try
        {
            Mods();
        }
        catch (Exception error)
        {
            whole = false;
            madeBy = [];
            Warn("Mod names: " + error.Message);
        }

        var linkData = LinkBuilder.Build(
            templates.Items,
            templates.Handbook,
            hideout.Production?.Recipes ?? [],
            Areas(),
            traders,
            templates.Quests.Values,
            madeBy,
            Skip);
        LinkBuilder.Presets(linkData, globals.ItemPresets, templates.Items, Skip);
        try
        {
            // the game was written in Russian: a few names are only there
            var said = words.GetLocaleDb("en");
            Dictionary<string, string>? russian = null;
            var n = LinkBuilder.Name(
                linkData,
                templates.Quests.Values,
                Scan.Vanilla,
                id => said.GetValueOrDefault(id + " name"),
                id => (russian ??= words.GetLocaleDb("ru")).GetValueOrDefault(id + " name"));
            log.LogInformation(
                "JEI: quests without a name: {Steps} in story chapters, {Other} named in Russian only, {Gone} left out, {Bare} of mods",
                n.steps,
                n.other,
                n.gone,
                n.bare);
        }
        catch (Exception error)
        {
            Warn("Quest names: " + error.GetType().Name);
        }

        linkData.Indexed = true;
        linkData.Resolving = resolving;
        if (resolving)
            whole = false;
        foreach (var name in linkData.Mods)
            linkData.Folders.Add(mods.Where(Whole).FirstOrDefault(m => m.ModMetadata.Name == name)is { } mod
                ? Folder(mod.Directory)
                : "");
        try
        {
            var said = words.GetLocaleDb("en");
            foreach (var area in linkData.Crafts.Select(c => c.Area).Distinct())
                if (said.GetValueOrDefault($"hideout_area_{area}_name")?.Contains(
                    "3D Printer",
                    StringComparison.OrdinalIgnoreCase)
                    == true)
                    linkData.Printers.Add(area);
        }
        catch (Exception error)
        {
            Warn("Station names: " + error.GetType().Name);
        }

        if (!ServerConfig.Own.AllowGiving)
            linkData.Giving = false;
        var appearance = LinkBuilder.Looks(linkData, templates.Items);
        foreach (var id in linkData.Hidden.Where(hidden.Add))
            log.LogInformation("JEI: {Item} is left out, it loads magazines and has no place for one", id);
        // Use the active registration, including overrides. Do not send local filesystem paths.
        foreach (var bundle in bundles.GetBundles())
        {
            if (bundle?.FileName is not { Length: > 0 and <= 1024 } path || bundle.Size <= 0)
                continue;
            var key = path.Replace('\\', '/').ToLowerInvariant();
            if (key.StartsWith('/') || key.Contains(':') || key.Contains(".."))
                continue;
            linkData.BundleMarks[key] = $"{bundle.Size:x}:{bundle.ModifiedUtcTicks:x}:{bundle.Crc:x8}";
        }

        linkData.Revision = Revision() + appearance.ToString("x16");
        log.LogInformation("JEI: {Count} individual bundle marks", linkData.BundleMarks.Count);
        var s = Answers.Serialize(linkData);
        log.LogInformation(
            "JEI: {Crafts} crafts, {Offers} offers, {Quests} quests, {Upgrades} upgrades, {Fits} hosts, {Mods} mods, {Kb} KB in {Ms} ms, {Skipped} left out",
            linkData.Crafts.Count,
            linkData.Offers.Count,
            linkData.Quests.Count,
            linkData.Upgrades.Count,
            linkData.Fits.Count,
            linkData.Mods.Count,
            s.Length / 1024,
            stopwatch.ElapsedMilliseconds,
            skipped);
        return (s, whole);
    }

    string? catalogVersion;
    string Revision()
    {
        // No file paths or package data leave the server. This stamp covers a changed pack
        // even when its manifests use zero for the game asset CRC.
        if (catalogVersion == null)
        {
            using var h = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            void Write(string s) => h.AppendData(System.Text.Encoding.UTF8.GetBytes(s + "\\n"));
            foreach (var mod in mods.Where(Whole).OrderBy(m => m.ModMetadata.ModGuid, StringComparer.Ordinal))
            {
                Write($"{mod.ModMetadata.ModGuid} {mod.ModMetadata.Version}");
                try
                {
                    if (!Directory.Exists(mod.Directory) || (File.GetAttributes(mod.Directory) & FileAttributes.ReparsePoint) != 0)
                        continue;
                    var files = Directory.EnumerateFiles(
                        mod.Directory,
                        "*",
                        new EnumerationOptions
                        {
                            RecurseSubdirectories = true,
                            AttributesToSkip = FileAttributes.ReparsePoint,
                            IgnoreInaccessible = true,
                            MaxRecursionDepth = 16
                        });
                    foreach (var text in files.Where(f => f.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith("bundles.json", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal))
                    {
                        var info = new FileInfo(text);
                        Write($"{Path.GetRelativePath(mod.Directory, text)} {info.Length} {info.LastWriteTimeUtc.Ticks}");
                    }
                }
                catch (Exception error)
                {
                    Warn("Mod picture metadata: " + error.GetType().Name);
                }
            }

            catalogVersion = Convert.ToHexString(h.GetHashAndReset(), 0, 12);
        }

        return catalogVersion;
    }

    void Mods()
    {
        // What the game itself has is not known yet, or cannot be read: then only registered items are called a mod's.
        if (Scan.Vanilla is not { } vanilla)
        {
            Scan.Start();
            resolving = Scan.Works;
            madeBy = Registered();
            return;
        }

        var(modded, known, todo) = Unnamed(vanilla);
        var guessed = Scan.Names(todo);
        resolving = Scan.Works;
        madeBy = modded.ToDictionary(
            id => id,
            id => known.GetValueOrDefault(id) ?? guessed.GetValueOrDefault(id) ?? "Unknown mod");
    }

    // the items the game itself does not have, the authors that are registered, and the items nobody has registered
    (HashSet<string> modded, Dictionary<string, string> known, HashSet<string> todo) Unnamed(HashSet<string> vanilla)
    {
        var modded = templates.Items
            .Where(i => i.Value is { } templateItem && templateItem.Type != "Node")
            .Select(i => i.Key.ToString())
            .Where(i => !vanilla.Contains(i))
            .ToHashSet();
        var known = Registered();
        // Always apply new registrations. The optional file scan is needed only when
        // the set of unknown ids changes. An uncertain author must not hide a real item.
        return (modded, known, modded.Where(k => !known.ContainsKey(k)).ToHashSet());
    }

    // what mods have made through the server's own service
    Dictionary<string, string> Registered()
    {
        var known = new Dictionary<string, string>();
        var names = new Dictionary<string, string>();
        foreach (var sptMod in mods.Where(Whole))
            names[sptMod.ModMetadata.ModGuid] = sptMod.ModMetadata.Name;
        try
        {
            foreach (var(guid, ids)in modItems.GetAllCachedModItemIds())
                if (ids != null && !string.IsNullOrWhiteSpace(guid))
                    foreach (var id in ids)
                        known[id.ToString()] = names.GetValueOrDefault(guid, guid);
        }
        catch (Exception error)
        {
            Warn("Mod registrations: " + error.GetType().Name);
        }

        return known;
    }
}
