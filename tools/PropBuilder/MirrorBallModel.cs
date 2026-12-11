// The dance floor's mirror ball (the owner, 2026-12-10, picked the big visuals: "mirror ball"). The deck hangs it over
// the main floor and spins it about +Y; the VFX project's rays, floor spots and wall spots turn with it
// (Stage/StageRig.Moments.cs). A solid model, like the stage edge's bars.
//
// Frame: the ball's own. Origin at its centre, y up. mball: the ball (Radius) faceted into mirror tiles, and its cable
// straight up CableLength from the top (it turns with the ball, which a thin round cable doesn't show). The floor is
// open to the sky in the gala setup, so the cable runs up out of sight (to about y 50 over the ball at 26.9) rather
// than showing a cut end (the VFX project's check, 2026-12-10).
//
// One material, mball: a small atlas (mball_d, mball_s; the normal is the moving head's flat_n). Each facet maps a
// whole tile cell, a silver mirror edged in dark grout, so the grout lines fall on the facets' edges.
// Specular: R = specular strength, G = ROUGHNESS, B = METALNESS, A = glow; written byte by byte, never drawn with GDI+.
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;

public static class MirrorBallModel
{
    // Must match the deck's Stage/StageRig.Moments.cs. Bump with every change, here and there.
    public const string Prefix = "grid_mball1_";
    static string Material(string name) => $"{MovingHeadModel.Folder}/material/{Prefix}{name}.mtrl";

    public const float Radius = 0.35f, CableLength = 23f;
    const int Rings = 14, Segments = 28, CableSides = 6;
    const float CableRadius = 0.008f;

    // ---- the atlas: 64 x 64, 2 x 2 cells of 32 px: a mirror tile, the cable.
    const int AtlasPx = 64, CellPx = 32, PerRow = AtlasPx / CellPx, Grout = 3;
    const int TileCell = 0, CableCell = 1;
    static Vector2 Corner(int cell, float u, float v)
        => new((cell % PerRow + u) * CellPx / AtlasPx, (cell / PerRow + v) * CellPx / AtlasPx);

    public static void Build(string outDir)
    {
        Directory.CreateDirectory(outDir);
        string[] materials = [Material("mball")];
        var m = new Mesh(0);
        Ball(m);
        Cable(m);
        MdlWriter.Write(Path.Combine(outDir, "mball.mdl"), materials, [m]);
        ObjWriter.Write(Path.Combine(outDir, "build", "mball.obj"), [m]);

        var d = new byte[AtlasPx * AtlasPx * 4];
        var s = new byte[AtlasPx * AtlasPx * 4];
        for (var y = 0; y < AtlasPx; y++)
            for (var x = 0; x < AtlasPx; x++)
            {
                var i = (y * AtlasPx + x) * 4;
                var cell = y / CellPx * PerRow + x / CellPx;
                int cx = x % CellPx, cy = y % CellPx;
                if (cell == TileCell && cx >= Grout && cy >= Grout && cx < CellPx - Grout && cy < CellPx - Grout)
                {
                    // Mirror: bright silver, glossy, metal.
                    (d[i], d[i + 1], d[i + 2], d[i + 3]) = (222, 214, 208, 255);
                    (s[i], s[i + 1], s[i + 2], s[i + 3]) = (255, 18, 255, 0);
                }
                else
                {
                    // Grout and cable: near black, rough, not metal.
                    (d[i], d[i + 1], d[i + 2], d[i + 3]) = (34, 30, 30, 255);
                    (s[i], s[i + 1], s[i + 2], s[i + 3]) = (0, 255, 0, 0);
                }
            }
        using (var diffuse = FromBytes(d))
            TexWriter.Save(outDir, "mball_d", diffuse, maxMips: 4);
        using (var specular = FromBytes(s))
            TexWriter.Save(outDir, "mball_s", specular, maxMips: 4);
        Console.WriteLine("done: " + outDir);
    }

    /// <summary>The ball: flat facets (a normal each), every one a whole mirror tile.</summary>
    static void Ball(Mesh m)
    {
        Vector3 At(int ring, int seg)
        {
            var lat = MathF.PI * ring / Rings - MathF.PI / 2;
            var lon = MathF.Tau * seg / Segments;
            return Radius * new Vector3(MathF.Cos(lat) * MathF.Cos(lon), MathF.Sin(lat), MathF.Cos(lat) * MathF.Sin(lon));
        }

        for (var ring = 0; ring < Rings; ring++)
            for (var seg = 0; seg < Segments; seg++)
            {
                Vector3 a = At(ring, seg), b = At(ring, seg + 1), c = At(ring + 1, seg + 1), d = At(ring + 1, seg);
                var n = Vector3.Normalize(a + b + c + d);
                if (ring == 0)
                {
                    // The bottom pole: a and b meet there.
                    m.Tri(m.Add(a, n, Corner(TileCell, 0.5f, 1f)), m.Add(c, n, Corner(TileCell, 1f, 0f)), m.Add(d, n, Corner(TileCell, 0f, 0f)));
                    continue;
                }
                if (ring == Rings - 1)
                {
                    // The top pole: c and d meet there.
                    m.Tri(m.Add(a, n, Corner(TileCell, 0f, 1f)), m.Add(b, n, Corner(TileCell, 1f, 1f)), m.Add(c, n, Corner(TileCell, 0.5f, 0f)));
                    continue;
                }
                m.Quad(m.Add(a, n, Corner(TileCell, 0f, 1f)), m.Add(b, n, Corner(TileCell, 1f, 1f)),
                       m.Add(c, n, Corner(TileCell, 1f, 0f)), m.Add(d, n, Corner(TileCell, 0f, 0f)));
            }
    }

    static void Cable(Mesh m)
        => Shapes.Cylinder(m, new Vector3(0f, Radius * 0.98f, 0f), CableRadius, CableLength, CableSides, Corner(CableCell, 0.5f, 0.5f), top: true);

    /// <summary>A bitmap holding these B, G, R, A bytes exactly.</summary>
    static Bitmap FromBytes(byte[] bgra)
    {
        var bmp = new Bitmap(AtlasPx, AtlasPx, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, AtlasPx, AtlasPx), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < AtlasPx; y++)
            System.Runtime.InteropServices.Marshal.Copy(bgra, y * AtlasPx * 4, data.Scan0 + y * data.Stride, AtlasPx * 4);
        bmp.UnlockBits(data);
        return bmp;
    }
}
