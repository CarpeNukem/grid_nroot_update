// The entrance's scanner (the owner, 2026-12-12: "while you stand on the entrance, laser scanner from wall scanning you"):
// one slim unit for the wall, stood twice, either side of the door. The laser light it throws is made by tools/Scanner;
// the deck stands and aims both (EntranceScanner.cs).
//
// Frame, in metres: the origin on the wall, in the unit's middle; x along the wall, y up, z out into the room. The laser
// leaves at (0, 0, Aperture).
//
// Laid out flat, its back on the floor (Shapes builds outlines upwards), then stood up against the wall.
// Specular textures: R = specular strength, G = ROUGHNESS, B = METALNESS, A = glow; written byte by byte, never drawn
// with GDI+.
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;

public static class ScannerModel
{
    // Must match the deck's EntranceScanner.cs (Folder, Prefix and Aperture). Bump the prefix with every change, here and
    // there, or the game keeps showing the files it already loaded.
    public const string Folder = "bgcommon/hou/indoor/general/1388";
    public const string Prefix = "grid_scan1_";
    public const float Aperture = 0.092f;

    const float HalfWide = 0.075f, HalfTall = 0.26f, Deep = 0.078f, Plate = 0.014f, Corner = 0.022f, Bevel = 0.010f;

    // The picture: a row of flat colours, a cell each.
    const int Cell = 32, Cells = 6, High = 32;
    static Vector2 Uv(int cell) => new((cell + 0.5f) / Cells, 0.5f);
    static readonly Vector2 Metal = Uv(0), Glass = Uv(1), Matte = Uv(2), Ring = Uv(3), Line = Uv(4), Eye = Uv(5);

    public static void Build(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var m = new Mesh(0);

        // The wall plate, and the housing on it with a bevel round its face.
        Shapes.Prism(m, Rounded(HalfWide + 0.012f, HalfTall + 0.012f, Corner + 0.008f, 0f), 0f, Plate, Matte);
        var body = Rounded(HalfWide, HalfTall, Corner, 0f);
        var face = Rounded(HalfWide, HalfTall, Corner, Bevel);
        Shapes.Wall(m, body, Plate, Deep - Bevel, Metal);
        Bevelled(m, body, face, Deep - Bevel, Deep, Metal);
        Shapes.Cap(m, face, Deep, Metal);

        // The window the laser looks out of, a lens in its middle.
        Shapes.Prism(m, Rounded(0.046f, 0.105f, 0.014f, 0f), Deep, Deep + 0.003f, Glass);
        var outer = Shapes.Circle(0.034f, 28);
        var inner = Shapes.Circle(0.026f, 28);
        Shapes.Wall(m, outer, Deep + 0.003f, Aperture - 0.002f, Ring);
        Shapes.Annulus(m, outer, inner, Aperture - 0.002f, Ring);
        Shapes.Wall(m, inner, Deep + 0.004f, Aperture - 0.002f, Matte, inward: true);
        Shapes.Cap(m, inner, Deep + 0.004f, Glass);
        Shapes.Prism(m, Shapes.Circle(0.013f, 20), Deep + 0.004f, Deep + 0.008f, Eye);

        // A lit line down each side of the window, and slots for the heat above and below it.
        foreach (var side in new[] { -1f, 1f })
        {
            Plank(m, side * 0.0565f, 0f, 0.0022f, 0.19f, Deep + 0.0015f, Line);
            for (var i = 0; i < 4; i++)
                Plank(m, 0f, side * (0.150f + (i * 0.020f)), 0.034f, 0.004f, Deep + 0.0008f, Matte);
        }

        Stand(m);
        MdlWriter.Write(Path.Combine(outDir, "unit.mdl"), [$"{Folder}/material/{Prefix}unit.mtrl"], [m]);
        ObjWriter.Write(Path.Combine(outDir, "build", "unit.obj"), [m]);
        Paint(outDir);
        Console.WriteLine($"done: {outDir}, {m.I.Count / 3} triangles");
    }

    /// <summary>A thin flat piece on the face: its middle, half sizes, and how far out it stands.</summary>
    static void Plank(Mesh m, float x, float z, float halfX, float halfZ, float top, Vector2 uv)
        => Shapes.Prism(m, [new(x + halfX, z - halfZ), new(x + halfX, z + halfZ), new(x - halfX, z + halfZ), new(x - halfX, z - halfZ)], Deep, top, uv);

    static List<Vector2> Rounded(float halfX, float halfZ, float corner, float inset, int steps = 6)
    {
        var points = new List<Vector2>();
        foreach (var (cx, cz, from) in new[] { (1f, 1f, 0f), (-1f, 1f, 0.25f), (-1f, -1f, 0.5f), (1f, -1f, 0.75f) })
        {
            for (var i = 0; i <= steps; i++)
            {
                var turn = MathF.Tau * (from + (0.25f * i / steps));
                points.Add(new((cx * (halfX - corner)) + ((corner - inset) * MathF.Cos(turn)), (cz * (halfZ - corner)) + ((corner - inset) * MathF.Sin(turn))));
            }
        }
        return points;
    }

    static void Bevelled(Mesh m, List<Vector2> low, List<Vector2> high, float y0, float y1, Vector2 uv)
    {
        for (var i = 0; i < low.Count; i++)
        {
            var j = (i + 1) % low.Count;
            var along = low[j] - low[i];
            var outward = new Vector2(along.Y, -along.X);
            if (Vector2.Dot(outward, low[i] + low[j]) < 0)
                outward = -outward;
            outward = Vector2.Normalize(outward);
            var n = new Vector3(outward.X, 1f, outward.Y);
            m.Quad(m.Add(new(low[i].X, y0, low[i].Y), n, uv), m.Add(new(low[j].X, y0, low[j].Y), n, uv),
                m.Add(new(high[j].X, y1, high[j].Y), n, uv), m.Add(new(high[i].X, y1, high[i].Y), n, uv));
        }
    }

    /// <summary>A quarter turn round x: what pointed up points out into the room.</summary>
    static void Stand(Mesh m)
    {
        foreach (var v in m.V)
        {
            (v[1], v[2]) = (-v[2], v[1]);
            (v[5], v[6]) = (-v[6], v[5]);
            (v[8], v[9]) = (1f - v[9], v[8]);
        }
    }

    static void Paint(string outDir)
    {
        // sRGB colour; specular strength, roughness, metalness, glow.
        (byte R, byte G, byte B, byte Spec, byte Rough, byte Metal, byte Glow)[] cells =
        [
            (46, 48, 53, 235, 92, 235, 0), (7, 7, 9, 255, 24, 0, 0), (15, 15, 17, 90, 200, 0, 0),
            (150, 150, 154, 245, 62, 255, 0), (255, 26, 30, 0, 255, 0, 110), (255, 40, 40, 0, 255, 0, 255),
        ];
        const int wide = Cell * Cells;
        byte[] d = new byte[wide * High * 4], n = new byte[d.Length], s = new byte[d.Length];
        for (var i = 0; i < d.Length; i += 4)
        {
            var c = cells[i / 4 % wide / Cell];
            (d[i], d[i + 1], d[i + 2], d[i + 3]) = (c.B, c.G, c.R, (byte)255);
            (n[i], n[i + 1], n[i + 2], n[i + 3]) = (255, 128, 128, 255);
            (s[i], s[i + 1], s[i + 2], s[i + 3]) = (c.Metal, c.Rough, c.Spec, c.Glow);
        }
        Save(outDir, "unit_d", wide, High, d);
        Save(outDir, "unit_n", wide, High, n);
        Save(outDir, "unit_s", wide, High, s);
    }

    static void Save(string outDir, string name, int w, int h, byte[] bgra)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < h; y++)
            System.Runtime.InteropServices.Marshal.Copy(bgra, y * w * 4, data.Scan0 + (y * data.Stride), w * 4);
        bmp.UnlockBits(data);
        TexWriter.Save(outDir, name, bmp, maxMips: 4);
    }
}
