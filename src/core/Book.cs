using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace XicarusJei;

public sealed class Cut
{
    public const int Side = 4096, Edge = 2, Head = 64, Wanted = 16000;
    public readonly int Inner, Tile, Across, PerPage, Bytes, Slot, Pages;
    public Cut(int pixels) { Inner = Math.Clamp((pixels + 3) / 4 * 4, 64, 128); Tile = Inner + 2 * Edge; Across = Side / Tile; PerPage = Across * Across; Bytes = Bc7.Size(Tile, Tile); Slot = Head + Bytes; Pages = Math.Max(6, (Wanted + PerPage - 1) / PerPage); }
    public int Most => PerPage * Pages;
    public (int page, int x, int y) Place(int slot) => (slot / PerPage, slot % PerPage % Across * Tile, slot % PerPage / Across * Tile);
    public (float x, float y, float w, float h) Part(Leaf l) { var (_, x, y) = Place(l.Slot); const float s = Side; return ((x + Edge + (Inner - l.W) / 2) / s, (y + Edge + (Inner - l.H) / 2) / s, l.W / s, l.H / s); }
    public (int w, int h) Fit(int wide, int high) { wide = Math.Max(1, wide); high = Math.Max(1, high); var most = Math.Max(wide, high); return (Math.Max(4, Inner * wide / most), Math.Max(4, Inner * high / most)); }
    public int Strip => Side / 4 * 16 * (Tile / 4);
    public void Into(byte[] strip, int slot, byte[] tile) { var line = Tile / 4 * 16; var from = slot % PerPage % Across * line; for (var y = 0; y < Tile / 4; y++) Buffer.BlockCopy(tile, y * line, strip, y * (Side / 4 * 16) + from, line); }
    public (byte[] tile, int w, int h) Take(byte[] rgba, int w, int h, bool linear)
    {
        if (w < 1 || h < 1 || rgba.Length < w * h * 4) throw new ArgumentException($"picture {w} x {h}"); if (linear) for (var i = 0; i < w * h * 4; i++) if (i % 4 != 3) rgba[i] = Bright[rgba[i]];
        if (w > Inner || h > Inner) { var (tw, th) = Fit(w, h); var small = Room(ref smaller, tw * th * 4); Smaller(rgba, w, h, tw, th, small); rgba = small; w = tw; h = th; } return (Pack(rgba, w, h), w, h);
    }
    static readonly byte[] Bright = Enumerable.Range(0, 256).Select(i => { var v = i / 255.0; return (byte)Math.Round(255 * (v <= .0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - .055)); }).ToArray();
    public static byte[] Smaller(byte[] a, int w, int h, int tw, int th) { var r = new byte[tw * th * 4]; Smaller(a, w, h, tw, th, r); return r; }
    [ThreadStatic] static byte[] smaller, whole;
    static byte[] Room(ref byte[] had, int n) { if (had == null || had.Length != n) had = new byte[n]; else Array.Clear(had); return had; }
    static void Smaller(byte[] a, int w, int h, int tw, int th, byte[] r)
    {
        double sx = w / (double)tw, sy = h / (double)th;
        for (var y = 0; y < th; y++) for (var x = 0; x < tw; x++)
        {
            double y0 = y * sy, y1 = Math.Min(h, y0 + sy), x0 = x * sx, x1 = Math.Min(w, x0 + sx), all = 0, cover = 0, red = 0, green = 0, blue = 0;
            for (var v = (int)y0; v < y1; v++) for (var u = (int)x0; u < x1; u++) { var part = (Math.Min(v + 1, y1) - Math.Max(v, y0)) * (Math.Min(u + 1, x1) - Math.Max(u, x0)); var i = (v * w + u) * 4; var k = part * a[i + 3]; all += part; cover += k; red += k * a[i]; green += k * a[i + 1]; blue += k * a[i + 2]; }
            if (cover <= 0) continue; var o = (y * tw + x) * 4; r[o] = (byte)(red / cover + .5); r[o + 1] = (byte)(green / cover + .5); r[o + 2] = (byte)(blue / cover + .5); r[o + 3] = (byte)(cover / all + .5);
        }
    }
    public byte[] Pack(byte[] rgba, int w, int h)
    {
        if (w < 1 || h < 1 || w > Inner || h > Inner || rgba.Length < w * h * 4) throw new ArgumentException($"picture {w} x {h}");
        var t = Room(ref whole, Tile * Tile * 4); int dx = Edge + (Inner - w) / 2, dy = Edge + (Inner - h) / 2; for (var y = 0; y < h; y++) Buffer.BlockCopy(rgba, y * w * 4, t, ((dy + y) * Tile + dx) * 4, w * 4);
        var b = new byte[Bytes]; Bc7.Pack(t, Tile, Tile, b); return b;
    }
}

public sealed class Leaf
{
    public string Id; public UInt128 Key; public int Slot, W, H;
    public bool None;
}

public static class Mark
{
    public static UInt128 Of(IEnumerable<string> what) { var h = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', what))); return new UInt128(BitConverter.ToUInt64(h, 0), BitConverter.ToUInt64(h, 8)); }
    static readonly uint[] table = Table();
    static uint[] Table() { var t = new uint[256]; for (var i = 0u; i < 256; i++) { var c = i; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1; t[i] = c; } return t; }
    public static uint Sum(ReadOnlySpan<byte> b, uint before = 0) { var c = ~before; foreach (var x in b) c = table[(c ^ x) & 255] ^ c >> 8; return ~c; }
}

public sealed class BookFile : IDisposable
{
    const uint Sign = 0x4B4F4F42, SlotSign = 0x4641454C; const int Version = 1; readonly FileStream file; readonly Cut cut; readonly byte[] one;
    public static string Name(Cut c) => $"pictures{c.Inner}.dat";
    public static int Tidy(string folder, Cut now)
    {
        var gone = 0; if (!Directory.Exists(folder)) return 0;
        foreach (var f in Directory.GetFiles(folder, "pictures*.dat"))
        {
            var n = Path.GetFileName(f); if (n.Equals(Name(now), StringComparison.OrdinalIgnoreCase) || !int.TryParse(n["pictures".Length..^".dat".Length], out _)) continue;
            try { var h = new byte[4]; using (var s = File.OpenRead(f)) if (s.ReadAtLeast(h, 4, false) < 4 || BitConverter.ToUInt32(h, 0) != Sign) continue; File.Delete(f); gone++; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return gone;
    }
    public bool Fresh { get; private set; }
    public int Damaged { get; private set; }

    public BookFile(string path, Cut cut)
    {
        this.cut = cut; one = new byte[cut.Slot]; Directory.CreateDirectory(Path.GetDirectoryName(path)!); file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
        try { var h = new byte[Cut.Head]; var n = file.ReadAtLeast(h, h.Length, false); if (n < h.Length || !h.AsSpan().SequenceEqual(Header())) { file.SetLength(0); file.Position = 0; file.Write(Header()); file.Flush(); Fresh = true; } }
        catch { file.Dispose(); throw; }
    }
    byte[] Header() { var h = new byte[Cut.Head]; BitConverter.TryWriteBytes(h, Sign); BitConverter.TryWriteBytes(h.AsSpan(4), Version); BitConverter.TryWriteBytes(h.AsSpan(8), cut.Inner); BitConverter.TryWriteBytes(h.AsSpan(12), Mark.Sum(h.AsSpan(0, 12))); return h; }

    public IEnumerable<(Leaf leaf, byte[] bytes)> Read()
    {
        var had = new HashSet<string>(); file.Position = Cut.Head;
        for (var slot = 0; slot < cut.Most; slot++)
        {
            var n = file.ReadAtLeast(one, cut.Slot, false); if (n == 0) yield break; var l = n == cut.Slot ? Open(slot) : null;
            if (l == null || !had.Add(l.Id)) { if (n < cut.Slot || one.AsSpan().ContainsAnyExcept((byte)0)) Damaged++; if (n < cut.Slot) yield break; continue; }
            yield return (l, one);
        }
    }
    Leaf Open(int slot)
    {
        if (BitConverter.ToUInt32(one, 0) != SlotSign || BitConverter.ToUInt32(one, 60) != Sum()) return null; int w = BitConverter.ToUInt16(one, 44), h = BitConverter.ToUInt16(one, 46), len = one[49]; var none = one[48] == 1;
        if (len is 0 or > 24 || !none && (w < 1 || h < 1 || w > cut.Inner || h > cut.Inner)) return null;
        return new Leaf { Slot = slot, Id = Encoding.ASCII.GetString(one, 4, len), Key = new UInt128(BitConverter.ToUInt64(one, 28), BitConverter.ToUInt64(one, 36)), W = w, H = h, None = none };
    }
    uint Sum() => Mark.Sum(one.AsSpan(Cut.Head), Mark.Sum(one.AsSpan(0, 60)));
    public byte[] Bytes(byte[] slot) => slot.AsSpan(Cut.Head, cut.Bytes).ToArray();

    public static bool Fits(string id) => !string.IsNullOrEmpty(id) && id.Length <= 24 && id.All(char.IsAscii);
    public void Write(Leaf l, byte[] bytes)
    {
        if (!Fits(l.Id) || l.Slot < 0 || l.Slot >= cut.Most) throw new ArgumentException("slot " + l.Id); Array.Clear(one);
        BitConverter.TryWriteBytes(one, SlotSign); Encoding.ASCII.GetBytes(l.Id, one.AsSpan(4)); BitConverter.TryWriteBytes(one.AsSpan(28), (ulong)(l.Key >> 64)); BitConverter.TryWriteBytes(one.AsSpan(36), (ulong)l.Key);
        BitConverter.TryWriteBytes(one.AsSpan(44), (ushort)l.W); BitConverter.TryWriteBytes(one.AsSpan(46), (ushort)l.H); one[48] = (byte)(l.None ? 1 : 0); one[49] = (byte)l.Id.Length; bytes?.AsSpan(0, cut.Bytes).CopyTo(one.AsSpan(Cut.Head));
        BitConverter.TryWriteBytes(one.AsSpan(60), Sum()); file.Position = Cut.Head + (long)l.Slot * cut.Slot; file.Write(one); file.Flush();
    }
    public void Dispose() => file.Dispose();
}

public sealed class Shelf
{
    readonly Cut cut; readonly Dictionary<string, Leaf> all = new(); readonly SortedSet<int> free = new(); int end;
    public Shelf(Cut cut) => this.cut = cut;
    public int Count => all.Count; public int End => end;
    public Leaf Of(string id) => id != null && all.TryGetValue(id, out var l) ? l : null;
    public void Put(Leaf l) { for (; end < l.Slot; end++) free.Add(end); if (end == l.Slot) end++; free.Remove(l.Slot); all[l.Id] = l; }
    public int Room(string id, Func<string, bool> needed)
    {
        if (all.TryGetValue(id, out var had)) return had.Slot; if (free.Count > 0) return free.Min; if (end < cut.Most) return end;
        foreach (var l in all.Values) if (!needed(l.Id)) { all.Remove(l.Id); free.Add(l.Slot); return l.Slot; } return -1;
    }
}

public sealed class Filling
{
    public const int Tries = 2;
    readonly Shelf shelf; readonly HashSet<string> done = new(), under = new(); readonly Dictionary<string, int> bad = new(); IReadOnlyList<string> all = Array.Empty<string>(), seen = Array.Empty<string>(), mine = Array.Empty<string>(); HashSet<string> known = new(); int at, pass;
    public Filling(Shelf shelf) => this.shelf = shelf;
    public int Total => all.Count; public int Done => done.Count; public int Under => under.Count; public int Failed { get; private set; }
    public bool Needed(string id) => known.Contains(id);
    public void Set(IReadOnlyList<string> ids) { all = ids.Where(BookFile.Fits).Distinct().ToList(); known = all.ToHashSet(); done.Clear(); bad.Clear(); nextAt=resultAt=at = pass = Failed = 0; }
    internal void Revise(IReadOnlyList<string> ids)
    {
        all=ids.Where(BookFile.Fits).Distinct().ToList();
        known=all.ToHashSet();
        done.IntersectWith(known);
        foreach(var id in bad.Keys.Where(id=>!known.Contains(id)).ToArray()) bad.Remove(id);
        Failed=bad.Count(pair=>pair.Value>=Tries);
        nextAt=resultAt=at=pass=0;
    }
    public void See(IReadOnlyList<string> now, IReadOnlyList<string> favorites) { seen = now; mine = favorites; }
    bool Open(string id) => known.Contains(id) && !done.Contains(id) && !under.Contains(id);
    IReadOnlyList<string> following=Array.Empty<string>(), search=Array.Empty<string>();
    int nextAt, resultAt;
    internal void Prioritize(IReadOnlyList<string> nextPage,IReadOnlyList<string> results)
    {
        if(!ReferenceEquals(following,nextPage)) { following=nextPage??Array.Empty<string>();nextAt=0; }
        if(!ReferenceEquals(search,results)) { search=results??Array.Empty<string>();resultAt=0; }
    }
    string Prefer(IReadOnlyList<string> order,ref int cursor)
    {
        while(cursor<order.Count)
        {
            var id=order[cursor++];
            if(Open(id) && !bad.ContainsKey(id))return Take(id);
        }
        return null;
    }

    public string Next(bool seenOnly = false)
    {
        string old = null; foreach (var id in seen) if (Open(id) && bad.GetValueOrDefault(id) < Tries) { if (shelf.Of(id) == null) return Take(id); old ??= id; } if (old != null) return Take(old); if (seenOnly) return null;
        if(Prefer(following,ref nextAt) is {} soon)return soon;
        if(Prefer(search,ref resultAt) is {} match)return match;
        foreach (var id in mine) if (Open(id) && !bad.ContainsKey(id)) return Take(id);
        for (; pass < 3; pass++, at = 0) for (; at < all.Count; at++) { var id = all[at]; if (Open(id) && (pass == 2 || !bad.ContainsKey(id)) && (pass > 0 || shelf.Of(id) == null)) { at++; return Take(id); } }
        return null;
    }
    string Take(string id) { under.Add(id); return id; }
    public void Good(string id) { under.Remove(id); if (known.Contains(id)) done.Add(id); }
    public bool Fault(string id) { under.Remove(id); var n = bad[id] = bad.GetValueOrDefault(id) + 1; if (n < Tries) return false; Good(id); Failed++; return true; }
    public void Back(string id) { under.Remove(id); nextAt=resultAt=at = pass = 0; }
    public bool Finished => all.Count > 0 && done.Count >= known.Count;
}
