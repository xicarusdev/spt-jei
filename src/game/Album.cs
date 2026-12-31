// The game's side of the picture book (core/Book.cs): the pages on the graphics card, the file, and the drawing of what is
// missing with the game's own icon maker.
// Everything slow (reading, checking, packing, writing) is on one thread of its own that never touches the game. The game's
// thread only copies finished pieces.
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Comfort.Common;
using Diz.Jobs;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace XicarusJei;

static class Album
{
    const float Slow = .1f, Patience = 20;
    const int Row = 4;
    sealed class Strip
    {
        public byte[] Data;
        public int Page, Y;
        public readonly List<Leaf> Leaves = new();
    }

    static int generation;
    const int StripBudget = 4;
    internal static void Invalidate()
    {
        generation++;
        list.Clear();
        filling?.Set(list);
        news = true;
    }

    internal static bool FailedIcon(string id) => id != null && never.Contains(id);
    sealed class Order
    {
        public int Generation;
        public string Id;
        public UInt128 Key;
        public Item Item;
        public Il2CppSystem.Threading.Tasks.Task<Sprite> Task;
        public int W, H;
        public double Since;
    }

    static Cut cut;
    static Shelf shelf;
    static Filling filling;
    static BookFile file;
    static readonly List<Texture2D> pages = new();
    static readonly Texture2D[] rowStages = new Texture2D[StripBudget];
    static readonly Texture2D[] stages = new Texture2D[Row];
    static int staged, stagedAt = -1;
    static readonly BlockingCollection<Action> work = new();
    static readonly ConcurrentQueue<Action> back = new();
    static readonly BlockingCollection<Strip> strips = new(Row);
    static readonly ConcurrentBag<byte[]> spare = new();
    static readonly List<Order> orders = new();
    static readonly HashSet<string> never = new();
    static List<string> list = new();
    static bool started, loaded, news;
    static float calm, looked, counted;
    static readonly Memory memory = new();
    static long total;
    static bool paused;
    static int drawn, sinceSweep;
    static double now => Time.realtimeSinceStartupAsDouble;

    // ---- the thread beside the game ----
    // The adapter suspends the worker between units. Do not charge native stash time to outstanding requests.
    static readonly System.Threading.ManualResetEventSlim picturesReady = new(true);
    static double stoppedAt = -1;
    internal static void StashVisible(bool visible)
    {
        if (visible && stoppedAt < 0)
        {
            stoppedAt = now;
            picturesReady.Reset();
            Pause();
        }
        else if (!visible && stoppedAt >= 0)
        {
            var elapsed = Math.Max(0, now - stoppedAt);
            stoppedAt = -1;
            picturesReady.Set();
            foreach (var order in orders)
                order.Since += elapsed;
        }
    }

    static void Start()
    {
        started = true;
        cut = new Cut((int)Math.Round(Look.Cell * Screen.height / 1080f));
        shelf = new Shelf(cut);
        filling = new Filling(shelf);
        if (list.Count > 0)
            filling.Set(list);
        if (!SystemInfo.SupportsTextureFormat(TextureFormat.BC7))
        {
            Plugin.L.LogWarning("pictures: this graphics card knows no BC7, the drawings stay");
            return;
        }

        new Thread(() =>
        {
            foreach (var callback in work.GetConsumingEnumerable())
                try
                {
                    picturesReady.Wait();
                    callback();
                }
                catch (Exception e)
                {
                    back.Enqueue(() => Runner.Trouble("pictures", e));
                }
        })
        {
            IsBackground = true,
            Priority = System.Threading.ThreadPriority.BelowNormal,
            Name = "JEI pictures"
        }.Start();
        var folder = Plugin.Home;
        work.Add(() => Read(folder));
    }

    static void Read(string folder)
    {
        var t = Stopwatch.StartNew();
        var n = 0;
        var path = Path.Combine(folder, BookFile.Name(cut));
        try
        {
            BookFile.Tidy(folder, cut);
            file = new BookFile(path, cut);
            Strip strip = null;
            foreach (var(leaf, bytes)in file.Read())
            {
                picturesReady.Wait();
                n++;
                if (leaf.None)
                {
                    back.Enqueue(() => shelf.Put(leaf));
                    continue;
                }

                var(page, _, y) = cut.Place(leaf.Slot);
                if (strip == null || strip.Page != page || strip.Y != y)
                {
                    if (strip != null)
                        strips.Add(strip);
                    strip = new Strip
                    {
                        Page = page,
                        Y = y,
                        Data = spare.TryTake(out var used) ? used : new byte[cut.Strip]
                    };
                }

                cut.Into(strip.Data, leaf.Slot, file.Bytes(bytes));
                strip.Leaves.Add(leaf);
            }

            if (strip != null)
                strips.Add(strip);
        }
        catch (Exception e)
        {
            back.Enqueue(() => Runner.Trouble("picture book", e));
            if (file != null && n == 0)
            {
                file.Dispose();
                file = null;
            }
        } // no file (another game has it open, no room): the pictures live until the game ends

        var damaged = file?.Damaged ?? 0;
        strips.Add(null!);
        back.Enqueue(() => Plugin.L.LogInfo($"pictures: {n} read from {Path.GetFileName(path)} in {t.ElapsedMilliseconds} ms{(damaged > 0 ? $", {damaged} damaged ones are drawn anew" : "")}"));
    }

    // ---- pages ----
    static Texture2D Make(int w, int h) => new(w, h, TextureFormat.BC7, false, false)
    {
        hideFlags = HideFlags.HideAndDontSave,
        wrapMode = TextureWrapMode.Clamp,
        filterMode = FilterMode.Bilinear
    };
    static Texture2D Page(int n)
    {
        while (pages.Count <= n)
        {
            var texture2D = Make(Cut.Side, Cut.Side);
            texture2D.Apply(false, true);
            pages.Add(texture2D);
        }

        return pages[n];
    }

    static void Copy(Texture2D stage, byte[] data, int page, int x, int y, int w, int h)
    {
        if (stage == null
            || data == null
            || stage.format != TextureFormat.BC7
            || !DropRules.Tile(page, x, y, w, h, stage.width, stage.height, data.Length))
            throw new InvalidDataException("Invalid BC7 tile, upload skipped");
        var to = stage.GetWritableImageData(0);
        if (to == IntPtr.Zero)
            throw new Exception("no memory for a page");
        Marshal.Copy(data, 0, to, data.Length);
        stage.Apply(false, false);
        Graphics.CopyTexture(stage, 0, 0, 0, 0, w, h, Page(page), 0, 0, x, y);
    }

    static bool Upload(int slot, byte[] tile)
    {
        if (stagedAt != Time.frameCount)
        {
            stagedAt = Time.frameCount;
            staged = 0;
        }

        if (staged == Row)
            return false;
        if (stages[staged] == null)
            stages[staged] = Make(cut.Tile, cut.Tile);
        var(page, x, y) = cut.Place(slot);
        Copy(stages[staged++], tile, page, x, y, cut.Tile, cut.Tile);
        return true;
    }

    // the picture of an item, if there is one
    internal static bool Of(string id, out Texture page, out Rect part, out float w, out float h)
    {
        page = null;
        part = default;
        w = h = 1;
        var leaf = shelf?.Of(id);
        if (!PhotoKey.Visible(leaf, id, cut.PerPage, pages.Count))
            return false;
        var p = cut.Part(leaf);
        page = pages[leaf.Slot / cut.PerPage];
        part = new Rect(p.x, p.y, p.w, p.h);
        w = leaf.W;
        h = leaf.H;
        return page != null;
    }

    // true: pictures have come since the last time
    internal static bool News(HashSet<string> seen)
    {
        var n = news || fresh.Count > 0 && fresh.Overlaps(seen);
        news = false;
        fresh.Clear();
        return n;
    }

    static readonly HashSet<string> fresh = new();

    // ---- every frame ----
    internal static void Revise(IEnumerable<Entry> all)
    {
        var next = all.Where(e => e.Kind == "item" && !e.Broken).Select(e => e.Image).ToList();
        if (list.SequenceEqual(next))
            return;
        list = next;
        never.IntersectWith(list);
        filling?.Revise(list);
        news = true;
    }

    internal static void List(IEnumerable<Entry> all)
    {
        generation++;
        news = true;
        list = all.Where(e => e.Kind == "item" && !e.Broken).Select(e => e.Image).ToList();
        never.Clear();
        filling?.Set(list);
    }

    internal static void Tick()
    {
        if (!started)
            Start();
        while (stagedAt != Time.frameCount || staged < Row)
        {
            if (!back.TryDequeue(out var callback))
                break;
            callback();
        }

        if (!loaded)
        {
            // Upload the cache first. Bound work and use a different staging texture per strip.
            int count = Time.unscaledDeltaTime > .05f ? 1 : StripBudget;
            if (Panel.Busy)
                return;
            var left = Runner.Share(1.8f);
            for (int i = 0; i < count && (i == 0 || left()) && strips.TryTake(out var strip); i++)
            {
                if (strip == null)
                {
                    loaded = true;
                    break;
                }

                if (rowStages[i] == null)
                    rowStages[i] = Make(Cut.Side, cut.Tile);
                Copy(rowStages[i], strip.Data, strip.Page, 0, strip.Y, Cut.Side, cut.Tile);
                foreach (var leaf in strip.Leaves)
                    shelf.Put(leaf);
                spare.Add(strip.Data);
                news = true;
            }
        }

        if (loaded)
            Fill();
    }

    // ---- drawing what is missing ----
    static bool fast;
    static Stopwatch run;
    static double waited;
    static int from;
    static bool forced;
    static void Fill()
    {
        Poll();
        Watch();
        if (list.Count == 0 || filling.Finished && !fast || !Files.Ready() || !Ready() || !Singleton<ItemIconCreator>.Instantiated)
            return;
        var(raid, hideout) = World();
        if ((raid || hideout) && fast)
            Fast(false);
        // long frames: something is loading, that comes first
        if (!fast && Time.unscaledDeltaTime > Slow)
            calm = Time.realtimeSinceStartup + 1;
        if (Time.realtimeSinceStartup < calm || paused)
            return;
        if (raid && !Panel.Showing)
            return;
        bool browsing = !raid && Panel.Showing;
        int most = fast
            ? 12
            : raid
                ? 2
                : browsing && Time.unscaledDeltaTime <= .020f
                    ? 4
                    : browsing && Time.unscaledDeltaTime <= .034f ? 3 : hideout ? 1 : 2;
        if (orders.Count >= most)
            return;
        filling.See(Panel.Seen, Data.Browser.Favorites.In(Data.Browser.Catalog).Select(e => e.Image).ToList());
        var catalog = Data.Browser;
        bool forward = browsing && catalog.Open == null;
        filling.Prioritize(
            forward ? catalog.NextPictures : Array.Empty<string>(),
            forward ? catalog.SearchPictures : Array.Empty<string>());
        if (Panel.Busy)
            return;
        var left = fast ? Runner.Clock(20) : Runner.Share(raid ? 1 : hideout && most == 1 ? .7f : Plugin.Budget.Value);
        while (orders.Count < most && left() && filling.Next(raid || memory.Full)is { } id)
            Begin(id);
        if (fast && filling.Finished && orders.Count == 0)
            Fast(false);
    }

    // the standard builds, asked once for each set of the game's items: the question itself makes one
    static IntPtr asked;
    static bool Ready()
    {
        var now = Singleton<ItemFactory>.Instantiated ? Singleton<ItemFactory>.Instance.Pointer : IntPtr.Zero;
        if (now != IntPtr.Zero && now == asked)
            return true;
        if (now == IntPtr.Zero || !Builds.There())
            return false;
        asked = now;
        return true;
    }

    static void Begin(string id)
    {
        try
        {
            var item = Shown.Of(id);
            if (item == null || item.TemplateId.ToString() != (PresetLibrary.Picture(id)?.Id ?? id))
                throw new InvalidOperationException("Unexpected picture item");
            var size = item.CalculateCellSize();
            var key = Key(item, size.X, size.Y);
            if (Files.All.Count > 0 && shelf.Of(id)is { None: false } had && had.Id == id && had.Key == key)
            {
                filling.Good(id);
                return;
            }

            var(w, h) = cut.Fit(size.X, size.Y);
            orders.Add(new Order
            {
                Generation = generation,
                Id = id,
                Key = key,
                Item = item,
                W = w,
                H = h,
                Since = now,
                Task = Singleton<ItemIconCreator>.Instance.GetItemSpriteAsync(item, new IntVec2(w, h))
            });
        }
        catch (Exception error)
        {
            Runner.Trouble("picture " + id, error);
            Failed(id, default, false);
        }
    }

    // Keep the template, physical size, attachment path and bundles. Display names,
    // unrelated price changes and the global catalog revision have no bearing on a photo.
    static UInt128 Key(Item item, int width, int height)
    {
        var parts = new List<(string tpl, string slot, string mark)>();
        var paths = new Dictionary<IntPtr, string>();
        foreach (var part in GiveGame.Parts(item))
        {
            string slot = "";
            if (part.Pointer != item.Pointer)
            {
                var holder = part.Parent?.Container;
                if (holder?.ParentItem == null || !paths.TryGetValue(holder.ParentItem.Pointer, out var parent))
                    throw new InvalidOperationException("Disconnected picture part");
                slot = parent + "/" + holder.ID;
            }

            paths[part.Pointer] = slot;
            var prefab = part.Prefab;
            parts.Add((part.TemplateId.ToString(), slot, Files.All.Mark(prefab?.path) + "|" + prefab?.rcid));
        }

        return PhotoKey.Of(item.TemplateId.ToString(), width, height, parts);
    }

    static void Failed(string id, UInt128 key, bool sure)
    {
        if (!filling.Fault(id))
            return;
        never.Add(id);
        fresh.Add(id);
        if (!sure || shelf.Of(id) != null)
            return;
        var slot = shelf.Room(id, filling.Needed);
        if (slot < 0)
            return;
        var l = new Leaf
        {
            Id = id,
            Key = key,
            Slot = slot,
            None = true
        };
        shelf.Put(l);
        work.Add(() => file?.Write(l, null));
    }

    static void Poll()
    {
        for (var i = orders.Count - 1; i >= 0; i--)
        {
            var o = orders[i];
            if (o.Generation != generation)
            {
                orders.RemoveAt(i);
                filling.Back(o.Id);
                continue;
            }

            if (!o.Task.IsCompleted)
            {
                if (now - o.Since > Patience)
                {
                    orders.RemoveAt(i);
                    Runner.Trouble("picture " + o.Id, $"not drawn after {Patience:0} s");
                    Failed(o.Id, o.Key, false);
                }

                continue;
            }

            orders.RemoveAt(i);
            try
            {
                if (o.Task.IsFaulted)
                    throw new Exception(Reading.Short(new Exception(o.Task.Exception?.ToString())));
                var sprite = o.Task.IsCanceled ? null : o.Task.Result;
                if (sprite == null)
                    throw new Exception("the game gave no picture");
                waited += now - o.Since;
                var(rgba, w, h, linear) = Pixels(sprite, o.W, o.H);
                work.Add(() =>
                {
                    try
                    {
                        (byte[] tile, int, int) made;
                        try
                        {
                            made = cut.Take(rgba, w, h, linear);
                        }
                        finally
                        {
                            ArrayPool<byte>.Shared.Return(rgba);
                        }

                        var(tile, tw, th) = made;
                        back.Enqueue(() => Done(o, tile, tw, th));
                    }
                    catch (Exception e)
                    {
                        back.Enqueue(() =>
                        {
                            Runner.Trouble("picture " + o.Id, e);
                            Failed(o.Id, o.Key, false);
                        });
                    }
                });
            }
            catch (Exception error)
            {
                Runner.Trouble("picture " + o.Id, error);
                Failed(o.Id, o.Key, !Singleton<GameWorld>.Instantiated);
            }
        }
    }

    static void Done(Order o, byte[] tile, int w, int h)
    {
        if (o.Generation != generation)
        {
            filling.Back(o.Id);
            return;
        }

        try
        {
            Keep(o, tile, w, h);
        }
        catch (Exception error)
        {
            Runner.Trouble("picture " + o.Id, error);
            Failed(o.Id, o.Key, false);
        }
    }

    static void Keep(Order o, byte[] tile, int w, int h)
    {
        var slot = shelf.Room(o.Id, filling.Needed);
        if (slot < 0)
        {
            Runner.Trouble("picture " + o.Id, "the book is full");
            never.Add(o.Id);
            filling.Good(o.Id);
            return;
        }

        if (!Upload(slot, tile))
        {
            back.Enqueue(() => Done(o, tile, w, h));
            return;
        }

        var l = new Leaf
        {
            Id = o.Id,
            Key = o.Key,
            Slot = slot,
            W = w,
            H = h
        };
        shelf.Put(l);
        filling.Good(o.Id);
        fresh.Add(o.Id);
        drawn++;
        sinceSweep++;
        work.Add(() => file?.Write(l, tile));
    }

    // Ownership cannot be inferred from a readable texture matching the requested dimensions.
    static (byte[], int, int, bool) Pixels(Sprite s, int w, int h)
    {
        var texture2D = s.texture;
        var linear = !texture2D.isDataSRGB;
        if (texture2D.isReadable
            && texture2D.width == w
            && texture2D.height == h
            && s.textureRect.width == w
            && s.textureRect.height == h)
            return (Bytes(texture2D), w, h, linear);
        var r = s.textureRect;
        int rw = Math.Max(1, (int)r.width), rh = Math.Max(1, (int)r.height);
        var over = RenderTexture.GetTemporary(
            texture2D.width,
            texture2D.height,
            0,
            RenderTextureFormat.ARGB32,
            RenderTextureReadWrite.sRGB);
        var old = RenderTexture.active;
        Texture2D copy = null;
        try
        {
            Graphics.Blit(texture2D, over);
            RenderTexture.active = over;
            copy = new Texture2D(rw, rh, TextureFormat.RGBA32, false, false);
            copy.ReadPixels(new Rect(r.x, r.y, rw, rh), 0, 0, false);
            return (Bytes(copy), rw, rh, false);
        }
        finally
        {
            RenderTexture.active = old;
            RenderTexture.ReleaseTemporary(over);
            if (copy != null)
                UnityEngine.Object.Destroy(copy);
        }
    }

    // from the pool, it goes back when it is packed. A gun has some 100 KB, and so much garbage makes the runtime stop everything
    static byte[] Bytes(Texture2D t)
    {
        var c = t.GetPixels32();
        var a = ArrayPool<byte>.Shared.Rent(c.Length * 4);
        MemoryMarshal.AsBytes(c.AsSpan()).CopyTo(a);
        return a;
    }

    static (bool raid, bool hideout) World()
    {
        if (!Singleton<GameWorld>.Instantiated)
            return (false, false);
        var home = Singleton<GameWorld>.Instance.TryCast<HideoutGameWorld>() != null;
        return (!home, home);
    }

    // ---- now and then: memory, how far it is, the wish to have it done quickly ----
    static void Watch()
    {
        if (Time.realtimeSinceStartup < looked)
            return;
        looked = Time.realtimeSinceStartup + 2;
        var(raid, hideout) = World();
        var there = raid || hideout;
        long set = Environment.WorkingSet >> 20, free = Files.Free();
        if (total == 0)
            total = Files.Total();
        var full = memory.Full;
        // the only place where the game is told to clean up. It takes a moment, so never in a raid and never with a window open
        var clean = memory.Look(now, total, free, set, raid, hideout, Controls.MainMenu(), sinceSweep, filling.Finished);
        if (memory.Low && !paused || memory.Full && !full)
            Plugin.L.LogInfo($"pictures: {(memory.Low ? "pause" : "only those in view")}, {free} MB free of {total}, the game has {set} MB");
        paused = memory.Low;
        Data.Browser.Paused = memory.Low || memory.Full;
        if (clean)
        {
            sinceSweep = 0;
            Resources.UnloadUnusedAssets();
        }

        if (memory.Full && fast)
            Fast(false);
        if (!there && !memory.Full && !fast && list.Count > 0 && Plugin.FillNow.Value)
            Fast(true);
        if (Time.realtimeSinceStartup < counted)
            return;
        counted = Time.realtimeSinceStartup + (Panel.Showing ? 2 : 10);
        var open = list.Count(id => shelf.Of(id) == null && !never.Contains(id));
        Data.Browser.Made = open == 0 || list.Count == 0 ? null : Math.Min(99, 100 * (list.Count - open) / list.Count);
    }

    internal static void Pause()
    {
        if (fast || forced)
            Fast(false);
    }

    static void Fast(bool on)
    {
        fast = on;
        var jobs = Singleton<JobScheduler>.Instantiated ? Singleton<JobScheduler>.Instance : null;
        if (on)
        {
            run = Stopwatch.StartNew();
            from = drawn;
            waited = 0;
            forced = jobs != null && !jobs.IsForceModeEnabled;
            if (forced)
                jobs.SetForceMode(true, 2f);
            Plugin.L.LogInfo($"pictures: all at once, {list.Count} items, the game has {Environment.WorkingSet >> 20} MB");
            return;
        }

        if (forced && jobs != null)
            jobs.SetForceMode(false, 1f);
        forced = false;
        var n = drawn - from;
        var s = run.Elapsed.TotalSeconds;
        var line = $"{(filling.Finished ? "all done" : "stopped")}: {n} drawn in {s:0} s, {n / Math.Max(1, s):0.0} a second, {waited * 1000 / Math.Max(1, n):0} ms each from asking to having it, {filling.Failed} without a picture, the game has {Environment.WorkingSet >> 20} MB";
        Plugin.L.LogInfo("pictures: " + line);
        if (!filling.Finished)
            return;
        Plugin.FillNow.Value = false;
    }

    internal static void End()
    {
        picturesReady.Set();
        Pause();
        work.CompleteAdding();
    }
}

// the item as it is shown: guns as the standard build. Never the one that is given
static class Shown
{
    static readonly Dictionary<string, Item> made = new();
    internal static void Forget() => made.Clear();
    internal static Item Of(string id)
    {
        if (made.TryGetValue(id, out var i))
            return i;
        if (made.Count > 300)
            made.Clear();
        return made[id] = Make(id);
    }

    static Item Make(string id)
    {
        if (Data.Broken(id))
            throw new InvalidOperationException("Lookup only");
        if (PresetLibrary.PictureId(id))
            return PresetLibrary.PictureItem(PresetLibrary.Picture(id));
        try
        {
            if (Singleton<ItemFactory>.Instance.GetHideoutSchemeItem(new MongoID(id), id, EOwnerType.HideoutProduction, false)is { } made)
                return made;
        }
        catch (Exception error)
        {
            Runner.Trouble("build " + id, $"{Reading.Builds} is empty ({Reading.Short(error)})");
        }

        var bare = Builds.Bare(id);
        bare.SpawnedInSession = false;
        bare.CurrentAddress = new ItemController(bare, bare.Id, bare.ShortName, false, EOwnerType.HideoutProduction).CreateItemAddress();
        return bare;
    }
}
