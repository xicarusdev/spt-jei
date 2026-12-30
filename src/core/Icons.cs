using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
namespace XicarusJei;

public static partial class Icons
{
    public static IEnumerable<string> Names => paths.Keys;
    public static bool Has(string name) => name != null && paths.ContainsKey(name);
    public static byte[] Paint(string name, int size)
    {
        if (size < 1 || size > 4096) throw new ArgumentOutOfRangeException(nameof(size));
        if (!Has(name)) return new byte[size * size];
        using var bytes = new MemoryStream(Convert.FromBase64String(paths[name]));
        using var stream = new ZLibStream(bytes, CompressionMode.Decompress);
        var source = new byte[64*64];
        stream.ReadExactly(source);
        if (size == 64) return source;
        var dest = new byte[size*size];
        for (var y=0; y<size; y++)
            for (var x=0; x<size; x++)
                dest[y*size+x] = source[64*((2*y+1)*32/size)+(2*x+1)*32/size];
        return dest;
    }
}
