// Packs a small picture the way the graphics card reads it (BC7, only its mode 6: one line of colors with transparency per block
// of 4 x 4). A quarter of the size, and nothing to unpack when it is loaded.
// Written from the public description of the format. Runs on any thread.
using System;

namespace XicarusJei;

public static class Bc7
{
    static readonly int[] Share =
    {
        0,
        4,
        9,
        13,
        17,
        21,
        26,
        30,
        34,
        38,
        43,
        47,
        51,
        55,
        60,
        64
    };
    public static int Size(int w, int h) => w / 4 * (h / 4) * 16;

    // rgba: four bytes a pixel, both sides a multiple of 4. The rows keep their order
    public static void Pack(ReadOnlySpan<byte> rgba, int w, int h, Span<byte> into)
    {
        if (w % 4 != 0 || h % 4 != 0 || rgba.Length < w * h * 4 || into.Length < Size(w, h))
            throw new ArgumentException("size");
        Span<float> p = stackalloc float[64];
        var o = 0;
        for (var y = 0; y < h; y += 4)
            for (var x = 0; x < w; x += 4, o += 16)
            {
                for (var j = 0; j < 4; j++)
                    for (var i = 0; i < 4; i++)
                        for (var c = 0; c < 4; c++)
                            p[(j * 4 + i) * 4 + c] = rgba[((y + j) * w + x + i) * 4 + c];
                Block(p, into.Slice(o, 16));
            }
    }

    static void Block(Span<float> p, Span<byte> into)
    {
        // what is not seen has no color of its own: it takes that of its neighbors, else a dark edge shines in when the picture
        // is made smaller
        float sr = 0, sg = 0, sb = 0, sa = 0;
        for (var i = 0; i < 64; i += 4)
        {
            var a = p[i + 3];
            sr += p[i] * a;
            sg += p[i + 1] * a;
            sb += p[i + 2] * a;
            sa += a;
        }

        if (sa <= 0)
        {
            into.Clear();
            into[0] = 0x40;
            return;
        }

        for (var i = 0; i < 64; i += 4)
            if (p[i + 3] < 1)
            {
                p[i] = sr / sa;
                p[i + 1] = sg / sa;
                p[i + 2] = sb / sa;
            }

        Span<float> mid = stackalloc float[4],
            axis = stackalloc float[4],
            next = stackalloc float[4],
            lo = stackalloc float[4],
            hi = stackalloc float[4];
        Span<float> cov = stackalloc float[16];
        mid.Clear();
        cov.Clear();
        for (var i = 0; i < 64; i++)
            mid[i & 3] += p[i] / 16;
        for (var i = 0; i < 64; i += 4)
            for (var a = 0; a < 4; a++)
                for (var b = 0; b < 4; b++)
                    cov[a * 4 + b] += (p[i + a] - mid[a]) * (p[i + b] - mid[b]);
        // the direction in which the colors of the block differ the most
        var most = 0;
        for (var a = 1; a < 4; a++)
            if (cov[a * 5] > cov[most * 5])
                most = a;
        for (var a = 0; a < 4; a++)
            axis[a] = cov[most * 4 + a];
        if (cov[most * 5] <= 0)
            axis[most] = 1;
        for (var n = 0; n < 6; n++)
        {
            var len = 0f;
            for (var a = 0; a < 4; a++)
            {
                next[a] = 0;
                for (var b = 0; b < 4; b++)
                    next[a] += cov[a * 4 + b] * axis[b];
                len = Math.Max(len, Math.Abs(next[a]));
            }

            if (len <= 1e-6f)
                break;
            for (var a = 0; a < 4; a++)
                axis[a] = next[a] / len;
        }

        var norm = 0f;
        for (var a = 0; a < 4; a++)
            norm += axis[a] * axis[a];
        norm = MathF.Sqrt(norm);
        for (var a = 0; a < 4; a++)
            axis[a] /= norm > 0 ? norm : 1;
        float from = 0, to = 0;
        for (var i = 0; i < 64; i += 4)
        {
            var t = 0f;
            for (var a = 0; a < 4; a++)
                t += (p[i + a] - mid[a]) * axis[a];
            from = Math.Min(from, t);
            to = Math.Max(to, t);
        }

        for (var a = 0; a < 4; a++)
        {
            lo[a] = mid[a] + axis[a] * from;
            hi[a] = mid[a] + axis[a] * to;
        }

        Span<int> e0 = stackalloc int[4], e1 = stackalloc int[4], b0 = stackalloc int[4], b1 = stackalloc int[4];
        Span<int> at = stackalloc int[16], best = stackalloc int[16];
        var least = float.MaxValue;
        for (var n = 0; n < 3; n++)
        {
            Round(lo, e0);
            Round(hi, e1);
            var wrong = Choose(p, e0, e1, at);
            if (wrong < least)
            {
                least = wrong;
                e0.CopyTo(b0);
                e1.CopyTo(b1);
                at.CopyTo(best);
            }
            else
                break;
            if (n == 2 || !Better(p, at, lo, hi))
                break;
        }

        // the first pixel's number has one bit less, so it must be in the lower half
        if (best[0] > 7)
        {
            for (var a = 0; a < 4; a++)
                (b0[a], b1[a]) = (b1[a], b0[a]);
            for (var i = 0; i < 16; i++)
                best[i] = 15 - best[i];
        }

        ulong low = 0x40, high = 0;
        var bit = 7;
        for (var a = 0; a < 4; a++)
        {
            Put(b0[a] >> 1, 7);
            Put(b1[a] >> 1, 7);
        }

        Put(b0[0] & 1, 1);
        Put(b1[0] & 1, 1);
        Put(best[0], 3);
        for (var i = 1; i < 16; i++)
            Put(best[i], 4);
        BitConverter.TryWriteBytes(into, low);
        BitConverter.TryWriteBytes(into[8..], high);
        void Put(int v, int bits)
        {
            var u = (ulong)v;
            if (bit < 64)
            {
                low |= u << bit;
                if (bit + bits > 64)
                    high |= u >> 64 - bit;
            }
            else
                high |= u << bit - 64;
            bit += bits;
        }
    }

    // seven bits each and one last bit shared by all four: the one of the two that comes nearer
    static void Round(Span<float> want, Span<int> end)
    {
        Span<int> t = stackalloc int[4];
        var least = float.MaxValue;
        for (var last = 0; last < 2; last++)
        {
            var wrong = 0f;
            for (var a = 0; a < 4; a++)
            {
                t[a] = Math.Clamp((int)MathF.Round((want[a] - last) / 2), 0, 127) * 2 + last;
                var d = t[a] - want[a];
                wrong += d * d;
            }

            if (wrong < least)
            {
                least = wrong;
                t.CopyTo(end);
            }
        }
    }

    static float Choose(Span<float> p, Span<int> e0, Span<int> e1, Span<int> at)
    {
        Span<float> line = stackalloc float[64];
        for (var i = 0; i < 16; i++)
            for (var a = 0; a < 4; a++)
                line[i * 4 + a] = (64 - Share[i]) * e0[a] + Share[i] * e1[a] + 32 >> 6;
        var len = 0f;
        for (var a = 0; a < 4; a++)
            len += (e1[a] - e0[a]) * (e1[a] - e0[a]);
        var sum = 0f;
        for (var i = 0; i < 16; i++)
        {
            var t = 0f;
            for (var a = 0; a < 4; a++)
                t += (p[i * 4 + a] - e0[a]) * (e1[a] - e0[a]);
            var near = len > 0 ? Math.Clamp((int)MathF.Round(t / len * 15), 0, 15) : 0;
            var least = float.MaxValue;
            for (var k = Math.Max(0, near - 1); k <= Math.Min(15, near + 1); k++)
            {
                var d = 0f;
                for (var a = 0; a < 4; a++)
                {
                    var x = p[i * 4 + a] - line[k * 4 + a];
                    d += x * x;
                }

                if (d < least)
                {
                    least = d;
                    at[i] = k;
                }
            }

            sum += least;
        }

        return sum;
    }

    // with every pixel's place on the line known, the two ends that fit them best
    static bool Better(Span<float> p, Span<int> at, Span<float> lo, Span<float> hi)
    {
        float aa = 0, ab = 0, bb = 0;
        Span<float> x = stackalloc float[4], y = stackalloc float[4];
        x.Clear();
        y.Clear();
        for (var i = 0; i < 16; i++)
        {
            var t = Share[at[i]] / 64f;
            var s = 1 - t;
            aa += s * s;
            ab += s * t;
            bb += t * t;
            for (var a = 0; a < 4; a++)
            {
                x[a] += s * p[i * 4 + a];
                y[a] += t * p[i * 4 + a];
            }
        }

        var det = aa * bb - ab * ab;
        if (MathF.Abs(det) < 1e-4f)
            return false;
        for (var a = 0; a < 4; a++)
        {
            lo[a] = Math.Clamp((x[a] * bb - y[a] * ab) / det, 0, 255);
            hi[a] = Math.Clamp((y[a] * aa - x[a] * ab) / det, 0, 255);
        }

        return true;
    }

    // back to pixels, for the tests and for a card that cannot read it
    public static void Unpack(ReadOnlySpan<byte> from, int w, int h, Span<byte> rgba)
    {
        var o = 0;
        Span<int> e = stackalloc int[8];
        for (var y = 0; y < h; y += 4)
            for (var x = 0; x < w; x += 4, o += 16)
            {
                var b = from.Slice(o, 16);
                var bit = 0;
                int Get(ReadOnlySpan<byte> s, int n)
                {
                    var v = 0;
                    for (var i = 0; i < n; i++, bit++)
                        v |= (s[bit >> 3] >> (bit & 7) & 1) << i;
                    return v;
                }

                if (!b.ContainsAnyExcept((byte)0))
                {
                    for (var j = 0; j < 4; j++)
                        rgba.Slice(((y + j) * w + x) * 4, 16).Clear();
                    continue;
                } // a card shows such a block as clear

                if (Get(b, 7) != 0x40)
                    throw new FormatException("another mode");
                for (var i = 0; i < 8; i++)
                    e[i] = Get(b, 7) << 1;
                int l0 = Get(b, 1), l1 = Get(b, 1);
                for (var a = 0; a < 4; a++)
                {
                    e[a * 2] |= l0;
                    e[a * 2 + 1] |= l1;
                }

                for (var i = 0; i < 16; i++)
                {
                    var k = Share[Get(b, i == 0 ? 3 : 4)];
                    for (var a = 0; a < 4; a++)
                        rgba[((y + i / 4) * w + x + i % 4) * 4 + a] = (byte)((64 - k) * e[a * 2] + k * e[a * 2 + 1] + 32 >> 6);
                }
            }
    }
}
