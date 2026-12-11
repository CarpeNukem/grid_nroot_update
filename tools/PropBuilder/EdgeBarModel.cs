// The stage edge's spectrum bars (the owner, 2026-12-10: "can we add a sound visualizer on that edge of a stage?", then
// "bars are behind characterscrolls"). The band is a characterscroll with the see-through flag, which the game draws
// after every effect, over them; these bars are solid models, which write depth first, so the band stays behind them.
// The deck stands 16 a side along the band (Stage/StageEdge.cs) and sizes each every frame: x scale its width, y its
// height.
//
// Frame: a bar's own. Origin at the middle of its foot, on the band's lower cyan line, 0.03 out from the band; x along
// the band, y up, z out towards the crowd. 1 yalm wide and 1 tall at scale 1, Depth deep (never scaled).
//
//   edge_bar_00 .. edge_bar_15   a bar per band: bass (00, Grid magenta, by the logo) through violet to the highs (15,
//                                cyan, at the band's far ends). Its front is a coloured edge each side of a brighter core,
//                                as the truss's LED strips
//   edge_cap_00 .. edge_cap_15   its peak cap: the same box, the colour lightened
//
// One material, edge: an atlas of solid cells (edge_d, edge_s; the normal is the moving head's flat_n, built with it).
// Specular: R = specular strength, G = ROUGHNESS, B = METALNESS, A = glow (glow = g_EmissiveColor x diffuse^2 x A);
// written byte by byte, never drawn with GDI+.
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;

public static class EdgeBarModel
{
    // Must match the deck's Stage/StageRig.Edge.cs (the folder is the moving head's, StageRig.Folder): the models name
    // their material by these paths. Bump the prefix with every change, here and there, or the game keeps the old files.
    public const string Prefix = "grid_edge1_";
    static string Material(string name) => $"{MovingHeadModel.Folder}/material/{Prefix}{name}.mtrl";

    /// <summary>Bars a side (the deck's StageRig.EdgeBarsPerSide).</summary>
    public const int Bars = 16;

    const float Depth = 0.012f, Core = 0.4f;

    // ---- the atlas: 256 x 256, 8 x 8 cells of 32 px, each a solid colour: a bar's edge, its core, its cap.
    const int AtlasPx = 256, CellPx = 32, PerRow = AtlasPx / CellPx;
    static Vector2 Uv(int cell) => new((cell % PerRow + 0.5f) * CellPx / AtlasPx, (cell / PerRow + 0.5f) * CellPx / AtlasPx);
    static int EdgeCell(int bar) => 3 * bar;
    static int CoreCell(int bar) => 3 * bar + 1;
    static int CapCell(int bar) => 3 * bar + 2;

    // The deck's StageVisualiser.Colours: cyan, Grid magenta, violet.
    static readonly Vector3 Cyan = new(0f, 0.9f, 1f), Magenta = new(1f, 0.1f, 0.75f), Violet = new(0.55f, 0.2f, 1f);

    /// <summary>A bar's colour: magenta by the logo, violet in the middle, cyan at the ends.</summary>
    public static Color BarColour(int bar)
    {
        var t = bar / (float)(Bars - 1);
        var c = t < 0.5f ? Vector3.Lerp(Magenta, Violet, t * 2f) : Vector3.Lerp(Violet, Cyan, (t - 0.5f) * 2f);
        return Color.FromArgb((int)MathF.Round(c.X * 255), (int)MathF.Round(c.Y * 255), (int)MathF.Round(c.Z * 255));
    }

    public static void Build(string outDir)
    {
        Directory.CreateDirectory(outDir);
        string[] materials = [Material("edge")];

        for (var bar = 0; bar < Bars; bar++)
        {
            var m = new Mesh(0);
            Bar(m, Uv(EdgeCell(bar)), Uv(CoreCell(bar)));
            Write(outDir, $"edge_bar_{bar:00}", materials, m);

            var cap = new Mesh(0);
            Bar(cap, Uv(CapCell(bar)), Uv(CapCell(bar)));
            Write(outDir, $"edge_cap_{bar:00}", materials, cap);
        }

        var d = new byte[AtlasPx * AtlasPx * 4];
        var s = new byte[AtlasPx * AtlasPx * 4];
        for (var bar = 0; bar < Bars; bar++)
        {
            var c = BarColour(bar);
            Fill(d, s, EdgeCell(bar), c, 1f);
            Fill(d, s, CoreCell(bar), Mix(c, Color.White, 0.6f), 1f);
            Fill(d, s, CapCell(bar), Mix(c, Color.White, 0.45f), 1f);
        }
        using (var diffuse = FromBytes(d))
            TexWriter.Save(outDir, "edge_d", diffuse, maxMips: 4);
        using (var specular = FromBytes(s))
            TexWriter.Save(outDir, "edge_s", specular, maxMips: 4);
        Console.WriteLine("done: " + outDir);
    }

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

    static void Write(string outDir, string name, string[] materials, Mesh mesh)
    {
        MdlWriter.Write(Path.Combine(outDir, name + ".mdl"), materials, [mesh]);
        ObjWriter.Write(Path.Combine(outDir, "build", name + ".obj"), [mesh]);
    }

    static void Fill(byte[] d, byte[] s, int cell, Color colour, float glow)
    {
        int x0 = cell % PerRow * CellPx, y0 = cell / PerRow * CellPx;
        for (var y = y0; y < y0 + CellPx; y++)
            for (var x = x0; x < x0 + CellPx; x++)
            {
                var i = (y * AtlasPx + x) * 4;
                (d[i], d[i + 1], d[i + 2], d[i + 3]) = (colour.B, colour.G, colour.R, 255);
                // Matt, not metal, lit: specular 0, roughness 255, metalness 0, glow.
                (s[i], s[i + 1], s[i + 2], s[i + 3]) = (0, 255, 0, (byte)(glow * 255));
            }
    }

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

    static Color Mix(Color a, Color b, float t)
        => Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}
