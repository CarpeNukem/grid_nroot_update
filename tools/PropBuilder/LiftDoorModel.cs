// The club's lift doors (the owner, 2026-12-12: doors that open when someone walks up, "only for ones that go UP from
// bottom and DOWN from rooftop"; then "all elevator doors to look like that but keep only those two openable").
// The venue pack draws all four. The ground floor's way up and the club's way down are open there, a 34 cm steel leaf
// parked at each side (the VFX project's grid_club.py: GROUND_DOORS, DEPART); the moving doors stand in front of and
// behind those parked leaves. The two arrivals are shut, one flat sheet of steel each (GROUND_DOORS, ARRIVAL); the
// shut doors stand round that sheet. So the pack stays as it is.
//
// Each door is two leaves, and each leaf two sections, as wide lifts have them: the wall between the two bays is only
// half a metre thick, too thin to swallow a whole leaf. Section a is the one at the jamb, in front; section b leads, and
// its rubber edge meets the other leaf's in the middle.
//
// Frame, in metres: z towards the middle of the opening, 0 at the section's leading edge (so the section lies at z
// -Width..0); y up from its foot, which stands under the floor; x through its thickness, 0 in the middle. Both faces are
// alike, so one model serves both leaves: the deck turns it half round for the far one.
//
//   up_a, up_b       the ground floor's way up
//   down_a, down_b   the club's way down, with the pack's cyan line over the doors
//   arrive_ground    the ground floor's arrival: the whole shut door in one, both leaves, as nothing in it moves. Its
//   arrive_club      frame: z 0 in the middle of the opening, x 0 at the pack's sheet. And the club's arrival
//
// The steel is the pack's own door steel in colour, roughness and grain (steel_elevator_doors: sRGB 122 118 116, metal,
// roughness 59, brushed along the floor), painted here, so the moving doors match the fixed ones beside them.
// Specular textures: R = specular strength, G = ROUGHNESS, B = METALNESS, A = glow; written byte by byte, never drawn
// with GDI+.
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;

public static class LiftDoorModel
{
    // Must match the deck's LiftDoors.cs (Folder and Prefix). Bump the prefix with every change, here and there, or the
    // game keeps showing the files it already loaded.
    public const string Folder = "bgcommon/hou/indoor/general/1388";
    public const string Prefix = "grid_lift2_";
    static string Material(string name) => $"{Folder}/material/{Prefix}{name}.mtrl";

    // Must match the deck's LiftDoorway.cs (Up and Down): a section's width and height, and the line's foot over the
    // section's own (none on the ground floor, whose header carries the owner's pink neon).
    const float UpWidth = 0.6025f, UpHeight = 3.02f;
    const float DownWidth = 0.66425f, DownHeight = 3.415f, LineFrom = 3.29f, LineTo = 3.32f;

    // The shut doors. Must match the deck's LiftDoorway.cs (ShutDoorway): half of each opening. The front sections stand
    // before the pack's sheet and reach through it, so it shows from neither side; the leading ones hide it in their
    // thickness. The club's leave the floor display before its middle (x 0.01..0.04) standing proud of them.
    const float GroundHalf = 1.085f, ClubHalf = 1.251f, InJamb = 0.02f;

    /// <summary>A section's thickness, its edges' chamfer, and the rubber on a leading edge.</summary>
    public const float Thick = 0.026f;
    const float Chamfer = 0.003f, Rubber = 0.008f, LineOut = 0.001f;

    // The steel picture covers more than the largest section, so no uv ever leaves it.
    const float SteelWide = 0.70f, SteelTall = 3.5f;
    const int SteelW = 128, SteelH = 1024;

    const int TrimPx = 64;
    static readonly Vector2 RubberUv = new(0.25f, 0.5f), LineUv = new(0.75f, 0.5f);

    public static void Build(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Section(outDir, "up_a", UpWidth, UpHeight, leads: false, line: false);
        Section(outDir, "up_b", UpWidth, UpHeight, leads: true, line: false);
        Section(outDir, "down_a", DownWidth, DownHeight, leads: false, line: true);
        Section(outDir, "down_b", DownWidth, DownHeight, leads: true, line: true);
        Shut(outDir, "arrive_ground", GroundHalf, UpHeight, line: false, front: (-0.006f, 0.042f), lead: (-0.020f, 0.008f));
        Shut(outDir, "arrive_club", ClubHalf, DownHeight, line: true, front: (-0.006f, 0.055f), lead: (-0.015f, 0.015f));
        Steel(outDir);
        Trim(outDir);
        Console.WriteLine("done: " + outDir);
    }

    static void Section(string outDir, string name, float width, float height, bool leads, bool line)
    {
        Mesh steel = new(0), trim = new(1);
        Section(steel, trim, 0f, 1f, width, (-Thick / 2, Thick / 2), height, leads, line);
        Write(outDir, name, steel, trim);
    }

    /// <summary>A whole door that never opens: both leaves' sections where the moving doors have theirs when shut.</summary>
    static void Shut(string outDir, string name, float half, float height, bool line, (float Back, float Face) front, (float Back, float Face) lead)
    {
        Mesh steel = new(0), trim = new(1);
        var width = (half / 2) + 0.025f;
        foreach (var towards in new[] { 1f, -1f })
        {
            Section(steel, trim, towards * (width - InJamb - half), towards, width, front, height, leads: false, line);
            Section(steel, trim, 0f, towards, width, lead, height, leads: true, line);
        }
        Write(outDir, name, steel, trim);
    }

    /// <summary>A section whose leading edge is at z = edge, reaching from its jamb towards +z or -z.</summary>
    static void Section(Mesh steel, Mesh trim, float edge, float towards, float width, (float Back, float Face) x, float height, bool leads, bool line)
    {
        (float, float) Span(float from, float to) => towards > 0 ? (edge - from, edge - to) : (edge + to, edge + from);
        var rubber = leads ? Rubber : 0f;
        Slab(steel, Span(width, rubber), x, height, Chamfer, (z, y) => new Vector2((edge - z) * towards / SteelWide, 1f - (y / SteelTall)));
        // Set in a little, so the rubber reads as a dark seam between the steel.
        if (leads)
            Slab(trim, Span(rubber, 0f), (x.Back + 0.003f, x.Face - 0.003f), height, 0.002f, (_, _) => RubberUv);
        if (!line)
            return;
        var (z0, z1) = Span(width, rubber);
        foreach (var (at, side) in new[] { (x.Face + LineOut, 1f), (x.Back - LineOut, -1f) })
            trim.Quad(
                trim.Add(new(at, LineFrom, z0), new(side, 0, 0), LineUv), trim.Add(new(at, LineFrom, z1), new(side, 0, 0), LineUv),
                trim.Add(new(at, LineTo, z1), new(side, 0, 0), LineUv), trim.Add(new(at, LineTo, z0), new(side, 0, 0), LineUv));
    }

    static void Write(string outDir, string name, Mesh steel, Mesh trim)
    {
        // One material list for all, so each model is made the same way; an empty mesh is left out.
        Mesh[] meshes = trim.I.Count > 0 ? [steel, trim] : [steel];
        MdlWriter.Write(Path.Combine(outDir, name + ".mdl"), [Material("steel"), Material("trim")], meshes);
        ObjWriter.Write(Path.Combine(outDir, "build", name + ".obj"), meshes);
    }

    /// <summary>An upright slab from z0 to z1, its four upright edges chamfered, closed at the top and the foot.</summary>
    static void Slab(Mesh m, (float From, float To) z, (float Back, float Face) x, float height, float chamfer, Func<float, float, Vector2> uv)
    {
        var (z0, z1) = z;
        Vector2[] plan =
        [
            new(x.Face, z0 + chamfer), new(x.Face, z1 - chamfer), new(x.Face - chamfer, z1), new(x.Back + chamfer, z1),
            new(x.Back, z1 - chamfer), new(x.Back, z0 + chamfer), new(x.Back + chamfer, z0), new(x.Face - chamfer, z0),
        ];
        var middle = new Vector2((x.Back + x.Face) / 2, (z0 + z1) / 2);
        for (var i = 0; i < plan.Length; i++)
        {
            Vector2 a = plan[i], b = plan[(i + 1) % plan.Length];
            var along = Vector2.Normalize(b - a);
            var n = new Vector3(along.Y, 0, -along.X);
            var mid = ((a + b) / 2) - middle;
            if ((n.X * mid.X) + (n.Z * mid.Y) < 0)
                n = -n;
            m.Quad(
                m.Add(new(a.X, 0, a.Y), n, uv(a.Y, 0)), m.Add(new(b.X, 0, b.Y), n, uv(b.Y, 0)),
                m.Add(new(b.X, height, b.Y), n, uv(b.Y, height)), m.Add(new(a.X, height, a.Y), n, uv(a.Y, height)));
        }
        foreach (var (y, n) in new[] { (height, Vector3.UnitY), (0f, -Vector3.UnitY) })
        {
            var corners = plan.Select(p => m.Add(new(p.X, y, p.Y), n, uv(p.Y, y))).ToArray();
            for (var i = 1; i + 1 < corners.Length; i++)
                m.Tri(corners[0], corners[i], corners[i + 1]);
        }
    }

    /// <summary>Brushed steel: a grain along the floor, each line of it its own shade, polish and tilt, fading in and out along the door.</summary>
    static void Steel(string outDir)
    {
        var random = new Random(20261212);
        var d = new byte[SteelW * SteelH * 4];
        var n = new byte[SteelW * SteelH * 4];
        var s = new byte[SteelW * SteelH * 4];
        for (var y = 0; y < SteelH; y++)
        {
            float shade = Spread(random), polish = Spread(random), tilt = Spread(random);
            float phase = random.NextSingle() * MathF.Tau, waves = 0.5f + (random.NextSingle() * 1.5f);
            // Now and then a deeper line, as the brush leaves them.
            var deep = random.NextSingle() < 0.03f ? 1.8f : 1f;
            for (var x = 0; x < SteelW; x++)
            {
                var fade = deep * (0.65f + (0.35f * MathF.Sin(phase + (x * waves * MathF.Tau / SteelW))));
                var i = ((y * SteelW) + x) * 4;
                var tone = shade * fade * 7f;
                (d[i], d[i + 1], d[i + 2], d[i + 3]) = (Byte(116 + tone), Byte(118 + tone), Byte(122 + tone), 255);
                (n[i], n[i + 1], n[i + 2], n[i + 3]) = (255, Byte(128 + (tilt * fade * 5f)), 128, 255);
                (s[i], s[i + 1], s[i + 2], s[i + 3]) = (245, Byte(59 + (polish * fade * 11f)), 255, 0);
            }
        }
        Save(outDir, "steel_d", SteelW, SteelH, d);
        Save(outDir, "steel_n", SteelW, SteelH, n);
        Save(outDir, "steel_s", SteelW, SteelH, s);
    }

    /// <summary>Left half: black rubber. Right half: the pack's cyan line (linear 0, 0.8, 1), glowing all over.</summary>
    static void Trim(string outDir)
    {
        var d = new byte[TrimPx * TrimPx * 4];
        var s = new byte[TrimPx * TrimPx * 4];
        var n = new byte[TrimPx * TrimPx * 4];
        for (var i = 0; i < d.Length; i += 4)
        {
            var lit = i / 4 % TrimPx >= TrimPx / 2;
            (d[i], d[i + 1], d[i + 2], d[i + 3]) = lit ? ((byte)255, (byte)228, (byte)0, (byte)255) : ((byte)10, (byte)10, (byte)10, (byte)255);
            (s[i], s[i + 1], s[i + 2], s[i + 3]) = lit ? ((byte)0, (byte)255, (byte)0, (byte)255) : ((byte)0, (byte)230, (byte)20, (byte)0);
            (n[i], n[i + 1], n[i + 2], n[i + 3]) = (255, 128, 128, 255);
        }
        Save(outDir, "trim_d", TrimPx, TrimPx, d);
        Save(outDir, "trim_s", TrimPx, TrimPx, s);
        Save(outDir, "flat_n", TrimPx, TrimPx, n);
    }

    /// <summary>A number from -1 to 1, mostly near 0.</summary>
    static float Spread(Random random) => random.NextSingle() + random.NextSingle() - 1f;

    static byte Byte(float v) => (byte)Math.Clamp((int)MathF.Round(v), 0, 255);

    static void Save(string outDir, string name, int w, int h, byte[] bgra)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < h; y++)
            System.Runtime.InteropServices.Marshal.Copy(bgra, y * w * 4, data.Scan0 + (y * data.Stride), w * 4);
        bmp.UnlockBits(data);
        TexWriter.Save(outDir, name, bmp, maxMips: 5);
    }
}
