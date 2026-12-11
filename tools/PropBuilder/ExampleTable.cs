// The demo prop: a game table for the Sharlayan Desk (item 38597), with a wheel that the plugin turns.
//
// The desk's collision, measured in game: 4.00 x 1.92 yalms, top at 0.80; the long sides run straight out to
// x = ±1.52 at z = ±0.96 and the ends are close to half-ellipses 0.48 deep. The table is built to that outline and
// height so players bump into what they see (the model itself has no collision: the desk keeps its own).
//
// Frame: the desk's own. x along the desk, z towards its front (where players stand), y up, origin on the floor at
// the desk's centre. The plugin places table.mdl at the desk with the desk's rotation, so this frame follows it.
//
//   table.mdl    plinth, cabinet, lacquer top, padded rail, printed felt, two neon strips, the wheel's chrome rim
//   spinner.mdl  the wheel (origin on its axis, at felt height): the plugin turns it every frame
//
// Materials: three, each a copy of a vanilla bg.shpk furniture material with its textures swapped (the plugin makes
// them at runtime): felt (felt_d, flat_n, felt_s), kit (kit_d, kit_n, kit_s: an atlas of solid cells), spinner
// (spinner_d, flat_n, spinner_s). Specular textures: R = specular strength, G = gloss, A = glow mask
// (glow = g_EmissiveColor x diffuse^2 x A).
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Numerics;

public static class ExampleTable
{
    // Must match the plugin's PropSpec (Folder and Prefix): the models name their materials by these paths.
    public const string Folder = "bgcommon/hou/indoor/general/1189";
    public const string Prefix = "demo_t1_";
    static string Material(string name) => $"{Folder}/material/{Prefix}{name}.mtrl";

    // The desk's outline and the table's heights (yalms).
    const float HalfStraight = 1.52f, HalfDepth = 0.96f, EndDepth = 0.48f;
    const float PlinthTop = 0.08f, CabinetTop = 0.66f, TopSlab = 0.765f, FeltY = 0.767f, RailTop = 0.80f, RailWidth = 0.14f;
    // The wheel, as the plugin's Pose places it: its axis at x = WheelX, its face at felt height.
    public const float WheelX = -1.25f, WheelRadius = 0.30f;
    // The felt texture covers this rectangle of the desk.
    const float FeltHalfX = 2.0f, FeltHalfZ = 0.96f;

    // ---- the kit atlas: 256 x 256, 4 x 4 cells of 64 px, each a solid colour.
    enum Cell { Plinth, Cabinet, Lacquer, Rail, Pink, Cyan, Chrome, Hub }
    static readonly (Color Colour, int Specular, int Gloss, float Glow)[] Cells =
    [
        (Color.FromArgb(10, 9, 13), 60, 120, 0),
        (Color.FromArgb(42, 45, 53), 180, 160, 0),
        (Color.FromArgb(24, 21, 30), 200, 170, 0),
        (Color.FromArgb(26, 20, 32), 120, 140, 0),
        (Color.FromArgb(242, 41, 140), 0, 0, 0.8f),
        (Color.FromArgb(34, 224, 240), 0, 0, 0.6f),
        (Color.FromArgb(218, 221, 229), 245, 200, 0),
        (Color.FromArgb(28, 24, 36), 200, 170, 0),
    ];
    const int AtlasPx = 256, CellPx = 64;
    static Vector2 Uv(Cell cell) => new(((int)cell % 4 + 0.5f) * CellPx / AtlasPx, ((int)cell / 4 + 0.5f) * CellPx / AtlasPx);

    static List<Vector2> Outline(float inset) => Shapes.Stadium(HalfStraight, HalfDepth, EndDepth, inset);

    public static void Build(string outDir)
    {
        Directory.CreateDirectory(outDir);

        // table.mdl: material 0 = felt, 1 = kit.
        var felt = new Mesh(0);
        Shapes.Cap(felt, Outline(RailWidth), FeltY, p => new Vector2((p.X + FeltHalfX) / (2 * FeltHalfX), (p.Y + FeltHalfZ) / (2 * FeltHalfZ)));
        var kit = new Mesh(1);
        Shapes.Wall(kit, Outline(0.22f), 0, PlinthTop, Uv(Cell.Plinth));
        Shapes.Wall(kit, Outline(0.21f), 0.065f, 0.085f, Uv(Cell.Cyan));          // neon at the foot
        Shapes.Wall(kit, Outline(0.15f), PlinthTop, CabinetTop, Uv(Cell.Cabinet));
        Shapes.Wall(kit, Outline(0.03f), CabinetTop - 0.025f, CabinetTop, Uv(Cell.Pink)); // neon under the top
        Shapes.Cap(kit, Outline(0.03f), CabinetTop - 0.025f, Uv(Cell.Pink), up: false);
        Shapes.Wall(kit, Outline(0), CabinetTop, TopSlab, Uv(Cell.Lacquer));
        Shapes.Cap(kit, Outline(0), CabinetTop, Uv(Cell.Lacquer), up: false);
        Shapes.Wall(kit, Outline(0), TopSlab, RailTop, Uv(Cell.Rail));             // the rail: outside, top, inside
        Shapes.Annulus(kit, Outline(0), Outline(RailWidth), RailTop, Uv(Cell.Rail));
        Shapes.Wall(kit, Outline(RailWidth), FeltY - 0.001f, RailTop, Uv(Cell.Rail), inward: true);
        Shapes.Torus(kit, new Vector3(WheelX, FeltY + 0.012f, 0), WheelRadius + 0.02f, 0.014f, 64, 10, Uv(Cell.Chrome));
        MdlWriter.Write(Path.Combine(outDir, "table.mdl"), [Material("felt"), Material("kit")], [felt, kit]);
        ObjWriter.Write(Path.Combine(outDir, "build", "table.obj"), [felt, kit]);

        // spinner.mdl: material 0 = spinner, 1 = kit. Origin on the axis at felt height, so turning it about y spins it.
        var face = new Mesh(0);
        Shapes.Cap(face, Shapes.Circle(WheelRadius, 76), 0.022f, p => new Vector2(0.5f + p.X / (2 * WheelRadius), 0.5f + p.Y / (2 * WheelRadius)));
        var body = new Mesh(1);
        Shapes.Wall(body, Shapes.Circle(WheelRadius, 76), 0.002f, 0.022f, Uv(Cell.Hub));
        Shapes.Cylinder(body, new Vector3(0, 0.022f, 0), 0.012f, 0.05f, 16, Uv(Cell.Chrome));
        Shapes.Sphere(body, new Vector3(0, 0.075f, 0), 0.02f, 16, 10, Uv(Cell.Chrome));
        MdlWriter.Write(Path.Combine(outDir, "spinner.mdl"), [Material("spinner"), Material("kit")], [face, body]);
        ObjWriter.Write(Path.Combine(outDir, "build", "spinner.obj"), [face, body]);

        // Textures.
        using (var d = PaintFelt(1024, 512, mask: false))
            TexWriter.Save(outDir, "felt_d", d);
        using (var mask = PaintFelt(1024, 512, mask: true))
        using (var s = SpecularFromMask(mask, 28, 110, 0.16f))
            TexWriter.Save(outDir, "felt_s", s);
        var (kitD, kitS) = PaintKit();
        using (kitD)
            TexWriter.Save(outDir, "kit_d", kitD, maxMips: 4);
        using (kitS)
            TexWriter.Save(outDir, "kit_s", kitS, maxMips: 4);
        using (var n = Solid(4, 4, Color.FromArgb(255, 128, 128, 255)))
        {
            TexWriter.Save(outDir, "kit_n", n, maxMips: 1);
            TexWriter.Save(outDir, "flat_n", n, maxMips: 1);
        }
        using (var d = PaintWheel(512))
            TexWriter.Save(outDir, "spinner_d", d);
        using (var s = Solid(4, 4, Color.FromArgb(0, 120, 150, 0)))
            TexWriter.Save(outDir, "spinner_s", s, maxMips: 1);
        Console.WriteLine("done: " + outDir);
    }

    // ---- paint

    static (Bitmap Diffuse, Bitmap Specular) PaintKit()
    {
        var d = new Bitmap(AtlasPx, AtlasPx, PixelFormat.Format32bppArgb);
        var s = new Bitmap(AtlasPx, AtlasPx, PixelFormat.Format32bppArgb);
        using var gd = Graphics.FromImage(d);
        using var gs = Graphics.FromImage(s);
        gd.Clear(Color.Black);
        gs.Clear(Color.FromArgb(0, 0, 0, 0));
        gs.CompositingMode = CompositingMode.SourceCopy;
        for (var i = 0; i < Cells.Length; i++)
        {
            var (colour, specular, gloss, glow) = Cells[i];
            var rect = new Rectangle(i % 4 * CellPx, i / 4 * CellPx, CellPx, CellPx);
            using var bd = new SolidBrush(colour);
            using var bs = new SolidBrush(Color.FromArgb((int)(glow * 255), specular, gloss, 0));
            gd.FillRectangle(bd, rect);
            gs.FillRectangle(bs, rect);
        }
        return (d, s);
    }

    /// <summary>
    /// The felt: plum cloth, a 3 x 12 grid of numbered boxes, a pink edge, a title. With mask, the same print in white
    /// on black (it becomes the glow mask). The image's left is the desk's -x end, its top the far side (-z).
    /// </summary>
    static Bitmap PaintFelt(int w, int h, bool mask)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.Clear(mask ? Color.Black : Color.FromArgb(86, 34, 98));
        if (!mask)
        {
            var random = new Random(7);
            for (var i = 0; i < w * h / 6; i++)
            {
                var a = random.Next(6, 18);
                using var speck = new SolidBrush(Color.FromArgb(a, random.Next(2) == 0 ? Color.Black : Color.White));
                g.FillRectangle(speck, random.Next(w), random.Next(h), 1, 1);
            }
        }
        // Draw in yalms: x -2..2, z -0.96..0.96.
        g.ScaleTransform(w / (2 * FeltHalfX), h / (2 * FeltHalfZ));
        g.TranslateTransform(FeltHalfX, FeltHalfZ);
        var white = mask ? Color.White : Color.FromArgb(232, 246, 255);
        var pink = mask ? Color.White : Color.FromArgb(242, 41, 140);
        using var line = new Pen(white, 0.008f);
        using var edge = new Pen(pink, 0.012f);

        // The grid: 12 columns from x = -0.75 to 1.65, 3 rows from z = -0.42 to 0.18.
        const float X0 = -0.75f, Cw = 0.2f, Z0 = -0.42f, Ch = 0.2f;
        using var font = new Font(FontFamily.GenericSansSerif, 0.07f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(white);
        var centred = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        for (var col = 0; col < 12; col++)
            for (var row = 0; row < 3; row++)
            {
                var number = col * 3 + (3 - row);
                var rect = new RectangleF(X0 + col * Cw, Z0 + row * Ch, Cw, Ch);
                if (!mask)
                {
                    using var fill = new SolidBrush(number % 2 == 1 ? Color.FromArgb(200, 23, 79) : Color.FromArgb(12, 10, 15));
                    g.FillEllipse(fill, rect.X + 0.05f, rect.Y + 0.05f, Cw - 0.1f, Ch - 0.1f);
                }
                g.DrawRectangle(line, rect.X, rect.Y, rect.Width, rect.Height);
                g.DrawString(number.ToString(), font, ink, rect, centred);
            }

        // The pink edge, just inside the rail.
        var outline = Outline(RailWidth + 0.03f).Select(p => new PointF(p.X, p.Y)).ToArray();
        g.DrawPolygon(edge, outline);

        // A title near the players' side, readable from the front.
        using var title = new Font(FontFamily.GenericSansSerif, 0.16f, FontStyle.Bold, GraphicsUnit.Pixel);
        g.DrawString("YOUR VENUE", title, ink, new RectangleF(-0.75f, 0.30f, 2.4f, 0.3f), centred);
        return bmp;
    }

    /// <summary>The wheel's face: 38 pockets (two green, the rest red and black) around a dark hub, pale dividers.</summary>
    static Bitmap PaintWheel(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(28, 24, 36));
        var c = size / 2f;
        const int Pockets = 38;
        for (var i = 0; i < Pockets; i++)
        {
            var colour = i is 0 or 19 ? Color.FromArgb(11, 124, 133) : i % 2 == 1 ? Color.FromArgb(200, 23, 79) : Color.FromArgb(18, 16, 22);
            using var brush = new SolidBrush(colour);
            g.FillPie(brush, 4, 4, size - 8, size - 8, i * 360f / Pockets, 360f / Pockets);
        }
        using var divider = new Pen(Color.FromArgb(218, 221, 229), size / 256f);
        for (var i = 0; i < Pockets; i++)
        {
            var a = i * MathF.Tau / Pockets;
            g.DrawLine(divider, c + MathF.Cos(a) * c * 0.55f, c + MathF.Sin(a) * c * 0.55f, c + MathF.Cos(a) * (c - 4), c + MathF.Sin(a) * (c - 4));
        }
        using var hub = new SolidBrush(Color.FromArgb(28, 24, 36));
        g.FillEllipse(hub, c * 0.45f, c * 0.45f, c * 1.1f, c * 1.1f);
        g.DrawEllipse(divider, c * 0.45f, c * 0.45f, c * 1.1f, c * 1.1f);
        return bmp;
    }

    /// <summary>A specular texture: R and G fixed, A = the mask's brightness times the glow level.</summary>
    static Bitmap SpecularFromMask(Bitmap mask, int specular, int gloss, float glow)
    {
        var src = TexWriter.Bgra(mask);
        var dst = new byte[src.Length];
        for (var i = 0; i < src.Length; i += 4)
        {
            dst[i] = 0;                                         // B
            dst[i + 1] = (byte)gloss;                           // G
            dst[i + 2] = (byte)specular;                        // R
            dst[i + 3] = (byte)(src[i + 2] * glow);             // A: the mask's red channel, scaled
        }
        var bmp = new Bitmap(mask.Width, mask.Height, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < bmp.Height; y++)
            System.Runtime.InteropServices.Marshal.Copy(dst, y * bmp.Width * 4, data.Scan0 + y * data.Stride, bmp.Width * 4);
        bmp.UnlockBits(data);
        return bmp;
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
