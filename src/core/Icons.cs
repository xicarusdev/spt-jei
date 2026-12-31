using System;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;

namespace XicarusJei;

// The icons in core/icons are ordinary 64 x 64 grayscale PNG files, embedded in the dll as they are.
// White is the drawing, black is empty. They come from Tabler Icons (MIT), see TABLER-LICENSE.txt.
// The game's own sprite is used where there is one, these are the fallback.
public static class Icons
{
    const int Side = 64;
    const string Folder = "icons/";
    const string Ending = ".png";
    static readonly Assembly Home = typeof(Icons).Assembly;
    static readonly HashSet<string> Known = Home.GetManifestResourceNames()
        .Where(name => name.StartsWith(Folder, StringComparison.Ordinal) && name.EndsWith(Ending, StringComparison.Ordinal))
        .Select(name => name[Folder.Length..^Ending.Length])
        .ToHashSet();

    public static IEnumerable<string> Names => Known;

    public static bool Has(string name) => name != null && Known.Contains(name);

    // the icon as one byte of opacity for each pixel, top row first
    public static byte[] Paint(string name, int size)
    {
        if (size < 1 || size > 4096)
            throw new ArgumentOutOfRangeException(nameof(size));
        if (!Has(name))
            return new byte[size * size];

        var source = ReadPng(name);
        if (size == Side)
            return source;

        var scaled = new byte[size * size];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                scaled[y * size + x] = source[Side * ((2 * y + 1) * 32 / size) + (2 * x + 1) * 32 / size];
        return scaled;
    }

    // Reads only the kind of PNG that is in core/icons: 8 bit grayscale, one IDAT chunk, rows without a filter.
    static byte[] ReadPng(string name)
    {
        using var file = Home.GetManifestResourceStream(Folder + name + Ending);
        using var reader = new BinaryReader(file);
        reader.ReadBytes(8); // PNG signature
        while (true)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(reader.ReadBytes(4));
            var kind = System.Text.Encoding.ASCII.GetString(reader.ReadBytes(4));
            var data = reader.ReadBytes(length);
            reader.ReadBytes(4); // checksum
            if (kind != "IDAT")
                continue;

            var pixels = new byte[Side * Side];
            using var rows = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
            for (var y = 0; y < Side; y++)
            {
                if (rows.ReadByte() != 0)
                    throw new InvalidDataException($"{name}{Ending}: a filtered row");
                rows.ReadExactly(pixels, y * Side, Side);
            }

            return pixels;
        }
    }
}
