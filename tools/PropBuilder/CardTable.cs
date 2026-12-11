// The Grid's card table, for the Everkeep Dining Table (item 51258, HousingFurniture 198354, model 1600).
//
// The table's collision (fun_b0_m1600.pcb) is a plain box: x ±0.919, z ±0.656, from the floor to 0.748. Its own model
// fills the same box and its top is at 0.747. This table is built to that footprint, with the felt at the old top's
// height, so players bump into what they see and anything set on the table still sits on it. The rail stands a few
// centimetres proud of the felt, above the collision: nothing walks on it.
//
// Frame: the furnishing's own. x along the long side, z across, y up, origin on the floor at its centre. The deck
// stands table.mdl at the furnishing with its rotation. The logo on the felt reads from the +z side.
//
// One model, two materials, both copies of a vanilla bg.shpk furniture material made by the deck at runtime:
//   felt  felt_d, flat_n, felt_s   midnight felt, a cyan border, six card spots and the Grid logo in the middle: the
//                                  VFX project's neon logo without its glow cloud (VFX/build/grid_logo/
//                                  grid_logo_neon_noglow.png, copied to art/), passed as the command's <logo>
//
// Looks: grid_ct1_ had grid.png, the old logo (seen in game 2026-12-08, working); grid_ct2_ the neon logo (seen in
// game); grid_ct3_ a rounded, polished black-chrome rail and a polished edge, which the owner asked to be reflective;
// grid_ct4_ the same with G written as roughness and the kit's specular atlas written byte by byte, so that rail and edge
// really shine (in grid_ct3_ they had no shine at all: see PaintKit).
//   kit   kit_d,  flat_n, kit_s    an atlas of solid cells: foot, column, lacquer, leather rail, cyan and magenta neon
// Specular textures: R = specular strength, G = ROUGHNESS (0 shines like glass, 255 is felt), A = glow mask (glow =
// g_EmissiveColor x diffuse^2 x A). The cells below say how glossy a surface is; Roughness() turns that into G as it is
// written. The game's own Billiard Table shows the way round: its balls are G 20, its felt G 255.
//
// Look by look: change anything here and bump Prefix, here and in the deck's CardTables.cs, or the game keeps showing
// the files it already loaded under the old names.
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Numerics;

public static class CardTable
{
    // Must match the deck's CardTables spec (Folder and Prefix): the model names its materials by these paths.
    public const string Folder = "bgcommon/hou/indoor/general/1600";
    public const string Prefix = "grid_ct4_";
    static string Material(string name) => $"{Folder}/material/{Prefix}{name}.mtrl";

    /// <summary>A specular map's G, from how glossy the surface is (0 matte, 255 mirror): bg.shpk reads G as roughness.</summary>
    static int Roughness(int gloss) => 255 - Math.Clamp(gloss, 0, 255);

    // The furnishing's collision box, a hair inside it, and the corner rounding of the top.
    const float HalfX = 0.917f, HalfZ = 0.654f, Corner = 0.17f;

    // Heights (yalms), floor up.
    const float FootTop = 0.035f, FootNeonBottom = 0.012f, FootNeonTop = 0.024f;
    const float ColumnTop = 0.63f;
    const float ApronInset = 0.075f, ApronNeonTop = 0.645f;
    const float SlabBottom = 0.70f, RailNeonBottom = 0.738f, RailNeonTop = 0.748f;
    const float FeltY = 0.748f, RailTop = 0.782f, RailWidth = 0.095f;

    // The foot and the column, in the middle under the top.
    const float FootHalfX = 0.42f, FootHalfZ = 0.27f, FootCorner = 0.09f;
    const float ColumnHalfX = 0.2f, ColumnHalfZ = 0.11f, ColumnCorner = 0.05f;

    // The felt texture covers the whole top's rectangle.
    const float FeltHalfX = HalfX, FeltHalfZ = HalfZ;

    // ---- the kit atlas: 256 x 256, 4 x 4 cells of 64 px, each a solid colour.
    enum Cell { Foot, Column, Lacquer, Rail, Cyan, Magenta, Chrome }
    static readonly (Color Colour, int Specular, int Gloss, float Glow)[] Cells =
    [
        (Color.FromArgb(9, 10, 14), 60, 120, 0),        // foot: near black
        (Color.FromArgb(34, 38, 48), 180, 160, 0),      // column and apron: dark gunmetal
        (Color.FromArgb(12, 15, 24), 240, 225, 0),      // lacquer: midnight, polished
        (Color.FromArgb(30, 34, 44), 250, 238, 0),      // rail: polished black chrome, to catch the room's lights
        (Color.FromArgb(34, 224, 240), 0, 0, 0.6f),     // cyan neon
        (Color.FromArgb(242, 41, 140), 0, 0, 0.7f),     // magenta neon
        (Color.FromArgb(200, 206, 218), 245, 200, 0),   // chrome
    ];
    const int AtlasPx = 256, CellPx = 64;
    static Vector2 Uv(Cell cell) => new(((int)cell % 4 + 0.5f) * CellPx / AtlasPx, ((int)cell / 4 + 0.5f) * CellPx / AtlasPx);

    static readonly Color FeltColour = Color.FromArgb(14, 22, 42);
    static readonly Color CyanInk = Color.FromArgb(34, 224, 240);

    static List<Vector2> Top(float inset) => RoundedRect(HalfX, HalfZ, Corner, inset);

    public static void Build(string outDir, string logoPng)
    {
        Directory.CreateDirectory(outDir);

        // table.mdl: material 0 = felt, 1 = kit.
        var felt = new Mesh(0);
        Shapes.Cap(felt, Top(RailWidth), FeltY, p => new Vector2((p.X + FeltHalfX) / (2 * FeltHalfX), (p.Y + FeltHalfZ) / (2 * FeltHalfZ)));

        var kit = new Mesh(1);
        var foot = RoundedRect(FootHalfX, FootHalfZ, FootCorner, 0);
        Shapes.Prism(kit, foot, 0, FootTop, Uv(Cell.Foot));
        Shapes.Wall(kit, RoundedRect(FootHalfX, FootHalfZ, FootCorner, -0.003f), FootNeonBottom, FootNeonTop, Uv(Cell.Cyan));   // a neon band round the foot
        Shapes.Wall(kit, RoundedRect(ColumnHalfX, ColumnHalfZ, ColumnCorner, 0), FootTop, ColumnTop, Uv(Cell.Column));

        var apron = Top(ApronInset);
        Shapes.Cap(kit, apron, ColumnTop, Uv(Cell.Column), up: false);                                          // the apron's underside
        Shapes.Wall(kit, apron, ColumnTop, SlabBottom, Uv(Cell.Column));
        Shapes.Wall(kit, Top(ApronInset - 0.003f), ColumnTop + 0.004f, ApronNeonTop, Uv(Cell.Magenta));        // a neon band round the apron's foot
        Shapes.Annulus(kit, Top(0), apron, SlabBottom, Uv(Cell.Lacquer), up: false);                            // the top's underside
        Shapes.Wall(kit, Top(0), SlabBottom, RailNeonBottom, Uv(Cell.Lacquer));                                  // the top's edge
        Shapes.Wall(kit, Top(-0.002f), RailNeonBottom, RailNeonTop, Uv(Cell.Cyan));                             // neon line under the rail
        Rail(kit, Uv(Cell.Rail));

        MdlWriter.Write(Path.Combine(outDir, "table.mdl"), [Material("felt"), Material("kit")], [felt, kit]);
        ObjWriter.Write(Path.Combine(outDir, "build", "table.obj"), [felt, kit]);

        // Textures.
        using var logo = new Bitmap(logoPng);
        using (var d = PaintFelt(1024, 1024, logo, mask: false))
            TexWriter.Save(outDir, "felt_d", d);
        using (var mask = PaintFelt(512, 512, logo, mask: true))
        // Felt: hardly any shine, and that spread right out (gloss 0, roughness 255), as the game's own felt has it.
        using (var s = SpecularFromMask(mask, 28, 0, 0.28f))
            TexWriter.Save(outDir, "felt_s", s);
        var (kitD, kitS) = PaintKit();
        using (kitD)
            TexWriter.Save(outDir, "kit_d", kitD, maxMips: 4);
        using (kitS)
            TexWriter.Save(outDir, "kit_s", kitS, maxMips: 4);
        using (var n = Solid(4, 4, Color.FromArgb(255, 128, 128, 255)))
            TexWriter.Save(outDir, "flat_n", n, maxMips: 1);
        Console.WriteLine("done: " + outDir);
    }

    /// <summary>
    /// The rail round the felt: a rounded bumper, half an ellipse in section, swept along the top's outline from the
    /// felt's edge (inset RailWidth, at felt height) over its crown (RailTop) down to the top's edge (inset 0, where the
    /// neon line runs under it). Curved rather than flat, so a polished rail catches the room's lights in a line
    /// along it, the way a real one does; flat, it reflected one dull sheet.
    /// </summary>
    static void Rail(Mesh m, Vector2 uv, int profileSteps = 12)
    {
        float halfWidth = RailWidth / 2, rise = RailTop - RailNeonTop;
        var frame = TopFrame();
        var first = m.V.Count;
        foreach (var (centre, outward) in frame)
            for (var j = 0; j <= profileSteps; j++)
            {
                // θ = 0 at the felt's edge, π at the top's edge.
                var theta = MathF.PI * j / profileSteps;
                var inset = halfWidth + MathF.Cos(theta) * halfWidth;
                var p = centre + outward * (Corner - inset);
                var across = -MathF.Cos(theta) / halfWidth;
                var normal = new Vector3(outward.X * across, MathF.Sin(theta) / rise, outward.Y * across);
                m.Add(new Vector3(p.X, RailNeonTop + MathF.Sin(theta) * rise, p.Y), normal, uv);
            }

        var ring = profileSteps + 1;
        for (var i = 0; i < frame.Count; i++)
        {
            int a = first + i * ring, b = first + (i + 1) % frame.Count * ring;
            for (var j = 0; j < profileSteps; j++)
                m.Quad(a + j, b + j, b + j + 1, a + j + 1);
        }
    }

    /// <summary>
    /// The top's outline as RoundedRect makes it, point for point, each as its corner's centre and the way out from
    /// it: the point at any inset is centre + outward × (Corner − inset), and outward is also its normal.
    /// </summary>
    static List<(Vector2 Centre, Vector2 Outward)> TopFrame(int steps = 8)
    {
        var centres = new[] { new Vector2(HalfX - Corner, -(HalfZ - Corner)), new Vector2(HalfX - Corner, HalfZ - Corner), new Vector2(-(HalfX - Corner), HalfZ - Corner), new Vector2(-(HalfX - Corner), -(HalfZ - Corner)) };
        var frame = new List<(Vector2, Vector2)>();
        for (var c = 0; c < 4; c++)
            for (var i = 0; i <= steps; i++)
            {
                var a = -MathF.PI / 2 + (c + (float)i / steps) * MathF.PI / 2;
                frame.Add((centres[c], new Vector2(MathF.Cos(a), MathF.Sin(a))));
            }
        return frame;
    }

    /// <summary>
    /// A rounded rectangle on the floor (x along, z across), moved in by inset. Every inset gives the same number of
    /// points in the same order, so two of them can be joined (Annulus). Convex.
    /// </summary>
    static List<Vector2> RoundedRect(float halfX, float halfZ, float corner, float inset, int steps = 8)
    {
        float hx = halfX - inset, hz = halfZ - inset, r = MathF.Max(0.01f, corner - inset);
        var centres = new[] { new Vector2(hx - r, -(hz - r)), new Vector2(hx - r, hz - r), new Vector2(-(hx - r), hz - r), new Vector2(-(hx - r), -(hz - r)) };
        var points = new List<Vector2>();
        for (var c = 0; c < 4; c++)
            for (var i = 0; i <= steps; i++)
            {
                var a = -MathF.PI / 2 + (c + (float)i / steps) * MathF.PI / 2;
                points.Add(centres[c] + new Vector2(r * MathF.Cos(a), r * MathF.Sin(a)));
            }
        return points;
    }

    // ---- paint

    static (Bitmap Diffuse, Bitmap Specular) PaintKit()
    {
        var d = new Bitmap(AtlasPx, AtlasPx, PixelFormat.Format32bppArgb);
        using var gd = Graphics.FromImage(d);
        gd.Clear(Color.Black);
        // The specular atlas is written byte by byte, not drawn: GDI+ draws through premultiplied colour, so a cell that
        // doesn't glow (alpha 0) came out R 0, G 0, with no shine at all. That is how grid_ct3_'s rail stayed matte.
        var px = new byte[AtlasPx * AtlasPx * 4];
        for (var i = 0; i < Cells.Length; i++)
        {
            var (colour, specular, gloss, glow) = Cells[i];
            var rect = new Rectangle(i % 4 * CellPx, i / 4 * CellPx, CellPx, CellPx);
            using var bd = new SolidBrush(colour);
            gd.FillRectangle(bd, rect);
            FillSpecular(px, AtlasPx, rect, specular, Roughness(gloss), glow);
        }
        var s = new Bitmap(AtlasPx, AtlasPx, PixelFormat.Format32bppArgb);
        Write(s, px);
        return (d, s);
    }

    /// <summary>One cell of a specular atlas, straight into its bytes (B, G, R, A): R strength, G roughness, A glow.</summary>
    static void FillSpecular(byte[] bgra, int width, Rectangle cell, int specular, int roughness, float glow)
    {
        for (var y = cell.Top; y < cell.Bottom; y++)
            for (var x = cell.Left; x < cell.Right; x++)
            {
                var i = (y * width + x) * 4;
                (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]) = (0, (byte)roughness, (byte)specular, (byte)(glow * 255));
            }
    }

    /// <summary>
    /// The felt: midnight cloth, a cyan border just inside the rail, six card spots and the Grid logo in the middle.
    /// With mask, the glow mask instead: the print in grey (0.16 of full glow once scaled) and the logo by its brightness.
    /// The image's left is the table's -x end and its top the far side (-z), so the logo reads from the +z side.
    /// </summary>
    static Bitmap PaintFelt(int w, int h, Bitmap logo, bool mask)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.Clear(mask ? Color.Black : FeltColour);
            if (!mask)
            {
                // A faint weave, so the cloth isn't a flat colour up close.
                var random = new Random(11);
                for (var i = 0; i < w * h / 10; i++)
                {
                    using var speck = new SolidBrush(Color.FromArgb(random.Next(5, 14), random.Next(2) == 0 ? Color.Black : Color.FromArgb(120, 150, 210)));
                    g.FillRectangle(speck, random.Next(w), random.Next(h), 1, 1);
                }
            }

            // Draw in yalms: x -HalfX..HalfX, z -HalfZ..HalfZ.
            g.ScaleTransform(w / (2 * FeltHalfX), h / (2 * FeltHalfZ));
            g.TranslateTransform(FeltHalfX, FeltHalfZ);
            var ink = mask ? Color.FromArgb(146, 146, 146) : CyanInk;

            // The border, just inside the rail.
            using (var border = new Pen(ink, 0.008f))
            {
                var outline = Top(RailWidth + 0.035f).Select(p => new PointF(p.X, p.Y)).ToArray();
                g.DrawPolygon(border, outline);
            }

            // Six card spots, a pair of cards wide, one in front of each seat: two along each long side, one at each end.
            using (var spot = new Pen(Color.FromArgb(mask ? 255 : 150, ink), 0.006f))
            {
                foreach (var (x, z, turn) in new[] { (-0.36f, 0.43f, 0f), (0.36f, 0.43f, 0f), (-0.36f, -0.43f, 180f), (0.36f, -0.43f, 180f), (-0.64f, 0f, 90f), (0.64f, 0f, -90f) })
                {
                    var state = g.Save();
                    g.TranslateTransform(x, z);
                    g.RotateTransform(turn);
                    using var path = RoundedBox(-0.1f, -0.065f, 0.2f, 0.13f, 0.02f);
                    g.DrawPath(spot, path);
                    g.Restore(state);
                }
            }

            // The logo, upright as seen from the +z side. The neon logo's file has a wider margin than the old one's,
            // so it's drawn larger to stand the same size on the felt; it still clears the card spots.
            const float LogoSize = 0.64f;
            g.DrawImage(logo, new RectangleF(-LogoSize / 2, -LogoSize / 2, LogoSize, LogoSize));
        }

        if (mask)
            ToLuminance(bmp);
        return bmp;
    }

    static GraphicsPath RoundedBox(float x, float y, float w, float h, float r)
    {
        var path = new GraphicsPath();
        path.AddArc(x, y, 2 * r, 2 * r, 180, 90);
        path.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
        path.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90);
        path.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Every pixel to its brightness, in grey: what glows, and how much, from what's drawn.</summary>
    static void ToLuminance(Bitmap bmp)
    {
        var px = TexWriter.Bgra(bmp);
        for (var i = 0; i < px.Length; i += 4)
        {
            var y = (byte)Math.Clamp((int)(0.0722f * px[i] + 0.7152f * px[i + 1] + 0.2126f * px[i + 2]), 0, 255);
            px[i] = px[i + 1] = px[i + 2] = y;
            px[i + 3] = 255;
        }
        Write(bmp, px);
    }

    /// <summary>A specular texture: R and G fixed, A = the mask's brightness times the glow level.</summary>
    static Bitmap SpecularFromMask(Bitmap mask, int specular, int gloss, float glow)
    {
        var src = TexWriter.Bgra(mask);
        var dst = new byte[src.Length];
        for (var i = 0; i < src.Length; i += 4)
        {
            dst[i] = 0;                                         // B
            dst[i + 1] = (byte)Roughness(gloss);                // G: roughness
            dst[i + 2] = (byte)specular;                        // R
            dst[i + 3] = (byte)(src[i + 2] * glow);             // A: the mask's red channel, scaled
        }
        var bmp = new Bitmap(mask.Width, mask.Height, PixelFormat.Format32bppArgb);
        Write(bmp, dst);
        return bmp;
    }

    static void Write(Bitmap bmp, byte[] bgra)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < bmp.Height; y++)
            System.Runtime.InteropServices.Marshal.Copy(bgra, y * bmp.Width * 4, data.Scan0 + y * data.Stride, bmp.Width * 4);
        bmp.UnlockBits(data);
    }

    static Bitmap Solid(int w, int h, Color colour)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CompositingMode = CompositingMode.SourceCopy;
        using var brush = new SolidBrush(colour);
        g.FillRectangle(brush, 0, 0, w, h);
        return bmp;
    }
}
