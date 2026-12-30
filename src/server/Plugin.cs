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
    public Task OnLoadAsync(CancellationToken cancel) { links.Begin(); return Task.CompletedTask; }
}

public record LinksRequest : IRequestData { [JsonPropertyName("have")] public string? Have { get; set; } }

[Injectable]
public class LinkRouter(JsonUtil json, LinkService links) : StaticRouter(json, [
    new RouteAction("/xicarus/jei/links", (url, request, session, output, ct) => new ValueTask<object>(links.Answer((request as LinksRequest)?.Have)), typeof(LinksRequest)),
    new RouteAction("/xicarus/jei/prices", (url, request, session, output, ct) => new ValueTask<object>(links.Prices((request as LinksRequest)?.Have)), typeof(LinksRequest)),
    new RouteAction("/xicarus/jei/english", (url, request, session, output, ct) => new ValueTask<object>(links.English((request as LinksRequest)?.Have)), typeof(LinksRequest))
]);

[Injectable(InjectionType.Singleton)]
public class LinkService(TemplateTable templates, GlobalTable globals, HideoutTable hideout, TradersTable traders, ModItemCacheService modItems, IReadOnlyList<SptMod> mods, RagfairServerHelper ragfair, ILogger<LinkService> log, SPTarkov.Server.Core.Loaders.BundleLoader bundles, SPTarkov.Server.Core.Services.Locales.LocaleService words)
{
    Answers? answers, prices, english; ModScan? scanned; bool resolving;
    Dictionary<string,string> madeBy = [];
    ModScan Scan => LazyInitializer.EnsureInitialized(ref scanned, () => new ModScan(Vanilla,
        todo => ModNames.Find(todo,new Dictionary<string,string>(),mods.Where(Whole).Select(m=>new KeyValuePair<string,string>(m.ModMetadata.Name,m.Directory)),Warn,Models(todo)), Warn,
        known=> { try { return Unnamed(known).todo; } catch(Exception e) { Warn("Mod names: "+e.Message); return []; } }));
    static bool Whole(SptMod? m) => m?.ModMetadata is { } d && !string.IsNullOrWhiteSpace(d.ModGuid) && !string.IsNullOrWhiteSpace(d.Name);
    static string Folder(string? path) => Path.GetFileName((path ?? "").Replace('\\','/').TrimEnd('/'));
    Dictionary<string,string> Models(HashSet<string> todo)
    {
        var made=new Dictionary<string,string>(); var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var owner=mods.Where(Whole).GroupBy(m=>Folder(m.Directory),StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First().ModMetadata.Name,StringComparer.OrdinalIgnoreCase);
        foreach(var b in bundles.GetBundles()) if(b?.FileName is { Length:>0 } f && owner.TryGetValue(Folder(b.ModPath),out var name)) files[f.Replace('\\','/')]=name;
        foreach(var (id,item) in templates.Items) if(item?.Properties?.Prefab?.Path is { Length:>0 } p && todo.Contains(id.ToString()) && files.TryGetValue(p.Replace('\\','/'),out var m)) made[id.ToString()]=m;
        return made;
    }
    public string English(string? have) => LazyInitializer.EnsureInitialized(ref english, () => new Answers(
        () => (ulong)templates.Items.Count+1, () =>
        {
            var d=new English { Version=LinkData.Now }; var all=words.GetLocaleDb("en");
            foreach(var (id,item) in templates.Items)
            {
                if(item==null || item.Type=="Node") continue; var key=id.ToString();
                var name=all.GetValueOrDefault(key+" Name"); var brief=all.GetValueOrDefault(key+" ShortName");
                if(!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(brief)) d.Names[key]=(name??brief)+"\n"+(brief??name);
            }
            return (Answers.Serialize(d),true);
        }, () => Environment.TickCount64 / 1000.0, why => log.LogError("JEI, no English names: {Why}", why))).Get(have);
    static HashSet<string> Vanilla()
    {
        string Table(string file) { var own = Path.Combine(AppContext.BaseDirectory, "SPT_Data", "database", "templates", file); return File.Exists(own) ? own : Path.Combine(Environment.CurrentDirectory, "SPT_Data", "database", "templates", file); }
        var ids = ModNames.Vanilla(Table("items.json")); ids.UnionWith(ModNames.Vanilla(Table("quests.json"))); return ids;
    }
    internal void Begin()
    {
        if (ServerConfig.Own.Trouble is { } why) Warn("config.json cannot be read, so giving is off: "+why);
        else if (!ServerConfig.Own.AllowGiving) log.LogInformation("JEI: giving is off");
        try { Mods(); } catch (Exception e) { Warn("Mod names: "+e.Message); }
    }
    readonly HashSet<string> hidden=new(StringComparer.Ordinal);
    readonly HashSet<string> seenWarnings=new(StringComparer.Ordinal);
    void Warn(string message)
    {
        lock(seenWarnings)
            if(seenWarnings.Count<256 && seenWarnings.Add(message)) log.LogWarning("JEI: {Reason}",message);
    }
    ulong OwnerKey()
    {
        ulong hash=0;
        foreach(var m in mods.Where(Whole))
        {
            var meta=m.ModMetadata;
            hash=unchecked(hash*1099511628211UL+(uint)HashCode.Combine(meta.ModGuid,meta.Name,meta.Version));
        }
        try
        {
            foreach(var (name,set) in modItems.GetAllCachedModItemIds())
                if(set!=null) foreach(var id in set) hash+=unchecked((uint)HashCode.Combine(name,id)*11400714819323198485UL);
        }
        catch(Exception e) { Warn("Mod registrations: "+e.GetType().Name); }
        return hash;
    }
    IEnumerable<SPTarkov.Server.Core.Models.Eft.Hideout.HideoutArea> Areas() => (hideout.Areas ?? []).Concat(hideout.CustomAreas ?? []);
    ulong LinkMark()=>LinkBuilder.Mark(templates.Items,templates.Handbook,hideout.Production?.Recipes,Areas(),traders,templates.Quests.Values)
        ^LinkBuilder.PresetMark(globals.ItemPresets)^OwnerKey()^Scan.Version*0x9E3779B97F4A7C15UL^Packs();
    ulong Packs()
    {
        ulong hash=14695981039346656037UL;
        void Mix(ulong v)=>hash=unchecked((hash^v)*1099511628211UL);
        foreach(var b in bundles.GetBundles()) { if(b==null) continue; foreach(var c in b.FileName??"") Mix(c); Mix((ulong)b.Size); Mix((ulong)b.ModifiedUtcTicks); Mix((ulong)b.Crc); }
        return hash;
    }

    public string Answer(string? have) => LazyInitializer.EnsureInitialized(ref answers, () => new Answers(
        LinkMark, Build, () => Environment.TickCount64 / 1000.0, why => log.LogError("JEI, no new links: {Why}", why))).Get(have);

    public string Prices(string? have) => LazyInitializer.EnsureInitialized(ref prices, () => new Answers(() => PriceBuilder.Mark(templates.Prices, templates.Handbook)^PriceBuilder.Rules(templates.Items,traders)^PriceBuilder.Taken(templates.Items,Offered), Worth, () => Environment.TickCount64 / 1000.0, why => log.LogError("JEI, no new prices: {Why}", why), () => "\"at\":"+DateTimeOffset.UtcNow.ToUnixTimeSeconds()+",")).Get(have);
    bool Offered(SPTarkov.Server.Core.Models.Common.MongoId id, SPTarkov.Server.Core.Models.Eft.Common.Tables.TemplateItem item) => ragfair.IsItemValidRagfairItem(new(true, item));
    (string, bool) Worth()
    {
        var t = Stopwatch.StartNew(); var d = PriceBuilder.Build(templates.Items, templates.Prices, templates.Handbook, traders, Offered, Warn);
        log.LogInformation("JEI: {Count} prices, {Traders} traders, in {Ms} ms", d.Items.Count, d.Traders.Count, t.ElapsedMilliseconds); return (Answers.Serialize(d), true);
    }

    (string, bool) Build()
    {
        var t = Stopwatch.StartNew(); var skipped = 0; var whole = true;
        void Skip(string why) { skipped++; Warn(why); }
        try { Mods(); } catch (Exception e) { whole=false; madeBy=[]; Warn("Mod names: "+e.Message); }
        var d = LinkBuilder.Build(templates.Items, templates.Handbook, hideout.Production?.Recipes??[], Areas(), traders, templates.Quests.Values, madeBy, Skip);
        LinkBuilder.Presets(d,globals.ItemPresets,templates.Items,Skip);
        try
        {
            var said=words.GetLocaleDb("en"); Dictionary<string,string>? russian=null;
            var n=LinkBuilder.Name(d,templates.Quests.Values,Scan.Vanilla,id=>said.GetValueOrDefault(id+" name"),id=>(russian??=words.GetLocaleDb("ru")).GetValueOrDefault(id+" name"));
            log.LogInformation("JEI: quests without a name: {Steps} in story chapters, {Other} named in Russian only, {Gone} left out, {Bare} of mods",n.steps,n.other,n.gone,n.bare);
        }
        catch(Exception e) { Warn("Quest names: "+e.GetType().Name); }
        d.Indexed=true;
        d.Resolving=resolving; if(resolving) whole=false;
        foreach(var name in d.Mods) d.Folders.Add(mods.Where(Whole).FirstOrDefault(m=>m.ModMetadata.Name==name) is { } mod ? Folder(mod.Directory) : "");
        try { var said=words.GetLocaleDb("en"); foreach(var area in d.Crafts.Select(c=>c.Area).Distinct()) if(said.GetValueOrDefault($"hideout_area_{area}_name")?.Contains("3D Printer",StringComparison.OrdinalIgnoreCase)==true) d.Printers.Add(area); }
        catch(Exception e) { Warn("Station names: "+e.GetType().Name); }
        if(!ServerConfig.Own.AllowGiving) d.Giving=false;
        var appearance=LinkBuilder.Looks(d,templates.Items);
        foreach(var id in d.Hidden.Where(hidden.Add)) log.LogInformation("JEI: {Item} is left out, it loads magazines and has no place for one",id);
        foreach(var bundle in bundles.GetBundles())
        {
            if(bundle?.FileName is not {Length:>0 and <=1024} path || bundle.Size<=0) continue;
            var key=path.Replace('\\','/').ToLowerInvariant();
            if (key.StartsWith('/') || key.Contains(':') || key.Contains(".."))continue;
            d.BundleMarks[key]=$"{bundle.Size:x}:{bundle.ModifiedUtcTicks:x}:{bundle.Crc:x8}";
        }
        d.Revision=Revision()+appearance.ToString("x16");
        log.LogInformation("JEI: {Count} individual bundle marks",d.BundleMarks.Count);
        var s = Answers.Serialize(d);
        log.LogInformation("JEI: {Crafts} crafts, {Offers} offers, {Quests} quests, {Upgrades} upgrades, {Fits} hosts, {Mods} mods, {Kb} KB in {Ms} ms, {Skipped} left out", d.Crafts.Count, d.Offers.Count, d.Quests.Count, d.Upgrades.Count, d.Fits.Count, d.Mods.Count, s.Length / 1024, t.ElapsedMilliseconds, skipped);
        return (s, whole);
    }

    string? catalogVersion;
    string Revision()
    {
        if(catalogVersion==null)
        {
            using var h=System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            void Write(string s)=>h.AppendData(System.Text.Encoding.UTF8.GetBytes(s+"\\n"));
            foreach(var mod in mods.Where(Whole).OrderBy(m=>m.ModMetadata.ModGuid,StringComparer.Ordinal))
            {
                Write($"{mod.ModMetadata.ModGuid} {mod.ModMetadata.Version}");
                try
                {
                    if (!Directory.Exists(mod.Directory) ||
                        (File.GetAttributes(mod.Directory)&FileAttributes.ReparsePoint)!=0) continue;
                    var files=Directory.EnumerateFiles(mod.Directory,"*",new EnumerationOptions {RecurseSubdirectories=true,
                        AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true,MaxRecursionDepth=16});
                    foreach(var f in files.Where(f=>f.EndsWith(".bundle",StringComparison.OrdinalIgnoreCase)||
                        f.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||f.EndsWith("bundles.json",StringComparison.OrdinalIgnoreCase))
                        .OrderBy(f=>f,StringComparer.Ordinal))
                    {
                        var info=new FileInfo(f);
                        Write($"{Path.GetRelativePath(mod.Directory,f)} {info.Length} {info.LastWriteTimeUtc.Ticks}");
                    }
                }
                catch(Exception e) { Warn("Mod picture metadata: "+e.GetType().Name); }
            }
            catalogVersion=Convert.ToHexString(h.GetHashAndReset(),0,12);
        }
        return catalogVersion;
    }

    void Mods()
    {
        if (Scan.Vanilla is not { } vanilla) { Scan.Start(); resolving=Scan.Works; madeBy=Registered(); return; }
        var (modded, known, todo) = Unnamed(vanilla);
        var guessed=Scan.Names(todo); resolving=Scan.Works;
        madeBy=modded.ToDictionary(id=>id,id=>known.GetValueOrDefault(id)??guessed.GetValueOrDefault(id)??"Unknown mod");
    }
    (HashSet<string> modded, Dictionary<string,string> known, HashSet<string> todo) Unnamed(HashSet<string> vanilla)
    {
        var modded = templates.Items.Where(i => i.Value is { } v && v.Type != "Node").Select(i => i.Key.ToString()).Where(i => !vanilla.Contains(i)).ToHashSet(); 
        var known = Registered();
        return (modded, known, modded.Where(k=>!known.ContainsKey(k)).ToHashSet());
    }
    Dictionary<string,string> Registered()
    {
        var known = new Dictionary<string, string>(); var names = new Dictionary<string, string>(); foreach (var m in mods.Where(Whole)) names[m.ModMetadata.ModGuid] = m.ModMetadata.Name;
        try { foreach (var (guid, ids) in modItems.GetAllCachedModItemIds()) if (ids != null && !string.IsNullOrWhiteSpace(guid)) foreach (var id in ids) known[id.ToString()] = names.GetValueOrDefault(guid, guid); }
        catch (Exception e) { Warn("Mod registrations: "+e.GetType().Name); }
        return known;
    }
}
