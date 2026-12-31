#nullable enable
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace XicarusJei;

// This route is per session and read-only. Keep it out of the shared links / prices cache.
// Only build IDs, names, template IDs and comparison keys leave the server.
[Injectable]
public sealed class BuildRouter(JsonUtil json, ProfileHelper helper, TemplateTable templates, ILogger<BuildRouter>? log = null)
    : StaticRouter(
        json,
        [new RouteAction(
            "/xicarus/jei/builds",
            (url, input, session, outgoing, cancel) => new ValueTask<object>(SavedBuilds.Read(session, helper, templates, log)),
            typeof(LinksRequest))]);

internal static class SavedBuilds
{
    const string Missing = "{\"Version\":0}";
    // The list is asked for again and again. Every fault is told once.
    static readonly HashSet<string> told = new(StringComparer.Ordinal);
    static void Tell(ILogger? log, string fault)
    {
        lock (told)
            if (log == null || told.Count >= 256 || !told.Add(fault))
                return;
        log.LogWarning("JEI: saved build {Reason}", fault);
    }

    internal static string Read(MongoId session, ProfileHelper helper, TemplateTable templates, ILogger? log = null)
    {
        if (session.IsEmpty)
            return Missing;
        try
        {
            var profile = helper.GetFullProfile(session);
            if (profile?.CharacterData?.PmcData == null
                || !ReferenceEquals(profile.CharacterData.PmcData, helper.GetPmcProfile(session)))
                return Missing;
            return Snapshot(profile, templates, log);
        }
        catch
        {
            return Missing;
        }
    }

    internal static string Snapshot(SptProfile profile, TemplateTable templates, ILogger? log = null)
    {
        var result = new EditorList
        {
            Version = 1
        };
        var all = profile.UserBuildData?.WeaponBuilds?.ToArray() ?? [];
        if (all.Length > 4096)
            return Missing;
        var seen = new HashSet<MongoId>();
        foreach (var build in all)
        {
            if (build == null || build.Id.IsEmpty || !seen.Add(build.Id))
                return Missing;
            var name = build.Name?.Trim();
            var item = new EditorRow
            {
                Id = build.Id.ToString(),
                Name = string.IsNullOrEmpty(name)
                    ? ""
                    : name.Length > 140 ? name[..(char.IsHighSurrogate(name[139]) ? 139 : 140)] : name
            };
            try
            {
                if (build.Items is not { Count: > 0 and <= 500 })
                    throw StashRefusal.Fault("Invalid preset size");
                var rows = build.Items.ToList();
                var root = rows.SingleOrDefault(x => x != null && x.Id == build.Root)
                    ?? throw StashRefusal.Fault("Missing weapon root");
                item.Root = root.Template.ToString();
                var parts = StashBuildKey.Strip(rows, templates.Items);
                if (!string.IsNullOrEmpty(root.ParentId))
                    throw StashRefusal.Fault("Wrong preset root");
                item.Key = StashBuildKey.Of(parts) ?? throw StashRefusal.Fault("Invalid preset tree");
                item.Parts = parts.Select(p => p.Template.ToString()).ToArray();
            }
            catch (StashRefusal stashRefusal)
            {
                item.Error = stashRefusal.Caption;
                if (stashRefusal.Detail != null)
                    Tell(log, item.Id + ": " + stashRefusal.Detail);
            }
            catch (Exception error)
            {
                item.Error = Reasons.Preset;
                Tell(log, item.Id + ": " + Reasons.Detail(error));
            }

            result.Items.Add(item);
        }

        return JsonSerializer.Serialize(result);
    }
}
