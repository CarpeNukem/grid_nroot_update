// The stage's LED screens (the owner, 2026-12-10: "screen should look like pixelated screen I guess?", 256 x 128
// LEDs, "Behind DJ + two side screens", "The DJ picks theirs", the Grid logo between sets). The logos are the Grid DJ
// VFX mod's DJ wordmarks, the DJCarpe mod's CARPE NUKEM wordmark and the VFX project's neon Grid render
// (art/screens/<id>.png, art/grid_logo_neon_noglow.png).
//
// Frame: a screen's own, as the VFX project's stage_screens.json places it. Origin at the middle of the casing's bottom
// edge, halfway through its depth, the screen facing +z, x across, y up. The casing is 1 wide and 0.5 tall at scale 1,
// Depth deep: the deck scales x and y to the screen's width W and leaves z, so it fills W x W/2 and stays Depth deep.
//
//   screen_frame    the casing: a black box, the LEDs inset Bezel (of the width) round its front
//   screen_<id>     the LEDs showing one logo: a quad just in front of the casing (one model per logo, each with its
//                   own material: the deck shows the one picked and hides the rest)
//   screen_dark     every LED off: the face under a visualiser's lit cells (the LED kit, LedKitModel)
//   screen_count_N  the owner's countdown, N from 10 to 1 (art/screens/count, neon digits drawn by a script): the whole
//                   picture fitted, not cropped, so every number stands the same size
//   screen_bar      a black box 1 x 1 x 1, origin at the middle of its bottom face: the deck stretches it into the
//                   back screen's hanging arms and the side screens' legs
//
// Each logo is cropped to what shows of it, fitted into the 256 x 128 LEDs, averaged into each LED, and drawn LedPitch
// texels apart as round LEDs in a near-black grid (1024 x 512). One small specular map serves every logo, glow (A) full
// all over: glow = g_EmissiveColor x diffuse^2 x A, so an LED glows in its own colour while the gaps and an off LED,
// nearly black, stay dark. (A mask with no glow in the gaps would dim a far screen twice over once the mips average
// the grid.) The deck's screens' material glows ScreenGlow times as strongly, for the LEDs' share of the panel.
// Specular: R = specular strength, G = ROUGHNESS, B = METALNESS, A = glow; written byte by byte, never drawn with GDI+.
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;

public static class ScreenModel
{
    // Must match the deck's Stage/StageRig.Screens.cs. Bump with every change, here and there.
    public const string Prefix = "grid_screen2_";
    static string Material(string name) => $"{MovingHeadModel.Folder}/material/{Prefix}{name}.mtrl";

    /// <summary>The logos, in the deck's order (its StageRig.ScreenLogos): id, and the art under art/.</summary>
    public static readonly (string Id, string Art)[] Logos =
    [
        ("grid", "grid_logo_neon_noglow.png"),
        ("carpe", "screens/carpe.png"),
        ("blackberry", "screens/blackberry.png"),
        ("catato", "screens/catato.png"),
        ("drakode", "screens/drakode.png"),
        ("k_v", "screens/k_v.png"),
        ("kagetsu", "screens/kagetsu.png"),
        ("rhas", "screens/rhas.png"),
        ("vanta", "screens/vanta.png"),
        // The owner's, 2026-12-11 (Fiara's from a WebP, saved as PNG).
        ("shaala", "screens/shaala.png"),
        ("fiara", "screens/fiara.png"),
    ];

    /// <summary>The countdown's numbers, 10 down to 1, in the deck's order (its StageRig.CountFrom): fitted whole.</summary>
    public static readonly (string Id, string Art)[] Counts =
        Enumerable.Range(1, 10).Reverse().Select(n => ($"count_{n}", $"screens/count/count_{n}.png")).ToArray();

    public const int LedsWide = 256, LedsHigh = 128, LedPitch = 4;
    const int TexW = LedsWide * LedPitch, TexH = LedsHigh * LedPitch;
    const float Bezel = 0.012f, Depth = 0.08f, LedsOut = 0.002f;

    // A logo fills at most this much of the screen, its shape kept; art fainter than CropBelow (alpha) is cropped off.
    const float Fill = 0.9f;
    const int CropBelow = 10;

    // An LED's disc: this far from its middle (in pitches) fully lit, fading out by Edge.
    const float Core = 0.32f, Edge = 0.46f;

    // Colours: the gaps, an LED that's off (a faint grey, as real panels show), and below this an LED counts as off.
    static readonly (byte R, byte G, byte B) Gap = (5, 5, 7), OffLed = (16, 16, 20);
    const int OffBelow = 12;

    public static void Build(string artDir, string outDir)
    {
        Directory.CreateDirectory(outDir);

        // The casing.
        var frame = new Mesh(0);
        Casing(frame);
        Write(outDir, "screen_frame", [Material("frame")], frame);
        var bar = new Mesh(0);
        Box(bar, new(-0.5f, 0f, -0.5f), new(0.5f, 1f, 0.5f));
        Write(outDir, "screen_bar", [Material("frame")], bar);
        var fd = new byte[64 * 64 * 4];
        var fs = new byte[64 * 64 * 4];
        for (var i = 0; i < fd.Length; i += 4)
        {
            (fd[i], fd[i + 1], fd[i + 2], fd[i + 3]) = (26, 24, 24, 255);
            // Matt black plastic: a little specular, rough, not metal, no glow.
            (fs[i], fs[i + 1], fs[i + 2], fs[i + 3]) = (40, 200, 0, 0);
        }
        Save(outDir, "screen_frame_d", 64, 64, fd);
        Save(outDir, "screen_frame_s", 64, 64, fs);

        // The shared specular: the panel glossy black, glowing all over (as bright as its colour, squared).
        var mask = new byte[64 * 64 * 4];
        for (var i = 0; i < mask.Length; i += 4)
            (mask[i], mask[i + 1], mask[i + 2], mask[i + 3]) = (70, 90, 0, 255);
        Save(outDir, "screen_s", 64, 64, mask);

        // screen_dark: every LED off, the face a visualiser lights with the LED kit's cells (LedKitModel).
        foreach (var (id, art, crop) in Logos.Append(("dark", "")).Select(l => (Id: l.Item1, Art: l.Item2, Crop: true)).Concat(Counts.Select(c => (c.Id, c.Art, Crop: false))))
        {
            var leds = art.Length == 0 ? new (int, int, int)[LedsWide * LedsHigh] : Leds(Path.Combine(artDir, art), crop);
            var d = new byte[TexW * TexH * 4];
            for (var y = 0; y < TexH; y++)
                for (var x = 0; x < TexW; x++)
                {
                    var (r, g, b) = leds[y / LedPitch * LedsWide + x / LedPitch];
                    var lit = Math.Max(r, Math.Max(g, b)) >= OffBelow;
                    var led = lit ? (r, g, b) : OffLed;
                    var c = Coverage(x, y);
                    var i = (y * TexW + x) * 4;
                    d[i] = Mix(Gap.B, led.Item3, c);
                    d[i + 1] = Mix(Gap.G, led.Item2, c);
                    d[i + 2] = Mix(Gap.R, led.Item1, c);
                    d[i + 3] = 255;
                }
            Save(outDir, $"screen_{id}_d", TexW, TexH, d);

            var face = new Mesh(0);
            Face(face);
            Write(outDir, $"screen_{id}", [Material(id)], face);
        }

        Console.WriteLine("done: " + outDir);
    }

    /// <summary>How much of texel (x, y) an LED covers: 1 at its middle, 0 in the gaps.</summary>
    static float Coverage(int x, int y)
    {
        var dx = (x % LedPitch + 0.5f) / LedPitch - 0.5f;
        var dy = (y % LedPitch + 0.5f) / LedPitch - 0.5f;
        var r = MathF.Sqrt(dx * dx + dy * dy);
        return r <= Core ? 1f : r >= Edge ? 0f : (Edge - r) / (Edge - Core);
    }

    static byte Mix(byte a, int b, float t) => (byte)MathF.Round(a + (b - a) * t);

    /// <summary>
    /// The logo fitted into the LEDs (its shape kept, centred, on black), each LED the average of the art it covers:
    /// cropped to what shows of it, or (<paramref name="crop"/> false) the whole picture.
    /// </summary>
    static (int R, int G, int B)[] Leds(string file, bool crop = true)
    {
        using var src = new Bitmap(file);
        int w = src.Width, h = src.Height;
        var data = src.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, px, y * w * 4, w * 4);
        src.UnlockBits(data);

        // What shows of the art: its bounds where it isn't (nearly) see-through or black.
        int left = w, top = h, right = -1, bottom = -1;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                if (px[i + 3] < CropBelow || Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) * px[i + 3] / 255 < OffBelow)
                    continue;
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
            }
        if (right < 0)
            throw new InvalidOperationException($"{file} shows nothing.");
        if (!crop)
            (left, top, right, bottom) = (0, 0, w - 1, h - 1);
        int cw = right - left + 1, ch = bottom - top + 1;

        // LEDs per source pixel, and where the art's corner lands.
        var s = Fill * MathF.Min((float)LedsWide / cw, (float)LedsHigh / ch);
        var ox = (LedsWide - cw * s) / 2 - left * s;
        var oy = (LedsHigh - ch * s) / 2 - top * s;
        var sum = new double[LedsWide * LedsHigh * 3];
        for (var y = top; y <= bottom; y++)
        {
            var ly = (int)MathF.Floor(oy + (y + 0.5f) * s);
            if (ly is < 0 or >= LedsHigh)
                continue;
            for (var x = left; x <= right; x++)
            {
                var lx = (int)MathF.Floor(ox + (x + 0.5f) * s);
                if (lx is < 0 or >= LedsWide)
                    continue;
                var i = (y * w + x) * 4;
                var a = px[i + 3] / 255.0;
                var o = (ly * LedsWide + lx) * 3;
                // Over black: the colour times its alpha.
                sum[o] += px[i + 2] * a;
                sum[o + 1] += px[i + 1] * a;
                sum[o + 2] += px[i] * a;
            }
        }

        // Each LED holds 1/s^2 source pixels where the art covers it fully: dividing by that keeps edge LEDs dim.
        var area = 1.0 / (s * s);
        var leds = new (int, int, int)[LedsWide * LedsHigh];
        for (var k = 0; k < leds.Length; k++)
            leds[k] = (Clamp(sum[3 * k] / area), Clamp(sum[3 * k + 1] / area), Clamp(sum[3 * k + 2] / area));
        return leds;
    }

    static int Clamp(double v) => (int)Math.Clamp(Math.Round(v), 0, 255);

    /// <summary>The LEDs: a quad inset Bezel in the casing's front, just in front of it, its texture upright to a viewer in front.</summary>
    static void Face(Mesh m)
    {
        var n = Vector3.UnitZ;
        float x0 = -0.5f + Bezel, x1 = 0.5f - Bezel, y0 = Bezel, y1 = 0.5f - Bezel, z = Depth / 2 + LedsOut;
        m.Quad(m.Add(new(x0, y0, z), n, new(0f, 1f)), m.Add(new(x1, y0, z), n, new(1f, 1f)),
               m.Add(new(x1, y1, z), n, new(1f, 0f)), m.Add(new(x0, y1, z), n, new(0f, 0f)));
    }

    /// <summary>The casing: 1 x 0.5, Depth deep about the origin.</summary>
    static void Casing(Mesh m)
        => Box(m, new(-0.5f, 0f, -Depth / 2), new(0.5f, 0.5f, Depth / 2));

    static void Box(Mesh m, Vector3 lo, Vector3 hi)
    {
        var uv = new Vector2(0.5f, 0.5f);
        void Face(Vector3 n, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            => m.Quad(m.Add(a, n, uv), m.Add(b, n, uv), m.Add(c, n, uv), m.Add(d, n, uv));
        Face(Vector3.UnitX, new(hi.X, lo.Y, lo.Z), new(hi.X, hi.Y, lo.Z), new(hi.X, hi.Y, hi.Z), new(hi.X, lo.Y, hi.Z));
        Face(-Vector3.UnitX, new(lo.X, lo.Y, lo.Z), new(lo.X, lo.Y, hi.Z), new(lo.X, hi.Y, hi.Z), new(lo.X, hi.Y, lo.Z));
        Face(Vector3.UnitY, new(lo.X, hi.Y, lo.Z), new(lo.X, hi.Y, hi.Z), new(hi.X, hi.Y, hi.Z), new(hi.X, hi.Y, lo.Z));
        Face(-Vector3.UnitY, new(lo.X, lo.Y, lo.Z), new(hi.X, lo.Y, lo.Z), new(hi.X, lo.Y, hi.Z), new(lo.X, lo.Y, hi.Z));
        Face(-Vector3.UnitZ, new(lo.X, lo.Y, lo.Z), new(lo.X, hi.Y, lo.Z), new(hi.X, hi.Y, lo.Z), new(hi.X, lo.Y, lo.Z));
        Face(Vector3.UnitZ, new(lo.X, lo.Y, hi.Z), new(hi.X, lo.Y, hi.Z), new(hi.X, hi.Y, hi.Z), new(lo.X, hi.Y, hi.Z));
    }

    static void Write(string outDir, string name, string[] materials, Mesh mesh)
    {
        MdlWriter.Write(Path.Combine(outDir, name + ".mdl"), materials, [mesh]);
        ObjWriter.Write(Path.Combine(outDir, "build", name + ".obj"), [mesh]);
    }

    static void Save(string outDir, string name, int w, int h, byte[] bgra)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < h; y++)
            System.Runtime.InteropServices.Marshal.Copy(bgra, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
        bmp.UnlockBits(data);
        TexWriter.Save(outDir, name, bmp, maxMips: 6);
    }
}
