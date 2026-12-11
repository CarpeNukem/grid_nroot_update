using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;

/// <summary>
/// Textures as uncompressed B8G8R8A8 .tex files (format 0x1450) with a box-filtered mip chain. Uncompressed keeps the
/// writer tiny and the colours exact; gzipped, a 1024x1024 texture is usually a few hundred KB inside the plugin.
/// Keep sizes to powers of two.
/// </summary>
public static class TexWriter
{
    /// <summary>Writes name.tex.gz (what the plugin embeds and unzips) and a preview PNG in outDir/build.</summary>
    public static void Save(string outDir, string name, Bitmap bmp, int maxMips = 13)
    {
        var tex = Encode(bmp.Width, bmp.Height, Bgra(bmp), maxMips);
        var file = Path.Combine(outDir, name + ".tex.gz");
        using (var stream = File.Create(file))
        using (var zip = new GZipStream(stream, CompressionLevel.SmallestSize))
            zip.Write(tex);
        Directory.CreateDirectory(Path.Combine(outDir, "build"));
        bmp.Save(Path.Combine(outDir, "build", name + ".png"), ImageFormat.Png);
        Console.WriteLine($"{name}.tex.gz: {bmp.Width}x{bmp.Height}, {new FileInfo(file).Length} bytes");
    }

    /// <summary>The .tex file's bytes: an 80-byte header, then every mip level from the largest down.</summary>
    public static byte[] Encode(int width, int height, byte[] bgra, int maxMips = 13)
    {
        var levels = new List<byte[]> { bgra };
        int w = width, h = height;
        while (levels.Count < Math.Min(maxMips, 13) && (w > 4 || h > 4))
        {
            var src = levels[^1];
            int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
            var dst = new byte[nw * nh * 4];
            for (var y = 0; y < nh; y++)
                for (var x = 0; x < nw; x++)
                {
                    int x0 = Math.Min(w - 1, 2 * x), x1 = Math.Min(w - 1, 2 * x + 1), y0 = Math.Min(h - 1, 2 * y), y1 = Math.Min(h - 1, 2 * y + 1);
                    for (var c = 0; c < 4; c++)
                        dst[(y * nw + x) * 4 + c] = (byte)((src[(y0 * w + x0) * 4 + c] + src[(y0 * w + x1) * 4 + c] + src[(y1 * w + x0) * 4 + c] + src[(y1 * w + x1) * 4 + c] + 2) / 4);
                }
            levels.Add(dst);
            (w, h) = (nw, nh);
        }

        var header = new byte[80];
        BitConverter.GetBytes(0x00800000u).CopyTo(header, 0);   // attributes: a 2D texture
        BitConverter.GetBytes(0x1450u).CopyTo(header, 4);       // format: B8G8R8A8
        BitConverter.GetBytes((ushort)width).CopyTo(header, 8);
        BitConverter.GetBytes((ushort)height).CopyTo(header, 10);
        BitConverter.GetBytes((ushort)1).CopyTo(header, 12);    // depth
        header[14] = (byte)levels.Count;                        // mip levels
        header[15] = 0;                                         // array size
        BitConverter.GetBytes(0u).CopyTo(header, 16);           // the three texture LOD starts
        BitConverter.GetBytes(Math.Min(1u, (uint)levels.Count - 1)).CopyTo(header, 20);
        BitConverter.GetBytes(Math.Min(2u, (uint)levels.Count - 1)).CopyTo(header, 24);
        var offset = 80u;
        for (var i = 0; i < levels.Count; i++)
        {
            BitConverter.GetBytes(offset).CopyTo(header, 28 + 4 * i);
            offset += (uint)levels[i].Length;
        }

        var file = new byte[offset];
        header.CopyTo(file, 0);
        var at = 80;
        foreach (var level in levels)
        {
            level.CopyTo(file, at);
            at += level.Length;
        }
        return file;
    }

    /// <summary>A bitmap's pixels in B, G, R, A byte order (what Format32bppArgb holds in memory).</summary>
    public static byte[] Bgra(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[bmp.Width * bmp.Height * 4];
            for (var y = 0; y < bmp.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * bmp.Width * 4, bmp.Width * 4);
            return bytes;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }
}
