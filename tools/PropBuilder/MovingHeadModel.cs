// A moving-head stage light for the Grid's DJ truss (the owner, 2026-12-09: "I want truss to host some movable
// spotlights, lasers, speakers, full DJ stage stuff"). The deck hangs one under every moving-head mount of the truss and
// turns it every frame: the yoke pans about the vertical, the head tilts in the yoke, and a real game spotlight and a
// beam effect leave the lens.
//
// Frame: the fixture's own, hanging. y up, origin at the clamp, where the fixture meets the truss's bottom chord; the
// fixture hangs below it. x across the base (the yoke's arms), z towards the base's front (its display).
//
//   base.mdl       clamp, bracket and base housing: never moves
//   yoke.mdl       origin on the pan axis at the base's underside (YokeY below the clamp): turned about y by the pan
//   head.mdl       origin on the tilt axis (TiltY below the yoke's origin): turned about x by the tilt, then about y by
//                  the pan; the beam leaves along its +z, through the lens at LensZ
//   lens_dark.mdl  the lens unlit (glass), and lens_white, lens_h00 to lens_h11 (twelve hues 30 degrees apart, red
//                  first): the lens lit in that colour. Each is posed like the head; the deck shows one at a time.
//
// One material, mh: an atlas of solid cells (mh_d, flat_n, mh_s). Specular textures: R = specular strength,
// G = ROUGHNESS (0 shines like glass), B = METALNESS, A = glow (glow = g_EmissiveColor x diffuse^2 x A); written byte by byte, never
// drawn with GDI+ (it zeroes R and G wherever A is 0).
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;

public static class MovingHeadModel
{
    // Must match the deck's Stage/StageRig.cs (Folder, Prefix and the sizes below): the models name their material by
    // these paths. Bump the prefix with every change, here and there, or the game keeps the old files.
    public const string Folder = "bgcommon/hou/indoor/general/0453";
    public const string Prefix = "grid_mh3_";
    static string Material(string name) => $"{Folder}/material/{Prefix}{name}.mtrl";

    // The fixture's joints, in yalms (StageRig's YokeAt, HeadAt and LensZ).
    public const float YokeY = -0.27f, TiltY = -0.38f, LensZ = 0.205f;
    const float LensRadius = 0.115f, HotRadius = 0.05f;

    public const int Hues = 12;

    // ---- the atlas: 256 x 256, 8 x 8 cells of 32 px, each a solid colour.
    enum Cell
    {
        Body, Trim, Metal, Vent, Display, Accent, Glass, Bezel,
        // Then a lit lens per colour: white, then the hues; each an outer cell and a hot middle.
        LensFirst,
    }

    const int AtlasPx = 256, CellPx = 32, PerRow = AtlasPx / CellPx;
    static Vector2 Uv(int cell) => new((cell % PerRow + 0.5f) * CellPx / AtlasPx, (cell / PerRow + 0.5f) * CellPx / AtlasPx);
    static Vector2 Uv(Cell cell) => Uv((int)cell);
    static int Roughness(int gloss) => 255 - Math.Clamp(gloss, 0, 255);

    /// <summary>Colour, specular strength, gloss (0 matt, 255 glass), glow (0 to 1).</summary>
    static readonly (Color Colour, int Specular, int Gloss, float Glow)[] Fixed =
    [
        (Color.FromArgb(30, 31, 36), 110, 150, 0),     // Body: graphite, satin
        (Color.FromArgb(12, 12, 15), 70, 90, 0),       // Trim: black
        (Color.FromArgb(182, 185, 192), 250, 225, 0),  // Metal: polished steel (drawn as metal: specular B)
        (Color.FromArgb(4, 4, 5), 10, 0, 0),           // Vent: matt black
        (Color.FromArgb(40, 130, 255), 0, 0, 0.75f),   // Display: blue, lit
        (Color.FromArgb(255, 26, 178), 0, 0, 0.7f),    // Accent: Grid magenta LED
        (Color.FromArgb(10, 12, 16), 250, 245, 0),     // Glass: dark lens
        (Color.FromArgb(38, 39, 44), 170, 185, 0),     // Bezel
    ];

    /// <summary>A lit lens's colour: 0 white, then hue 0 (red), 30, 60 ... 330.</summary>
    public static Color LensColour(int index) => index == 0 ? Color.FromArgb(255, 255, 255) : FromHue((index - 1) * 360f / Hues);

    static int OuterCell(int lens) => (int)Cell.LensFirst + 2 * lens;
    static int HotCell(int lens) => OuterCell(lens) + 1;

    public static void Build(string outDir)
    {
        Directory.CreateDirectory(outDir);
        string[] materials = [Material("mh")];

        // base.mdl: clamp, omega bracket, base housing, display, vents, the pan bearing's collar.
        var b = new Mesh(0);
        Box(b, new(-0.045f, -0.03f, -0.065f), new(0.045f, 0f, 0.065f), Uv(Cell.Metal));           // clamp plate
        Tube(b, new(0, -0.03f, 0), new(0, -0.065f, 0), 0.014f, 12, Uv(Cell.Metal));              // its bolt
        Box(b, new(-0.17f, -0.08f, -0.04f), new(0.17f, -0.065f, 0.04f), Uv(Cell.Trim));           // omega bracket
        Box(b, new(-0.21f, YokeY + 0.02f, -0.155f), new(0.21f, -0.08f, 0.155f), Uv(Cell.Body));  // housing
        Box(b, new(-0.09f, -0.205f, 0.155f), new(0.03f, -0.145f, 0.158f), Uv(Cell.Display));      // display, front
        Box(b, new(0.06f, -0.18f, 0.155f), new(0.17f, -0.17f, 0.157f), Uv(Cell.Accent));          // LED strip, front
        foreach (var side in new[] { -1f, 1f })
            for (var k = 0; k < 4; k++)
            {
                var y = -0.11f - k * 0.035f;
                var x0 = side * 0.21f;
                Box(b, new(MathF.Min(x0, x0 + side * 0.004f), y - 0.012f, -0.11f), new(MathF.Max(x0, x0 + side * 0.004f), y, 0.11f), Uv(Cell.Vent));
            }
        Tube(b, new(0, YokeY + 0.02f, 0), new(0, YokeY, 0), 0.105f, 28, Uv(Cell.Trim), capB: true); // bearing collar
        Write(outDir, "base", materials, b);

        // yoke.mdl: turntable, crossbar, two arms with rounded ends, the tilt motors' covers.
        var y_ = new Mesh(0);
        Tube(y_, new(0, 0, 0), new(0, -0.03f, 0), 0.095f, 28, Uv(Cell.Metal), capB: true);
        Box(y_, new(-0.22f, -0.085f, -0.075f), new(0.22f, -0.03f, 0.075f), Uv(Cell.Body));
        foreach (var side in new[] { -1f, 1f })
        {
            float inner = side * 0.175f, outer = side * 0.22f;
            Box(y_, new(MathF.Min(inner, outer), TiltY, -0.075f), new(MathF.Max(inner, outer), -0.085f, 0.075f), Uv(Cell.Body));
            Tube(y_, new(inner, TiltY, 0), new(outer, TiltY, 0), 0.075f, 24, Uv(Cell.Body), capA: true, capB: true);
            Tube(y_, new(outer, TiltY, 0), new(outer + side * 0.012f, TiltY, 0), 0.05f, 20, Uv(Cell.Trim), capB: true);
            Box(y_, new(MathF.Min(outer, outer + side * 0.003f), -0.25f, -0.012f), new(MathF.Max(outer, outer + side * 0.003f), -0.12f, 0.012f), Uv(Cell.Accent));
        }
        Write(outDir, "yoke", materials, y_);

        // head.mdl: body along +z, rear cap, front bezel with the lens's recess, the trunnions.
        var h = new Mesh(0);
        Tube(h, new(0, 0, -0.17f), new(0, 0, 0.17f), 0.13f, 32, Uv(Cell.Body), capA: true);
        Tube(h, new(0, 0, -0.20f), new(0, 0, -0.17f), 0.10f, 28, Uv(Cell.Trim), capA: true);
        for (var k = 0; k < 3; k++)
            Tube(h, new(0, 0, -0.14f + k * 0.04f), new(0, 0, -0.125f + k * 0.04f), 0.1325f, 32, Uv(Cell.Vent));
        Tube(h, new(0, 0, 0.17f), new(0, 0, 0.21f), 0.145f, 36, Uv(Cell.Bezel));
        Ring(h, new(0, 0, 0.21f), Vector3.UnitZ, 0.145f, LensRadius, 36, Uv(Cell.Bezel));
        Tube(h, new(0, 0, LensZ), new(0, 0, 0.21f), LensRadius, 36, Uv(Cell.Trim), inward: true);
        Ring(h, new(0, 0, 0.17f), -Vector3.UnitZ, 0.145f, 0.13f, 36, Uv(Cell.Bezel));
        foreach (var side in new[] { -1f, 1f })
            Tube(h, new(side * 0.125f, 0, 0), new(side * 0.175f, 0, 0), 0.05f, 20, Uv(Cell.Metal));
        Write(outDir, "head", materials, h);

        // The lenses: dark glass, and lit in each colour (an outer ring and a hot middle, in one plane).
        var dark = new Mesh(0);
        Disc(dark, new(0, 0, LensZ), Vector3.UnitZ, LensRadius, 36, Uv(Cell.Glass));
        Write(outDir, "lens_dark", materials, dark);
        for (var lens = 0; lens <= Hues; lens++)
        {
            var lit = new Mesh(0);
            Ring(lit, new(0, 0, LensZ), Vector3.UnitZ, LensRadius, HotRadius, 36, Uv(OuterCell(lens)));
            Disc(lit, new(0, 0, LensZ), Vector3.UnitZ, HotRadius, 36, Uv(HotCell(lens)));
            Write(outDir, LensName(lens), materials, lit);
        }

        // The atlas.
        var d = new byte[AtlasPx * AtlasPx * 4];
        var s = new byte[AtlasPx * AtlasPx * 4];
        for (var i = 0; i < Fixed.Length; i++)
            Fill(d, s, i, Fixed[i], i == (int)Cell.Metal ? Metalness : 0);
        for (var lens = 0; lens <= Hues; lens++)
        {
            var c = LensColour(lens);
            Fill(d, s, OuterCell(lens), (c, 0, 0, 1f));
            Fill(d, s, HotCell(lens), (Mix(c, Color.White, 0.6f), 0, 0, 1f));
        }
        using (var diffuse = FromBytes(d))
            TexWriter.Save(outDir, "mh_d", diffuse, maxMips: 4);
        using (var specular = FromBytes(s))
            TexWriter.Save(outDir, "mh_s", specular, maxMips: 4);
        var flat = new byte[4 * 4 * 4];
        for (var i = 0; i < flat.Length; i += 4)
            (flat[i], flat[i + 1], flat[i + 2], flat[i + 3]) = (255, 128, 128, 255);
        using (var n = FromBytes(flat, 4))
            TexWriter.Save(outDir, "flat_n", n, maxMips: 1);
        Console.WriteLine("done: " + outDir);
    }

    public static string LensName(int lens) => lens == 0 ? "lens_white" : $"lens_h{lens - 1:00}";

    static void Write(string outDir, string name, string[] materials, Mesh mesh)
    {
        MdlWriter.Write(Path.Combine(outDir, name + ".mdl"), materials, [mesh]);
        ObjWriter.Write(Path.Combine(outDir, "build", name + ".obj"), [mesh]);
    }

    // ---- shapes

    /// <summary>An axis-aligned box, every face outward.</summary>
    static void Box(Mesh m, Vector3 lo, Vector3 hi, Vector2 uv)
    {
        void Face(Vector3 n, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            => m.Quad(m.Add(a, n, uv), m.Add(b, n, uv), m.Add(c, n, uv), m.Add(d, n, uv));
        Face(Vector3.UnitX, new(hi.X, lo.Y, lo.Z), new(hi.X, hi.Y, lo.Z), new(hi.X, hi.Y, hi.Z), new(hi.X, lo.Y, hi.Z));
        Face(-Vector3.UnitX, new(lo.X, lo.Y, lo.Z), new(lo.X, lo.Y, hi.Z), new(lo.X, hi.Y, hi.Z), new(lo.X, hi.Y, lo.Z));
        Face(Vector3.UnitY, new(lo.X, hi.Y, lo.Z), new(lo.X, hi.Y, hi.Z), new(hi.X, hi.Y, hi.Z), new(hi.X, hi.Y, lo.Z));
        Face(-Vector3.UnitY, new(lo.X, lo.Y, lo.Z), new(hi.X, lo.Y, lo.Z), new(hi.X, lo.Y, hi.Z), new(lo.X, lo.Y, hi.Z));
        Face(Vector3.UnitZ, new(lo.X, lo.Y, hi.Z), new(hi.X, lo.Y, hi.Z), new(hi.X, hi.Y, hi.Z), new(lo.X, hi.Y, hi.Z));
        Face(-Vector3.UnitZ, new(lo.X, lo.Y, lo.Z), new(lo.X, hi.Y, lo.Z), new(hi.X, hi.Y, lo.Z), new(hi.X, lo.Y, lo.Z));
    }

    /// <summary>Two unit vectors at right angles to an axis and to each other.</summary>
    static (Vector3 U, Vector3 V) Across(Vector3 axis)
    {
        var u = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
        return (u, Vector3.Cross(axis, u));
    }

    /// <summary>A round tube from a to b (its side facing out, or in towards its axis), with flat ends where asked.</summary>
    static void Tube(Mesh m, Vector3 a, Vector3 b, float radius, int sides, Vector2 uv, bool capA = false, bool capB = false, bool inward = false)
    {
        var axis = Vector3.Normalize(b - a);
        var (u, v) = Across(axis);
        for (var i = 0; i < sides; i++)
        {
            float t0 = MathF.Tau * i / sides, t1 = MathF.Tau * (i + 1) / sides;
            Vector3 r0 = u * MathF.Cos(t0) + v * MathF.Sin(t0), r1 = u * MathF.Cos(t1) + v * MathF.Sin(t1);
            Vector3 n0 = inward ? -r0 : r0, n1 = inward ? -r1 : r1;
            m.Quad(m.Add(a + r0 * radius, n0, uv), m.Add(a + r1 * radius, n1, uv), m.Add(b + r1 * radius, n1, uv), m.Add(b + r0 * radius, n0, uv));
        }
        if (capA)
            Disc(m, a, -axis, radius, sides, uv);
        if (capB)
            Disc(m, b, axis, radius, sides, uv);
    }

    /// <summary>A flat disc facing along normal.</summary>
    static void Disc(Mesh m, Vector3 centre, Vector3 normal, float radius, int sides, Vector2 uv)
    {
        var (u, v) = Across(normal);
        var middle = m.Add(centre, normal, uv);
        for (var i = 0; i < sides; i++)
        {
            float t0 = MathF.Tau * i / sides, t1 = MathF.Tau * (i + 1) / sides;
            m.Tri(middle, m.Add(centre + (u * MathF.Cos(t0) + v * MathF.Sin(t0)) * radius, normal, uv),
                m.Add(centre + (u * MathF.Cos(t1) + v * MathF.Sin(t1)) * radius, normal, uv));
        }
    }

    /// <summary>A flat ring between two radii, facing along normal.</summary>
    static void Ring(Mesh m, Vector3 centre, Vector3 normal, float outer, float inner, int sides, Vector2 uv)
    {
        var (u, v) = Across(normal);
        for (var i = 0; i < sides; i++)
        {
            float t0 = MathF.Tau * i / sides, t1 = MathF.Tau * (i + 1) / sides;
            Vector3 r0 = u * MathF.Cos(t0) + v * MathF.Sin(t0), r1 = u * MathF.Cos(t1) + v * MathF.Sin(t1);
            m.Quad(m.Add(centre + r0 * outer, normal, uv), m.Add(centre + r1 * outer, normal, uv),
                m.Add(centre + r1 * inner, normal, uv), m.Add(centre + r0 * inner, normal, uv));
        }
    }

    // ---- paint

    // bg.shpk's specular B is metalness (vanilla brass and gold furniture: 230-250; rugs and wood: 0). Only the brushed
    // steel is bare metal; the body and trim are painted.
    const int Metalness = 245;

    static void Fill(byte[] d, byte[] s, int cell, (Color Colour, int Specular, int Gloss, float Glow) look, int metal = 0)
    {
        int x0 = cell % PerRow * CellPx, y0 = cell / PerRow * CellPx;
        for (var y = y0; y < y0 + CellPx; y++)
            for (var x = x0; x < x0 + CellPx; x++)
            {
                var i = (y * AtlasPx + x) * 4;
                (d[i], d[i + 1], d[i + 2], d[i + 3]) = (look.Colour.B, look.Colour.G, look.Colour.R, 255);
                (s[i], s[i + 1], s[i + 2], s[i + 3]) = ((byte)metal, (byte)Roughness(look.Gloss), (byte)look.Specular, (byte)(look.Glow * 255));
            }
    }

    /// <summary>A bitmap holding these B, G, R, A bytes exactly (square unless width says otherwise).</summary>
    static Bitmap FromBytes(byte[] bgra, int width = AtlasPx)
    {
        var height = bgra.Length / 4 / width;
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < height; y++)
            System.Runtime.InteropServices.Marshal.Copy(bgra, y * width * 4, data.Scan0 + y * data.Stride, width * 4);
        bmp.UnlockBits(data);
        return bmp;
    }

    static Color FromHue(float hue)
    {
        float h = hue / 60f, x = 1f - MathF.Abs(h % 2f - 1f);
        var (r, g, b) = (int)h switch
        {
            0 => (1f, x, 0f),
            1 => (x, 1f, 0f),
            2 => (0f, 1f, x),
            3 => (0f, x, 1f),
            4 => (x, 0f, 1f),
            _ => (1f, 0f, x),
        };
        return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
    }

    static Color Mix(Color a, Color b, float t)
        => Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}
