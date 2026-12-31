// The picture book: one picture of every item in a few big pages, made once and kept in a file of its own. Minecraft has its
// pictures ready like this before anything is opened, a list only copies from them.
// Here: how a page is cut, the file, what is where, and what is drawn next. The game's part (rendering, textures) is in
// game/Pictures.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace XicarusJei;

// how a page is cut. A tile is a picture with an empty edge around it, so that no neighbor shines in
public sealed class Cut
{
    public const int Side = 4096, Edge = 2, Head = 64, Wanted = 16000;
    public readonly int Inner, Tile, Across, PerPage, Bytes, Slot, Pages;
    // pixels: how large a cell is on this screen. Room for the longest lists on every screen, but a page is only made when a
    // picture goes into it
    public Cut(int pixels)
    {
        Inner = Math.Clamp((pixels + 3) / 4 * 4, 64, 128);
        Tile = Inner + 2 * Edge;
        Across = Side / Tile;
        PerPage = Across * Across;
        Bytes = Bc7.Size(Tile, Tile);
        Slot = Head + Bytes;
        Pages = Math.Max(6, (Wanted + PerPage - 1) / PerPage);
    }

    public int Most => PerPage * Pages;

    public (int page, int x, int y) Place(int slot)
        => (slot / PerPage, slot % PerPage % Across * Tile, slot % PerPage / Across * Tile);
    // the picture in its page, 0 to 1
    public (float x, float y, float w, float h) Part(Leaf l)
    {
        var(_, x, y) = Place(l.Slot);
        const float s = Side;
        return ((x + Edge + (Inner - l.W) / 2) / s, (y + Edge + (Inner - l.H) / 2) / s, l.W / s, l.H / s);
    }

    // the largest size with this shape that goes into the tile
    public (int w, int h) Fit(int wide, int high)
    {
        wide = Math.Max(1, wide);
        high = Math.Max(1, high);
        var most = Math.Max(wide, high);
        return (Math.Max(4, Inner * wide / most), Math.Max(4, Inner * high / most));
    }

    // how a row of tiles goes to the graphics card at once: 4096 wide, one tile high
    public int Strip => Side / 4 * 16 * (Tile / 4);

    // puts a packed tile into the strip of its row
    public void Into(byte[] strip, int slot, byte[] tile)
    {
        var line = Tile / 4 * 16;
        var from = slot % PerPage % Across * line;
        for (var y = 0; y < Tile / 4; y++)
            Buffer.BlockCopy(tile, y * line, strip, y * (Side / 4 * 16) + from, line);
    }

    // any picture: made smaller where it is too large, its colors as a screen shows them, packed
    public (byte[] tile, int w, int h) Take(byte[] rgba, int w, int h, bool linear)
    {
        if (w < 1 || h < 1 || rgba.Length < w * h * 4)
            throw new ArgumentException($"picture {w} x {h}");
        if (linear)
            for (var i = 0; i < w * h * 4; i++)
                if (i % 4 != 3)
                    rgba[i] = Bright[rgba[i]];
        if (w > Inner || h > Inner)
        {
            var(tw, th) = Fit(w, h);
            var small = Room(ref smaller, tw * th * 4);
            Smaller(rgba, w, h, tw, th, small);
            rgba = small;
            w = tw;
            h = th;
        }

        return (Pack(rgba, w, h), w, h);
    }

    static readonly byte[] Bright = Enumerable.Range(0, 256).Select(i =>
    {
        var v = i / 255.0;
        return (byte)Math.Round(255 * (v <= .0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - .055));
    }).ToArray();
    // every new pixel is the mean of those it covers, clear ones do not count for the color
    public static byte[] Smaller(byte[] a, int w, int h, int tw, int th)
    {
        var r = new byte[tw * th * 4];
        Smaller(a, w, h, tw, th, r);
        return r;
    }

    // each thread has its own, and only the packed tile is new
    [ThreadStatic]
    static byte[] smaller, whole;
    static byte[] Room(ref byte[] had, int n)
    {
        if (had == null || had.Length != n)
            had = new byte[n];
        else
            Array.Clear(had);
        return had;
    }

    static void Smaller(byte[] a, int w, int h, int tw, int th, byte[] r)
    {
        double sx = w / (double)tw, sy = h / (double)th;
        for (var y = 0; y < th; y++)
            for (var x = 0; x < tw; x++)
            {
                double y0 = y * sy,
                    y1 = Math.Min(h, y0 + sy),
                    x0 = x * sx,
                    x1 = Math.Min(w, x0 + sx),
                    all = 0,
                    cover = 0,
                    red = 0,
                    green = 0,
                    blue = 0;
                for (var v = (int)y0; v < y1; v++)
                    for (var u = (int)x0; u < x1; u++)
                    {
                        var part = (Math.Min(v + 1, y1) - Math.Max(v, y0)) * (Math.Min(u + 1, x1) - Math.Max(u, x0));
                        var i = (v * w + u) * 4;
                        var k = part * a[i + 3];
                        all += part;
                        cover += k;
                        red += k * a[i];
                        green += k * a[i + 1];
                        blue += k * a[i + 2];
                    }

                if (cover <= 0)
                    continue;
                var o = (y * tw + x) * 4;
                r[o] = (byte)(red / cover + .5);
                r[o + 1] = (byte)(green / cover + .5);
                r[o + 2] = (byte)(blue / cover + .5);
                r[o + 3] = (byte)(cover / all + .5);
            }
    }

    // a picture of w x h put into the middle of an empty tile and packed
    public byte[] Pack(byte[] rgba, int w, int h)
    {
        if (w < 1 || h < 1 || w > Inner || h > Inner || rgba.Length < w * h * 4)
            throw new ArgumentException($"picture {w} x {h}");
        var t = Room(ref whole, Tile * Tile * 4);
        int dx = Edge + (Inner - w) / 2, dy = Edge + (Inner - h) / 2;
        for (var y = 0; y < h; y++)
            Buffer.BlockCopy(rgba, y * w * 4, t, ((dy + y) * Tile + dx) * 4, w * 4);
        var b = new byte[Bytes];
        Bc7.Pack(t, Tile, Tile, b);
        return b;
    }
}

// one picture in the book. W and H: how much of the tile it fills
public sealed class Leaf
{
    public string Id;
    public UInt128 Key;
    public int Slot, W, H;
    // it was tried and there is none to be had. Tried again only when the item or its files are other ones
    public bool None;
}

// what a picture was made from
public static class Mark
{
    public static UInt128 Of(IEnumerable<string> what)
    {
        var h = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', what)));
        return new UInt128(BitConverter.ToUInt64(h, 0), BitConverter.ToUInt64(h, 8));
    }

    static readonly uint[] table = Table();
    static uint[] Table()
    {
        var t = new uint[256];
        for (var i = 0u; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1;
            t[i] = c;
        }

        return t;
    }

    // the usual checksum (CRC-32), over several pieces with the last one's result
    public static uint Sum(ReadOnlySpan<byte> b, uint before = 0)
    {
        var c = ~before;
        foreach (var x in b)
            c = table[(c ^ x) & 255] ^ c >> 8;
        return ~c;
    }
}

// the file: a head, then slots of the same size. Every slot stands for itself, so a torn or damaged one costs one picture
public sealed class BookFile : IDisposable
{
    const uint Sign = 0x4B4F4F42, SlotSign = 0x4641454C;
    const int Version = 1;
    readonly FileStream file;
    readonly Cut cut;
    readonly byte[] one;
    public static string Name(Cut c) => $"pictures{c.Inner}.dat";
    // books for another size of screen, made by this mod: nothing can be read from them any more. A file that only has such a
    // name stays
    public static int Tidy(string folder, Cut now)
    {
        var gone = 0;
        if (!Directory.Exists(folder))
            return 0;
        foreach (var text in Directory.GetFiles(folder, "pictures*.dat"))
        {
            var name = Path.GetFileName(text);
            if (name.Equals(Name(now), StringComparison.OrdinalIgnoreCase)
                || !int.TryParse(name["pictures".Length..^".dat".Length], out _))
                continue;
            try
            {
                var h = new byte[4];
                using (var fileStream = File.OpenRead(text))
                    if (fileStream.ReadAtLeast(h, 4, false) < 4 || BitConverter.ToUInt32(h, 0) != Sign)
                        continue;
                File.Delete(text);
                gone++;
            }
            catch (Exception error)when (error is IOException or UnauthorizedAccessException)
            {
            }
        }

        return gone;
    }

    public bool Fresh { get; private set; }
    // slots that could not be read
    public int Damaged { get; private set; }

    public BookFile(string path, Cut cut)
    {
        this.cut = cut;
        one = new byte[cut.Slot];
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
        try
        {
            var h = new byte[Cut.Head];
            var n = file.ReadAtLeast(h, h.Length, false);
            if (n < h.Length || !h.AsSpan().SequenceEqual(Header()))
            {
                file.SetLength(0);
                file.Position = 0;
                file.Write(Header());
                file.Flush();
                Fresh = true;
            }
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    byte[] Header()
    {
        var h = new byte[Cut.Head];
        BitConverter.TryWriteBytes(h, Sign);
        BitConverter.TryWriteBytes(h.AsSpan(4), Version);
        BitConverter.TryWriteBytes(h.AsSpan(8), cut.Inner);
        BitConverter.TryWriteBytes(h.AsSpan(12), Mark.Sum(h.AsSpan(0, 12)));
        return h;
    }

    // every whole slot in order. The bytes are only good until the next one
    public IEnumerable<(Leaf leaf, byte[] bytes)> Read()
    {
        var had = new HashSet<string>();
        file.Position = Cut.Head;
        for (var slot = 0; slot < cut.Most; slot++)
        {
            var n = file.ReadAtLeast(one, cut.Slot, false);
            if (n == 0)
                yield break;
            var l = n == cut.Slot ? Open(slot) : null;
            if (l == null || !had.Add(l.Id))
            {
                if (n < cut.Slot || one.AsSpan().ContainsAnyExcept((byte)0))
                    Damaged++;
                if (n < cut.Slot)
                    yield break;
                continue;
            }

            yield return (l, one);
        }
    }

    Leaf Open(int slot)
    {
        if (BitConverter.ToUInt32(one, 0) != SlotSign || BitConverter.ToUInt32(one, 60) != Sum())
            return null;
        int w = BitConverter.ToUInt16(one, 44), h = BitConverter.ToUInt16(one, 46), len = one[49];
        var none = one[48] == 1;
        if (len is 0 or > 24 || !none && (w < 1 || h < 1 || w > cut.Inner || h > cut.Inner))
            return null;
        return new Leaf
        {
            Slot = slot,
            Id = Encoding.ASCII.GetString(one, 4, len),
            Key = new UInt128(BitConverter.ToUInt64(one, 28), BitConverter.ToUInt64(one, 36)),
            W = w,
            H = h,
            None = none
        };
    }

    uint Sum() => Mark.Sum(one.AsSpan(Cut.Head), Mark.Sum(one.AsSpan(0, 60)));
    public byte[] Bytes(byte[] slot) => slot.AsSpan(Cut.Head, cut.Bytes).ToArray();

    public static bool Fits(string id) => !string.IsNullOrEmpty(id) && id.Length <= 24 && id.All(char.IsAscii);
    public void Write(Leaf l, byte[] bytes)
    {
        if (!Fits(l.Id) || l.Slot < 0 || l.Slot >= cut.Most)
            throw new ArgumentException("slot " + l.Id);
        Array.Clear(one);
        BitConverter.TryWriteBytes(one, SlotSign);
        Encoding.ASCII.GetBytes(l.Id, one.AsSpan(4));
        BitConverter.TryWriteBytes(one.AsSpan(28), (ulong)(l.Key >> 64));
        BitConverter.TryWriteBytes(one.AsSpan(36), (ulong)l.Key);
        BitConverter.TryWriteBytes(one.AsSpan(44), (ushort)l.W);
        BitConverter.TryWriteBytes(one.AsSpan(46), (ushort)l.H);
        one[48] = (byte)(l.None ? 1 : 0);
        one[49] = (byte)l.Id.Length;
        bytes?.AsSpan(0, cut.Bytes).CopyTo(one.AsSpan(Cut.Head));
        BitConverter.TryWriteBytes(one.AsSpan(60), Sum());
        file.Position = Cut.Head + (long)l.Slot * cut.Slot;
        file.Write(one);
        file.Flush();
    }

    public void Dispose() => file.Dispose();
}

// what is in the book and where. Items of a mod that is away stay, until there is no more room
public sealed class Shelf
{
    readonly Cut cut;
    readonly Dictionary<string, Leaf> all = new();
    readonly SortedSet<int> free = new();
    int end;
    public Shelf(Cut cut) => this.cut = cut;
    public int Count => all.Count;
    public int End => end;

    public Leaf Of(string id) => id != null && all.TryGetValue(id, out var leaf) ? leaf : null;
    public void Put(Leaf l)
    {
        for (; end < l.Slot; end++)
            free.Add(end);
        if (end == l.Slot)
            end++;
        free.Remove(l.Slot);
        all[l.Id] = l;
    }

    // the place for a new picture. An item keeps the one it has. needed: which ids the list has now, only others may be thrown
    // out. -1: the book is full
    public int Room(string id, Func<string, bool> needed)
    {
        if (all.TryGetValue(id, out var had))
            return had.Slot;
        if (free.Count > 0)
            return free.Min;
        if (end < cut.Most)
            return end;
        foreach (var leaf in all.Values)
            if (!needed(leaf.Id))
            {
                all.Remove(leaf.Id);
                free.Add(leaf.Slot);
                return leaf.Slot;
            }

        return -1;
    }
}

// which picture is next: what is seen now, then the favorites, then what has none yet, then those that may be old. Every item is
// looked at once in a session
public sealed class Filling
{
    public const int Tries = 2;
    readonly Shelf shelf;
    readonly HashSet<string> done = new(), under = new();
    readonly Dictionary<string, int> bad = new();
    IReadOnlyList<string> all = Array.Empty<string>(), seen = Array.Empty<string>(), mine = Array.Empty<string>();
    HashSet<string> known = new();
    int at, pass;
    public Filling(Shelf shelf) => this.shelf = shelf;
    public int Total => all.Count;
    public int Done => done.Count;
    public int Under => under.Count;
    public int Failed { get; private set; }

    public bool Needed(string id) => known.Contains(id);
    // the list is a new one: everything is looked at again, that costs little when nothing has changed
    public void Set(IReadOnlyList<string> ids)
    {
        all = ids.Where(BookFile.Fits).Distinct().ToList();
        known = all.ToHashSet();
        done.Clear();
        bad.Clear();
        nextAt = resultAt = at = pass = Failed = 0;
    }

    internal void Revise(IReadOnlyList<string> ids)
    {
        all = ids.Where(BookFile.Fits).Distinct().ToList();
        known = all.ToHashSet();
        done.IntersectWith(known);
        foreach (var id in bad.Keys.Where(id => !known.Contains(id)).ToArray())
            bad.Remove(id);
        Failed = bad.Count(pair => pair.Value >= Tries);
        nextAt = resultAt = at = pass = 0;
    }

    public void See(IReadOnlyList<string> now, IReadOnlyList<string> favorites)
    {
        seen = now;
        mine = favorites;
    }

    bool Open(string id) => known.Contains(id) && !done.Contains(id) && !under.Contains(id);
    // null: nothing to do now. seenOnly: only for what somebody is looking at
    IReadOnlyList<string> following = Array.Empty<string>(), search = Array.Empty<string>();
    int nextAt, resultAt;
    internal void Prioritize(IReadOnlyList<string> nextPage, IReadOnlyList<string> results)
    {
        if (!ReferenceEquals(following, nextPage))
        {
            following = nextPage ?? Array.Empty<string>();
            nextAt = 0;
        }

        if (!ReferenceEquals(search, results))
        {
            search = results ?? Array.Empty<string>();
            resultAt = 0;
        }
    }

    string Prefer(IReadOnlyList<string> order, ref int cursor)
    {
        while (cursor < order.Count)
        {
            var id = order[cursor++];
            if (Open(id) && !bad.ContainsKey(id))
                return Take(id);
        }

        return null;
    }

    public string Next(bool seenOnly = false)
    {
        // on the page those without any picture come first, one that may be old is still better than none
        string old = null;
        foreach (var id in seen)
            if (Open(id) && bad.GetValueOrDefault(id) < Tries)
            {
                if (shelf.Of(id) == null)
                    return Take(id);
                old ??= id;
            }

        if (old != null)
            return Take(old);
        if (seenOnly)
            return null;
        if (Prefer(following, ref nextAt)is { } soon)
            return soon;
        if (Prefer(search, ref resultAt)is { } match)
            return match;
        foreach (var id in mine)
            if (Open(id) && !bad.ContainsKey(id))
                return Take(id);
        for (; pass < 3; pass++, at = 0)
            for (; at < all.Count; at++)
            {
                var id = all[at];
                if (Open(id) && (pass == 2 || !bad.ContainsKey(id)) && (pass > 0 || shelf.Of(id) == null))
                {
                    at++;
                    return Take(id);
                }
            }

        return null;
    }

    string Take(string id)
    {
        under.Add(id);
        return id;
    }

    // drawn, or what is there is still right
    public void Good(string id)
    {
        under.Remove(id);
        if (known.Contains(id))
            done.Add(id);
    }

    // true: it has failed often enough, there is no picture of it
    public bool Fault(string id)
    {
        under.Remove(id);
        var n = bad[id] = bad.GetValueOrDefault(id) + 1;
        if (n < Tries)
            return false;
        Good(id);
        Failed++;
        return true;
    }

    // taken but not even begun: comes up again
    public void Back(string id)
    {
        under.Remove(id);
        nextAt = resultAt = at = pass = 0;
    }

    public bool Finished => all.Count > 0 && done.Count >= known.Count;
}
