using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Lumina.Data.Files;

/// <summary>
/// png: a .tex or .atex (on disk, or a game path) as a PNG, its largest mip, for looking at art before it's used: the
/// DJ logos in The Grid DJ VFX for the stage's pixel screen, say. Lumina decodes the block formats.
/// </summary>
public static class TexToPng
{
    public static void Convert(string outDir, IEnumerable<string> paths)
    {
        Directory.CreateDirectory(outDir);
        foreach (var path in paths)
        {
            var tex = File.Exists(path)
                ? GameFiles.Data.GetFileFromDisk<TexFile>(path)
                : GameFiles.Data.GetFile<TexFile>(path) ?? throw new FileNotFoundException("Neither in the game nor on disk: " + path);
            int width = tex.Header.Width, height = tex.Header.Height;
            var bgra = tex.ImageData;
            using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            var bits = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            for (var y = 0; y < height; y++)
                Marshal.Copy(bgra, y * width * 4, bits.Scan0 + y * bits.Stride, width * 4);
            bmp.UnlockBits(bits);
            var name = Path.GetFileNameWithoutExtension(path) + ".png";
            bmp.Save(Path.Combine(outDir, name), ImageFormat.Png);
            Console.WriteLine($"{name}: {width}x{height}, {tex.Header.Format}");
        }
    }
}
