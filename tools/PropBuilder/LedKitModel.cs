// The stage's LED kit: the pieces the deck builds its visualisers from, on the stage's front edge and on the LED
// screens (the owner, 2026-12-11: edge styles "pixelated like older boomboxes ... waveform, waveline", visualisers on
// the screens, and "choose colors or color gammas for all effects"). A piece's colour is in its model: the deck shows
// the piece of the colour nearest the one it wants, as the moving heads' lenses do, and makes the piece again when the
// colour changes. Nothing is recoloured in the game's memory.
//
// The colours (the deck's Stage/StagePalette.cs LedColours, built the same way): 0 white, 1..24 the hues every 15
// degrees at full saturation (1 red), 25..48 the same hues pale (saturation PaleSaturation).
//
// Frame: a piece's own. Origin at the middle of its foot; x across, y up, z out towards the viewer. 1 wide and 1 tall at
// scale 1: the deck scales x to its width and y to its height.
//
//   led_bar_NN    a solid bar in colour NN, Depth deep (never scaled): a coloured edge each side of a paler core, as
//                 the stage edge's first bars and the truss's LED strips. The edge's bars, blocks, waveform and line,
//                 and the screens' bars and lines
//
// grid_led2_ (2026-12-11): bars only (the screens' squares of LEDs were "too big", so they draw thin bars too), the core
// less white (the owner: the edge "very bright"); the deck lowers the material's glow too.
//
// One material: ledbar (an atlas of solid cells, ledbar_d, glow all over). The normal is the moving head's flat_n.
// Every colour is baked as its square root: glow = g_EmissiveColor x diffuse^2 x A, so the glow is the colour itself.
// Specular: R = specular strength, G = ROUGHNESS, B = METALNESS, A = glow; written byte by byte, never drawn with GDI+.
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;

public static class LedKitModel
{
    // Must match the deck's Stage/StageRig.Leds.cs (the folder is the moving head's): the models name their materials
    // by these paths. Bump the prefix with every change, here and there, or the game keeps the old files.
    public const string Prefix = "grid_led2_";
    static string Material(string name) => $"{MovingHeadModel.Folder}/material/{Prefix}{name}.mtrl";

    public const int Hues = 24, Colours = 1 + 2 * Hues;
    const float PaleSaturation = 0.45f;

    const float Depth = 0.012f, Core = 0.4f, CorePale = 0.3f;

    // ledbar_d: 256 x 256, 16 x 16 cells of 16 px; cell 2i is colour i's edge, 2i + 1 its core.
    const int BarPx = 256, BarCell = 16, BarPerRow = BarPx / BarCell;


    /// <summary>Colour <paramref name="index"/> of the kit, each channel 0 to 1.</summary>
    public static Vector3 Colour(int index)
    {
        if (index <= 0 || index >= Colours)
            return Vector3.One;
        var pale = index > Hues;
        var hue = (pale ? index - 1 - Hues : index - 1) * (360f / Hues);
        return Hsv(hue, pale ? PaleSaturation : 1f);
    }

    static Vector3 Hsv(float hue, float saturation)
    {
        var h = hue / 60f;
        var x = 1f - MathF.Abs(h % 2f - 1f);
        var (r, g, b) = (int)h switch
        {
            0 => (1f, x, 0f),
            1 => (x, 1f, 0f),
            2 => (0f, 1f, x),
            3 => (0f, x, 1f),
            4 => (x, 0f, 1f),
            _ => (1f, 0f, x),
        };
        return Vector3.Lerp(Vector3.One, new Vector3(r, g, b), saturation);
    }

    public static void Build(string outDir)
    {
        Directory.CreateDirectory(outDir);

        for (var i = 0; i < Colours; i++)
        {
            var bar = new Mesh(0);
            Bar(bar, BarUv(2 * i), BarUv(2 * i + 1));
            Write(outDir, $"led_bar_{i:00}", [Material("ledbar")], bar);
        }

        var bd = new byte[BarPx * BarPx * 4];
        for (var i = 0; i < Colours; i++)
        {
            var c = Colour(i);
            FillBarCell(bd, 2 * i, c);
            FillBarCell(bd, 2 * i + 1, Vector3.Lerp(c, Vector3.One, CorePale));
        }
        Save(outDir, "ledbar_d", BarPx, BarPx, bd, 3);
        Save(outDir, "ledbar_s", 64, 64, Uniform(64, (0, 255, 0, 255)), 4);

        Console.WriteLine("done: " + outDir);
    }

    static Vector2 BarUv(int cell) => new((cell % BarPerRow + 0.5f) * BarCell / BarPx, (cell / BarPerRow + 0.5f) * BarCell / BarPx);

    /// <summary>
    /// A bar: a box x -0.5..0.5, y 0..1, z 0..Depth, its front split into an edge, a core (Core of the width) and an
    /// edge, every other face the edge's colour.
    /// </summary>
    static void Bar(Mesh m, Vector2 edge, Vector2 core)
    {
        Vector3 lo = new(-0.5f, 0f, 0f), hi = new(0.5f, 1f, Depth);
        void Face(Vector3 n, Vector2 uv, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            => m.Quad(m.Add(a, n, uv), m.Add(b, n, uv), m.Add(c, n, uv), m.Add(d, n, uv));
        Face(Vector3.UnitX, edge, new(hi.X, lo.Y, lo.Z), new(hi.X, hi.Y, lo.Z), new(hi.X, hi.Y, hi.Z), new(hi.X, lo.Y, hi.Z));
        Face(-Vector3.UnitX, edge, new(lo.X, lo.Y, lo.Z), new(lo.X, lo.Y, hi.Z), new(lo.X, hi.Y, hi.Z), new(lo.X, hi.Y, lo.Z));
        Face(Vector3.UnitY, edge, new(lo.X, hi.Y, lo.Z), new(lo.X, hi.Y, hi.Z), new(hi.X, hi.Y, hi.Z), new(hi.X, hi.Y, lo.Z));
        Face(-Vector3.UnitY, edge, new(lo.X, lo.Y, lo.Z), new(hi.X, lo.Y, lo.Z), new(hi.X, lo.Y, hi.Z), new(lo.X, lo.Y, hi.Z));
        Face(-Vector3.UnitZ, edge, new(lo.X, lo.Y, lo.Z), new(lo.X, hi.Y, lo.Z), new(hi.X, hi.Y, lo.Z), new(hi.X, lo.Y, lo.Z));
        float[] xs = [lo.X, -Core / 2, Core / 2, hi.X];
        for (var k = 0; k < 3; k++)
            Face(Vector3.UnitZ, k == 1 ? core : edge, new(xs[k], lo.Y, hi.Z), new(xs[k + 1], lo.Y, hi.Z), new(xs[k + 1], hi.Y, hi.Z), new(xs[k], hi.Y, hi.Z));
    }


    static void FillBarCell(byte[] d, int cell, Vector3 colour)
    {
        var (r, g, b) = Root(colour);
        int x0 = cell % BarPerRow * BarCell, y0 = cell / BarPerRow * BarCell;
        for (var y = y0; y < y0 + BarCell; y++)
            for (var x = x0; x < x0 + BarCell; x++)
            {
                var i = (y * BarPx + x) * 4;
                (d[i], d[i + 1], d[i + 2], d[i + 3]) = (b, g, r, 255);
            }
    }

    /// <summary>The colour's square root as bytes, so the glow (diffuse squared) is the colour.</summary>
    static (byte R, byte G, byte B) Root(Vector3 c)
        => ((byte)MathF.Round(MathF.Sqrt(c.X) * 255), (byte)MathF.Round(MathF.Sqrt(c.Y) * 255), (byte)MathF.Round(MathF.Sqrt(c.Z) * 255));


    static byte[] Uniform(int size, (byte S, byte Rough, byte Metal, byte Glow) texel)
    {
        var s = new byte[size * size * 4];
        for (var i = 0; i < s.Length; i += 4)
            (s[i], s[i + 1], s[i + 2], s[i + 3]) = texel;
        return s;
    }

    static void Write(string outDir, string name, string[] materials, Mesh mesh)
    {
        MdlWriter.Write(Path.Combine(outDir, name + ".mdl"), materials, [mesh]);
        ObjWriter.Write(Path.Combine(outDir, "build", name + ".obj"), [mesh]);
    }

    static void Save(string outDir, string name, int w, int h, byte[] bgra, int maxMips)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < h; y++)
            System.Runtime.InteropServices.Marshal.Copy(bgra, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
        bmp.UnlockBits(data);
        TexWriter.Save(outDir, name, bmp, maxMips: maxMips);
    }
}
