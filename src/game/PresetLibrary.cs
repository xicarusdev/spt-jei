#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using SPTushonka.Common.Http;
using SPTushonka.Reflection.Utils;
using UnityEngine;

namespace XicarusJei;

internal static class PresetLibrary
{
    static Browser B => Data.Browser;

    static List<Entry> basic;
    static Dictionary<string, ItemFact> facts;
    static BuildIndex index;
    static Task<EditorList> requested;
    static IntPtr session;
    static bool wanted;
    static double allowed, deadline;
    static string stamp;
    static double Now => Time.realtimeSinceStartupAsDouble;
    static IntPtr Session => PatchConstants.BackEndSession?.Pointer ?? IntPtr.Zero;

    internal static bool PictureId(string id) => id is { Length: 24 } && id[0] == 'p';
    internal static Entry Picture(string id) => index?.Picture(id);
    internal static Entry Match(Wish w) => index?.Match(w);
    internal static void Ask()
    {
        wanted = true;
    }

    internal static void Invalidate()
    {
        index = null;
        work = null;
        whole = false;
        compare = null;
        taking.Drop();
        reading.Drop();
        basic = null;
        facts = null;
        stamp = null;
        session = IntPtr.Zero;
        requested = null;
        allowed = 0;
        wanted = true;
        B.BuildTiles = null;
    }

    internal static void Bind(List<Entry> items, Dictionary<string, ItemFact> catalog)
    {
        // Bind republishes a base-only catalog. Even a matching signature must restore saved rows.
        requested = null;
        compare = null;
        reading.Drop();
        stamp = null;
        allowed = deadline = 0;
        B.BuildStatus = null;
        basic = items;
        facts = catalog;
        session = Session;
        Publish(Array.Empty<LinkPreset>(), true);
        wanted = true;
    }

    // Matching all builds and sorting the whole list takes about two frames, so another thread does it. Nothing of the game is
    // touched there.
    // Until it is ready the list before stays. A newer one takes its place, and stays a full one if that was.
    sealed record Work(BuildIndex Index, Catalog.Roster Roster);
    static Task<Work> work;
    static bool whole;
    static void Publish(IEnumerable<LinkPreset> own, bool full)
    {
        whole = full || whole && work != null;
        var(items, catalog, links, saved) = (basic, facts, B.Links?.Data, own.ToArray());
        // the words of the game are asked here, the other thread only compares
        var search = new SearchData
        {
            Links = B.Links,
            Traders = links?.Traders.Keys.ToDictionary(t => t, t => new[] { Words.Of("trader:" + t) })
        };
        work = Task.Run(() =>
        {
            var made = new BuildIndex(items, catalog, links, saved);
            return new Work(made, Catalog.Prepare(items.Concat(made.Entries), search));
        });
    }

    // every frame: takes over what is ready
    internal static void Poll()
    {
        if (Panel.Busy)
            return;
        if (taking.Busy)
        {
            var since = Plugin.Clock;
            taking.Step(Runner.Share(Plugin.Budget.Value), 1);
            Plugin.Time("take list", since);
            return;
        }

        if (work is not { IsCompleted: true } done)
            return;
        work = null;
        var full = whole;
        whole = false;
        if (done.IsFaulted)
        {
            Runner.Trouble("list", done.Exception.GetBaseException());
            return;
        }

        taking.Begin(Take(done.Result, full));
    }

    static readonly HashSet<string> told = new(StringComparer.Ordinal);
    // The list itself changes in one step, what follows from it has its own frames
    static IEnumerator<int> Take(Work ready, bool full)
    {
        var current = ready.Index;
        // Reuse verified sizes and runtime rejections for trees that have not changed.
        // A full catalog reload checks the installed content from scratch.
        if (!full && index != null)
            foreach (var e in current.Entries)
            {
                var old = index.Picture(e.Image);
                if (e.Broken || old == null || old.Id != e.Id || old.Key != e.Key || old.BuildKey != e.BuildKey)
                    continue;
                e.Broken = old.Broken;
                e.Reason = old.Reason;
                e.Wide = old.Wide;
                e.High = old.High;
                e.Weight = old.Weight;
            }

        index = current;
        foreach (var fault in current.Faults)
            if (told.Count < 512 && told.Add(fault))
                Runner.Trouble("preset", fault);
        B.BuildTiles = current;
        B.Catalog.Take(ready.Roster);
        if (full)
        {
            B.Groups = Items.Groups(B);
            B.Renew();
            yield return 1;
            Album.List(B.Catalog.All);
        }
        else
        {
            B.RosterChanged();
            yield return 1;
            Album.Revise(B.Catalog.All);
        }
    }

    static async Task<EditorList> Read()
    {
        try
        {
            var response = await RequestHandler.PostJsonAsync("/xicarus/jei/builds", "{}").ConfigureAwait(false);
            return EditorList.Parse(response);
        }
        catch
        {
            return null;
        } // Server may still be on lookup-only builds. Never fall back to a stock gun.
    }

    internal static void Tick()
    {
        if (basic == null || !Panel.Showing || Panel.Busy)
            return;
        var now = Now;
        var here = Session;
        if (here != session)
        {
            reading.Drop();
            session = here;
            requested = null;
            compare = null;
            stamp = null;
            allowed = 0;
            wanted = true;
            Publish(Array.Empty<LinkPreset>(), false);
        }

        if (here == IntPtr.Zero)
            return;
        if (compare is { } found)
        {
            if (!found.IsCompleted)
                return;
            compare = null;
            if (found.IsFaulted)
            {
                Runner.Trouble("builds", found.Exception.GetBaseException());
                return;
            }

            Compared(found.Result);
            return;
        }

        if (requested == null)
        {
            if (!wanted || now < allowed)
                return;
            wanted = false;
            allowed = now + .4;
            deadline = now + 12;
            requested = Read();
            if (stamp == null)
            {
                B.BuildStatus = "Checking builds";
                B.Touch();
            }

            return;
        }

        if (!requested.IsCompleted && now < deadline)
            return;
        var response = requested.IsCompletedSuccessfully ? requested.Result : null;
        // the player's builds, some in every frame
        if (!reading.Busy)
            reading.Begin(OwnBuilds.Rows(rows = new()));
        bool have = true;
        try
        {
            if (!reading.Step(Runner.Share(Plugin.Budget.Value), int.MaxValue))
                return;
        }
        catch
        {
            have = false;
            rows = new();
        }

        var raw = rows;
        rows = null;
        requested = null;
        compare = Task.Run(() =>
        {
            var own = BuildIndex.MatchSaved(raw, response);
            // Avoid changing the list or touching picture caches when the editor is unchanged.
            return new Found(own, System.Text.Json.JsonSerializer.Serialize(own), response != null, have);
        });
    }

    sealed record Found(List<LinkPreset> Own, string Signature, bool Answered, bool Have);
    static Task<Found> compare;
    static readonly Slices reading = new(), taking = new();
    static List<LinkPreset> rows;
    static void Compared(Found found)
    {
        var own = found.Own;
        string status = !found.Answered
            ? "Build service unavailable"
            : !found.Have ? "Your builds are not available" : own.Count == 0 ? "No saved builds" : null;
        string signature = found.Signature;
        if (status != B.BuildStatus)
        {
            B.BuildStatus = status;
            B.Touch();
        }

        if (stamp == signature)
            return;
        bool first = stamp == null;
        stamp = signature;
        if (!first || own.Count > 0)
            Publish(own, false);
    }

    internal static string Name(string id)
    {
        string name = facts?.GetValueOrDefault(id)?.Name;
        return string.IsNullOrEmpty(name) ? id : name;
    }

    internal static LinkPreset Resolve(Entry tile, bool current)
    {
        var p = index?.Find(tile);
        if (p == null || (current && session != Session))
            throw new InvalidOperationException("Builds changed. Try again");
        if (current && tile.OwnBuild)
        {
            // A build may have been edited in place since the last read.
            if (!OwnBuilds.TryRead(out var live, p.Id)
                || live.Count(x => x.Id == p.Id) != 1
                || live.FirstOrDefault(x => x.Id == p.Id)is not { } latest
                || !string.IsNullOrEmpty(latest.Error)
                || latest.Root != p.Root
                || PresetNodes.Key(latest.Nodes) != tile.BuildKey)
            {
                Ask();
                throw new InvalidOperationException("Build changed. Try again");
            }
        }

        return p;
    }

    internal static bool StillCurrent(Wish w)
    {
        if (w?.BuildId == null)
            return true;
        try
        {
            return Resolve(Match(w), true) != null;
        }
        catch
        {
            return false;
        }
    }

    internal static Item PictureItem(Entry tile)
    {
        var item = PresetFactory.Bare(tile, false);
        item.CurrentAddress = new ItemController(item, item.Id, item.ShortName, false, EOwnerType.HideoutProduction).CreateItemAddress();
        return item;
    }

    internal static void Reject(Entry tile, string reason)
    {
        if (tile == null || index?.Picture(tile.Image) != tile)
            return;
        tile.Broken = true;
        tile.Reason = index.Explain(reason);
        B.Changed(tile);
    }
}
