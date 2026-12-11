// The Grid's pool table, for the Billiard Table (item 44896, HousingFurniture 198164, model 1426), in the pool
// window's four looks (its CLOTH button), with the balls and cues that play on it. Built from the arcade's PoolArt:
// the same colours, cushions, pockets, sights, neon and logo, made solid.
//
// The furnishing's collision (fun_b0_m1426.pcb) is a box x ±1.95, z ±1.04, 1.04 high; its own cloth is at 0.99.
// This table fills the same box: the rail's outside at ±1.95 x ±1.04 and its top at 1.05, the cloth at 0.99. The
// window's bed, 2.54 x 1.27 in its units, is 3.64 x 1.82 yalms here (Scale), which leaves cushions and rail at
// nearly the window's own width.
//
// Frame: the furnishing's own. x along, z across, y up, origin on the floor at the centre. The window's table x runs
// along x (its head rail at -x) and its y along z (its top rail at -z): a player standing at +z sees the table as the
// window draws it, and reads the logo upright.
//
// Models (origin as said), every material a copy of a vanilla bg.shpk furniture material made by the deck at runtime:
//   table_grid, table_midnight, table_club, table_cyberspace   the table in one look each (origin on the floor):
//       top_<look>  top_<look>_d, flat_n, top_<look>_s   the whole top seen from above, painted as the window
//                   draws it: cloth, cushion tops, rails with their sights, the pockets, the logo, the neon
//       kit         kit_d, flat_n, kit_s                 an atlas of solid cells, a row per look: rail sides, body,
//                   foot, cushion noses and jaws, the two neons, the pockets' insides
//   ball00..ball15  8-ball and 9-ball's balls, pyr00..pyr15 free pyramid's (origin at the centre; markings as the
//                   window paints them, see Ball): balls  balls_d, flat_n, balls_s
//   cue_cyan, cue_magenta   a cue, tip at the origin, lying along -x: cue  cue_d, flat_n, cue_s
// Specular textures: R = specular strength, G = ROUGHNESS (0 shines like glass, 255 is felt), A = glow mask (glow =
// g_EmissiveColor x diffuse^2 x A). The tables below say how glossy a surface is; Roughness() turns that into G as it
// is written. The game's own Billiard Table (fun_b0_m1426_0a/0b_s) shows the way round: its balls are R 255, G 20,
// its felt R 255, G 255, its polished wood G 101, its iron G 162.
//
// Looks: grid_pt1_ the first; grid_pt2_ with G written as roughness, so the balls and polished rails shine; grid_pt3_
// with the kit's specular atlas written byte by byte, so its rail sides and apron have any shine at all; grid_pt4_ with a
// border round each ball's cell, so no line runs down the balls' seam.
// Change anything and bump Prefix, here and in the deck's PoolTables.cs, or the game keeps the files it loaded.
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Numerics;

public static class PoolTableModel
{
    // Must match the deck's PoolTables (Folder, Prefix and the sizes below): the models name their materials by these paths.
    public const string Folder = "bgcommon/hou/indoor/general/1426";
    public const string Prefix = "grid_pt4_";
    static string Material(string name) => $"{Folder}/material/{Prefix}{name}.mtrl";

    /// <summary>A specular map's G, from how glossy the surface is (0 matte, 255 mirror): bg.shpk reads G as roughness.</summary>
    static int Roughness(int gloss) => 255 - Math.Clamp(gloss, 0, 255);

    // Felt, the cloth and the cushions: hardly any shine, and that spread right out, as the game's own felt has it.
    const int FeltSpecular = 28, FeltGloss = 0;

    // The balls: as the game's own Billiard Table has its balls.
    const int BallSpecular = 240, BallGloss = 235;

    // ---- sizes. The window's table, in its units (metres on a nine-foot table).
    const float W = 2.54f, H = 1.27f;
    const float Scale = 3.64f / W;
    const float BedX = W / 2 * Scale, BedZ = H / 2 * Scale;                  // 1.82 x 0.91
    const float Cushion = 0.036f * Scale;                                    // PoolArt.CushionDepth
    const float InnerX = BedX + Cushion, InnerZ = BedZ + Cushion;            // the cushions' backs, where the rail starts
    const float OuterX = 1.95f, OuterZ = 1.04f, OuterCorner = 0.06f;         // the collision box
    const float ClothY = 0.99f, CushionTop = 1.042f, RailTop = 1.05f, Chamfer = 0.008f;
    const float RailBottom = 0.95f, ApronInset = 0.05f, ApronBottom = 0.80f, FootTop = 0.06f;
    const float BallR = 0.028575f * Scale, PyramidBallR = 0.034f * (W / 3.56f) * Scale;
    const float CueLength = 1.55f, CueTipR = 0.0065f, CueButtR = 0.015f;

    // The window's pixels: 400 of them across the bed's 2.54.
    const float Px = W / 400f * Scale;

    /// <summary>A point in the window's table units, in this frame's (x, z).</summary>
    static Vector2 L(float x, float y) => new((x - W / 2) * Scale, (y - H / 2) * Scale);

    // The pockets: the window's holes (PoolArt.NineFootHoles), the side ones set 1.2 cm further in, so the rail
    // still runs behind them.
    static readonly (Vector2 Centre, float Radius)[] Holes =
    [
        (L(-0.018f, -0.018f), 0.061f * Scale), (L(W / 2, -0.020f), 0.0558f * Scale), (L(W + 0.018f, -0.018f), 0.061f * Scale),
        (L(-0.018f, H + 0.018f), 0.061f * Scale), (L(W / 2, H + 0.020f), 0.0558f * Scale), (L(W + 0.018f, H + 0.018f), 0.061f * Scale),
    ];

    // ---- the looks, as PoolArt.Skins has them.
    sealed record Look(string Name, string File, Color FeltLit, Color FeltShade, Color CushionNose, Color CushionBack,
        Color RailTop, Color RailBottom, Color RailNeon, Color CushionNeon, bool Chrome, float LogoAlpha, Color? Grid, bool Circuit,
        int RailSpecular, int RailGloss);

    static Color C(float r, float g, float b, float a = 1f) => Color.FromArgb((int)MathF.Round(Math.Clamp(a, 0, 1) * 255), (int)MathF.Round(Math.Clamp(r, 0, 1) * 255),
        (int)MathF.Round(Math.Clamp(g, 0, 1) * 255), (int)MathF.Round(Math.Clamp(b, 0, 1) * 255));

    static readonly Color Magenta = C(1f, 0.25f, 0.70f), Cyan = C(0.25f, 0.92f, 0.88f);

    static readonly Look[] Looks =
    [
        new("GRID", "grid", C(0.035f, 0.37f, 0.39f), C(0.006f, 0.12f, 0.16f), C(0.03f, 0.31f, 0.33f), C(0.008f, 0.14f, 0.17f),
            C(0.115f, 0.065f, 0.155f), C(0.04f, 0.026f, 0.068f), Magenta, Cyan, false, 0.24f, null, false, 200, 175),
        new("MIDNIGHT", "midnight", C(0.062f, 0.064f, 0.08f), C(0.012f, 0.012f, 0.02f), C(0.075f, 0.078f, 0.095f), C(0.022f, 0.022f, 0.03f),
            C(0.58f, 0.61f, 0.67f), C(0.17f, 0.18f, 0.21f), Magenta, Cyan, true, 0.34f, null, false, 245, 210),
        new("CLUB", "club", C(0.07f, 0.40f, 0.17f), C(0.015f, 0.14f, 0.05f), C(0.055f, 0.33f, 0.14f), C(0.015f, 0.13f, 0.05f),
            C(0.29f, 0.15f, 0.075f), C(0.12f, 0.055f, 0.025f), C(1f, 0.74f, 0.32f), C(0.80f, 0.95f, 0.62f), false, 0.2f, null, false, 120, 130),
        new("CYBERSPACE", "cyberspace", C(0.018f, 0.05f, 0.11f), C(0.004f, 0.008f, 0.03f), C(0.025f, 0.06f, 0.13f), C(0.006f, 0.012f, 0.04f),
            C(0.025f, 0.03f, 0.08f), C(0.008f, 0.01f, 0.035f), C(0.55f, 0.38f, 1f), C(0.2f, 1f, 0.95f), false, 0.3f, C(0.2f, 0.85f, 1f), true, 200, 175),
    ];

    // ---- the kit atlas: 256 x 256, 8 x 8 cells of 32 px; row = look, column = cell.
    enum Cell { RailSide, Body, Foot, CushionNose, CushionJaw, RailNeon, CushionNeon, Pocket }
    const int KitPx = 256, KitCell = 32;
    static Vector2 Kit(int look, Cell cell) => new(((int)cell + 0.5f) * KitCell / KitPx, (look + 0.5f) * KitCell / KitPx);

    static (Color Colour, int Specular, int Gloss, float Glow) KitCellOf(Look look, Cell cell) => cell switch
    {
        Cell.RailSide => look.Chrome ? (C(0.46f, 0.48f, 0.53f), 245, 215, 0f) : (look.RailBottom, look.RailSpecular, look.RailGloss, 0f),
        Cell.Body => look.Chrome ? (C(0.10f, 0.105f, 0.12f), 200, 170, 0f) : (Scaled(look.RailBottom, 0.8f), 150, 140, 0f),
        Cell.Foot => (C(0.03f, 0.03f, 0.04f), 60, 120, 0f),
        Cell.CushionNose => (look.CushionNose, FeltSpecular, FeltGloss, 0f),
        Cell.CushionJaw => (look.CushionBack, FeltSpecular, FeltGloss, 0f),
        Cell.RailNeon => (look.RailNeon, 0, 0, 0.75f),
        Cell.CushionNeon => (look.CushionNeon, 0, 0, 0.65f),
        _ => (C(0.01f, 0.005f, 0.02f), 0, 0, 0f),
    };

    static Color Scaled(Color c, float k) => Color.FromArgb(c.A, (int)(c.R * k), (int)(c.G * k), (int)(c.B * k));

    public static void Build(string outDir, string logoPng)
    {
        Directory.CreateDirectory(outDir);
        using var logo = Cropped(logoPng);

        for (var i = 0; i < Looks.Length; i++)
        {
            var look = Looks[i];
            var (top, kit) = Table(i);
            MdlWriter.Write(Path.Combine(outDir, $"table_{look.File}.mdl"), [Material("top_" + look.File), Material("kit")], [top, kit]);
            if (i == 0)
                ObjWriter.Write(Path.Combine(outDir, "build", "table.obj"), [top, kit]);
            using (var d = PaintTop(look, 2048, 1024, logo, mask: false))
                TexWriter.Save(outDir, $"top_{look.File}_d", d);
            using (var mask = PaintTop(look, 1024, 512, logo, mask: true))
            using (var s = TopSpecular(look, mask))
                TexWriter.Save(outDir, $"top_{look.File}_s", s);
        }

        var (kitD, kitS) = PaintKit();
        using (kitD)
            TexWriter.Save(outDir, "kit_d", kitD, maxMips: 4);
        using (kitS)
            TexWriter.Save(outDir, "kit_s", kitS, maxMips: 4);

        // The balls: 8-ball and 9-ball's set, then free pyramid's.
        var balls = new List<Mesh>();
        for (var id = 0; id < 16; id++)
        {
            foreach (var pyramid in new[] { false, true })
            {
                var mesh = Ball(id, pyramid);
                MdlWriter.Write(Path.Combine(outDir, $"{(pyramid ? "pyr" : "ball")}{id:D2}.mdl"), [Material("balls")], [mesh]);
                if (!pyramid)
                    balls.Add(mesh);
            }
        }
        using (var d = PaintBalls(specular: false))
            TexWriter.Save(outDir, "balls_d", d, maxMips: BallMips);
        using (var s = PaintBalls(specular: true))
            TexWriter.Save(outDir, "balls_s", s, maxMips: BallMips);

        foreach (var (name, row) in new[] { ("cue_cyan", 0), ("cue_magenta", 1) })
            MdlWriter.Write(Path.Combine(outDir, name + ".mdl"), [Material("cue")], [Cue(row)]);
        var (cueD, cueS) = PaintCue();
        using (cueD)
            TexWriter.Save(outDir, "cue_d", cueD, maxMips: 4);
        using (cueS)
            TexWriter.Save(outDir, "cue_s", cueS, maxMips: 4);

        using (var n = Solid(4, 4, Color.FromArgb(255, 128, 128, 255)))
            TexWriter.Save(outDir, "flat_n", n, maxMips: 1);

        // For the preview: the racked balls and a cue, standing where a rack stands.
        ObjWriter.Write(Path.Combine(outDir, "build", "ball.obj"), [Ball(1, false)]);
        ObjWriter.Write(Path.Combine(outDir, "build", "cue.obj"), [Cue(0)]);
        Console.WriteLine("done: " + outDir);
    }

    // ================================================================= the table

    static (Mesh Top, Mesh Kit) Table(int lookIndex)
    {
        Vector2 K(Cell cell) => Kit(lookIndex, cell);
        var top = new Mesh(0);
        var kit = new Mesh(1);

        // The cloth runs under everything, out to the rail's outside: it is the pockets' floor where the rail is cut.
        Shapes.Cap(top, [new(-OuterX + 0.004f, -OuterZ + 0.004f), new(OuterX - 0.004f, -OuterZ + 0.004f), new(OuterX - 0.004f, OuterZ - 0.004f), new(-OuterX + 0.004f, OuterZ - 0.004f)], ClothY, TopUv);

        // The six cushions, cut at the pocket mouths the physics uses (PoolArt.Cushions and JawBacks).
        const float d = 0.036f, cornerGap = 0.082f, sideGap = 0.0635f;
        const float corner = cornerGap - d * 1.25f, side = sideGap - d * 0.3f;
        CushionBlock(top, kit, lookIndex, (cornerGap, 0), (W / 2 - sideGap, 0), (corner, -d), (W / 2 - side, -d));
        CushionBlock(top, kit, lookIndex, (W / 2 + sideGap, 0), (W - cornerGap, 0), (W / 2 + side, -d), (W - corner, -d));
        CushionBlock(top, kit, lookIndex, (cornerGap, H), (W / 2 - sideGap, H), (corner, H + d), (W / 2 - side, H + d));
        CushionBlock(top, kit, lookIndex, (W / 2 + sideGap, H), (W - cornerGap, H), (W / 2 + side, H + d), (W - corner, H + d));
        CushionBlock(top, kit, lookIndex, (0, cornerGap), (0, H - cornerGap), (-d, corner), (-d, H - corner));
        CushionBlock(top, kit, lookIndex, (W, cornerGap), (W, H - cornerGap), (W + d, corner), (W + d, H - corner));

        RailTopSurface(top);
        RailInnerWall(kit, K(Cell.RailSide));
        foreach (var (centre, radius) in Holes)
            PocketWall(kit, centre, radius, K(Cell.Pocket));

        // The rail's outside: its side, the neon round its top edge (the window's outline), its underside.
        Shapes.Wall(kit, Rounded(OuterX, OuterZ, OuterCorner, 0), RailBottom, RailTop, K(Cell.RailSide));
        Shapes.Wall(kit, Rounded(OuterX, OuterZ, OuterCorner, -0.0015f), RailTop - 0.009f, RailTop - 0.001f, K(Cell.RailNeon));
        var apron = Rounded(OuterX, OuterZ, OuterCorner, ApronInset);
        Shapes.Annulus(kit, Rounded(OuterX, OuterZ, OuterCorner, 0), apron, RailBottom, K(Cell.RailSide), up: false);

        // The apron under the rail, the cushion neon along its foot, and its underside.
        Shapes.Wall(kit, apron, ApronBottom, RailBottom, K(Cell.Body));
        Shapes.Wall(kit, Rounded(OuterX, OuterZ, OuterCorner, ApronInset - 0.0015f), ApronBottom + 0.002f, ApronBottom + 0.014f, K(Cell.CushionNeon));
        Shapes.Cap(kit, apron, ApronBottom, K(Cell.Body), up: false);

        // A plinth to the floor, on a foot ringed with the rail's neon.
        Shapes.Wall(kit, Rounded(1.30f, 0.46f, 0.08f, 0), FootTop, ApronBottom, K(Cell.Body));
        Shapes.Prism(kit, Rounded(1.42f, 0.56f, 0.10f, 0), 0, FootTop, K(Cell.Foot));
        Shapes.Wall(kit, Rounded(1.42f, 0.56f, 0.10f, -0.002f), 0.02f, 0.035f, K(Cell.RailNeon));
        return (top, kit);
    }

    /// <summary>The top texture covers the rail's outside rectangle, seen from above.</summary>
    static Vector2 TopUv(Vector2 p) => new((p.X + OuterX) / (2 * OuterX), (p.Y + OuterZ) / (2 * OuterZ));

    /// <summary>
    /// One cushion: its nose along the bed's edge from jaw to jaw, its back against the rail, given in the window's
    /// units as PoolArt.Cushion takes them. The nose's top edge is cut away at 45 degrees for the neon line along it.
    /// </summary>
    static void CushionBlock(Mesh top, Mesh kit, int look, (float X, float Y) noseA, (float X, float Y) noseB, (float X, float Y) backA, (float X, float Y) backB)
    {
        Vector2 a = L(noseA.X, noseA.Y), b = L(noseB.X, noseB.Y), e = L(backA.X, backA.Y), f = L(backB.X, backB.Y);
        var along = Vector2.Normalize(b - a);
        var toBed = new Vector2(-along.Y, along.X);
        if (Vector2.Dot(toBed, a - e) < 0)
            toBed = -toBed;
        var a2 = a - toBed * Chamfer;
        var b2 = b - toBed * Chamfer;
        Shapes.Cap(top, [a2, b2, f, e], CushionTop, TopUv);

        Vector3 P(Vector2 p, float y) => new(p.X, y, p.Y);
        var n = new Vector3(toBed.X, 0, toBed.Y);
        var noseUv = Kit(look, Cell.CushionNose);
        kit.Quad(kit.Add(P(a, ClothY), n, noseUv), kit.Add(P(b, ClothY), n, noseUv), kit.Add(P(b, CushionTop - Chamfer), n, noseUv), kit.Add(P(a, CushionTop - Chamfer), n, noseUv));
        var slope = Vector3.Normalize(n + Vector3.UnitY);
        var neonUv = Kit(look, Cell.CushionNeon);
        kit.Quad(kit.Add(P(a, CushionTop - Chamfer), slope, neonUv), kit.Add(P(b, CushionTop - Chamfer), slope, neonUv), kit.Add(P(b2, CushionTop), slope, neonUv), kit.Add(P(a2, CushionTop), slope, neonUv));

        // The jaws: the cushion's ends, facing into the pockets.
        var jawUv = Kit(look, Cell.CushionJaw);
        foreach (var (nose, back, sign) in new[] { (a, e, -1f), (b, f, 1f) })
        {
            var edge = Vector2.Normalize(back - nose);
            var outward = new Vector2(-edge.Y, edge.X);
            if (Vector2.Dot(outward, along * sign) < 0)
                outward = -outward;
            var jn = new Vector3(outward.X, 0, outward.Y);
            kit.Quad(kit.Add(P(nose, ClothY), jn, jawUv), kit.Add(P(back, ClothY), jn, jawUv), kit.Add(P(back, CushionTop), jn, jawUv), kit.Add(P(nose, CushionTop), jn, jawUv));
        }
    }

    /// <summary>
    /// The rail's top: the band from the cushions' backs to the outside, with the pockets cut out of it. Laid as a
    /// grid, fine near the pockets, whose points inside a pocket are pushed out onto its edge and whose points past
    /// the rounded corners onto the corner, so the edges run smooth.
    /// </summary>
    static void RailTopSurface(Mesh m)
    {
        var xs = Stations(OuterX, InnerX, [Holes[0].Centre.X, 0f, Holes[2].Centre.X]);
        var zs = Stations(OuterZ, InnerZ, [Holes[0].Centre.Y, Holes[3].Centre.Y]);
        var index = new Dictionary<(int, int), int>();
        int Vertex(int i, int j)
        {
            if (index.TryGetValue((i, j), out var at))
                return at;
            var p = Adjust(new Vector2(xs[i], zs[j]));
            return index[(i, j)] = m.Add(new Vector3(p.X, RailTop, p.Y), Vector3.UnitY, TopUv(p));
        }

        for (var i = 0; i < xs.Count - 1; i++)
            for (var j = 0; j < zs.Count - 1; j++)
            {
                var centre = new Vector2((xs[i] + xs[i + 1]) / 2, (zs[j] + zs[j + 1]) / 2);
                if ((MathF.Abs(centre.X) < InnerX && MathF.Abs(centre.Y) < InnerZ) || !InsideOuter(centre) || InHole(centre, 0))
                    continue;
                m.Quad(Vertex(i, j), Vertex(i + 1, j), Vertex(i + 1, j + 1), Vertex(i, j + 1));
            }
    }

    /// <summary>Grid lines from -outer to outer: 8 across each rail band, 4 cm along the bed, 8 mm near the pockets.</summary>
    static List<float> Stations(float outer, float inner, float[] fine)
    {
        var list = new List<float>();
        for (var k = 0; k < 8; k++)
            list.Add(-outer + (outer - inner) * k / 8);
        var t = -inner;
        list.Add(t);
        while (t < inner - 1e-5f)
        {
            var step = fine.Any(f => MathF.Abs(t - f) < 0.15f) ? 0.008f : 0.04f;
            t = inner - (t + step) < step * 0.3f ? inner : MathF.Min(inner, t + step);
            list.Add(t);
        }
        for (var k = 1; k <= 8; k++)
            list.Add(inner + (outer - inner) * k / 8);
        return list;
    }

    static bool InsideOuter(Vector2 p)
    {
        float ax = MathF.Abs(p.X), az = MathF.Abs(p.Y);
        if (ax > OuterX || az > OuterZ)
            return false;
        float cx = OuterX - OuterCorner, cz = OuterZ - OuterCorner;
        return ax <= cx || az <= cz || Vector2.Distance(new(ax, az), new(cx, cz)) <= OuterCorner;
    }

    static bool InHole(Vector2 p, float margin) => Holes.Any(h => Vector2.Distance(p, h.Centre) < h.Radius + margin);

    static Vector2 Adjust(Vector2 p)
    {
        foreach (var (centre, radius) in Holes)
        {
            var d = p - centre;
            var length = d.Length();
            if (length < radius && length > 1e-5f)
                p = centre + d / length * radius;
        }
        float cx = OuterX - OuterCorner, cz = OuterZ - OuterCorner;
        var corner = new Vector2(MathF.Sign(p.X) * cx, MathF.Sign(p.Y) * cz);
        if (MathF.Abs(p.X) > cx && MathF.Abs(p.Y) > cz && Vector2.Distance(p, corner) > OuterCorner)
            p = corner + Vector2.Normalize(p - corner) * OuterCorner;
        return p;
    }

    /// <summary>The rail's inside face, from the cloth to its top, round the cushions' backs, broken where the pockets cut it.</summary>
    static void RailInnerWall(Mesh m, Vector2 uv)
    {
        var corners = new[] { new Vector2(-InnerX, -InnerZ), new Vector2(InnerX, -InnerZ), new Vector2(InnerX, InnerZ), new Vector2(-InnerX, InnerZ) };
        for (var c = 0; c < 4; c++)
        {
            Vector2 from = corners[c], to = corners[(c + 1) % 4];
            var steps = (int)MathF.Ceiling(Vector2.Distance(from, to) / 0.01f);
            var normal3 = new Vector3(-(from.X + to.X) / 2, 0, -(from.Y + to.Y) / 2);
            normal3 = MathF.Abs(from.X - to.X) > 0.1f ? new Vector3(0, 0, MathF.Sign(normal3.Z)) : new Vector3(MathF.Sign(normal3.X), 0, 0);
            for (var k = 0; k < steps; k++)
            {
                var p = Vector2.Lerp(from, to, (float)k / steps);
                var q = Vector2.Lerp(from, to, (float)(k + 1) / steps);
                if (InHole((p + q) / 2, 0))
                    continue;
                m.Quad(m.Add(new(p.X, ClothY, p.Y), normal3, uv), m.Add(new(q.X, ClothY, q.Y), normal3, uv),
                    m.Add(new(q.X, RailTop, q.Y), normal3, uv), m.Add(new(p.X, RailTop, p.Y), normal3, uv));
            }
        }
    }

    /// <summary>A pocket's inside, where it is cut into the rail: a dark wall from the cloth up to the rail's top.</summary>
    static void PocketWall(Mesh m, Vector2 centre, float radius, Vector2 uv)
    {
        const int steps = 48;
        for (var k = 0; k < steps; k++)
        {
            float a0 = MathF.Tau * k / steps, a1 = MathF.Tau * (k + 1) / steps;
            var p = centre + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * radius;
            var q = centre + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * radius;
            var mid = (p + q) / 2;
            if ((MathF.Abs(mid.X) < InnerX && MathF.Abs(mid.Y) < InnerZ) || !InsideOuter(mid))
                continue;
            Vector3 np = new(centre.X - p.X, 0, centre.Y - p.Y), nq = new(centre.X - q.X, 0, centre.Y - q.Y);
            m.Quad(m.Add(new(p.X, ClothY - 0.002f, p.Y), np, uv), m.Add(new(q.X, ClothY - 0.002f, q.Y), nq, uv),
                m.Add(new(q.X, RailTop, q.Y), nq, uv), m.Add(new(p.X, RailTop, p.Y), np, uv));
        }
    }

    /// <summary>A rounded rectangle (x along, z across), moved in by inset; the same point count at any inset. Convex.</summary>
    static List<Vector2> Rounded(float halfX, float halfZ, float corner, float inset, int steps = 8)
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

    // ================================================================= the top, painted

    /// <summary>
    /// The top as the window draws it, in one of its looks. With mask, the glow mask instead: what glows, in grey by
    /// how much. The image's left is -x (the head rail) and its top -z.
    /// </summary>
    static Bitmap PaintTop(Look look, int w, int h, Bitmap logo, bool mask)
    {
        // The cloth's lamp-lit fall-off, the cushion tops (their own colour at the nose, darker at the back) and the
        // rail's base, a pixel at a time.
        var px = new byte[w * h * 4];
        var random = new Random(7);
        var cushions = CushionOutlines().ToList();
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var p = new Vector2((x + 0.5f) / w * 2 * OuterX - OuterX, (y + 0.5f) / h * 2 * OuterZ - OuterZ);
                Color colour;
                if (mask)
                    colour = Color.Black;
                else if (cushions.FirstOrDefault(c => InsideConvex(p, [c.A, c.B, c.F, c.E])) is { A: var a, B: var b } cushion && cushion != default)
                {
                    var along = Vector2.Normalize(b - a);
                    var back = MathF.Abs(along.X * (p.Y - a.Y) - along.Y * (p.X - a.X)) / Cushion;
                    colour = Lerp(look.CushionNose, look.CushionBack, Math.Clamp(back, 0, 1));
                }
                else if (MathF.Abs(p.X) <= InnerX && MathF.Abs(p.Y) <= InnerZ)
                {
                    float u = (p.X / Scale + W / 2) / W, v = (p.Y / Scale + H / 2) / H;
                    float dx = (u - 0.5f) / 0.6f, dy = (v - 0.47f) / 0.78f;
                    colour = Lerp(look.FeltLit, look.FeltShade, 0.6f * SmoothStep(0.15f, 1.3f, MathF.Sqrt(dx * dx + dy * dy)));
                    if (random.Next(14) == 0)
                        colour = Lerp(colour, random.Next(2) == 0 ? Color.Black : Color.White, 0.06f);
                }
                else if (look.Chrome)
                    colour = Lerp(C(0.82f, 0.85f, 0.90f), C(0.24f, 0.26f, 0.30f), (p.Y + OuterZ) / (2 * OuterZ));
                else
                    colour = look.RailTop;
                var i = (y * w + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = (colour.B, colour.G, colour.R, 255);
            }
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        Write(bmp, px);

        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ScaleTransform(w / (2 * OuterX), h / (2 * OuterZ));
            g.TranslateTransform(OuterX, OuterZ);

            // What a mark shows as: its own colour, or in the mask its glow in grey.
            Color Ink(Color colour, float alpha, float glow) => mask ? C(glow, glow, glow) : Color.FromArgb((int)(Math.Clamp(alpha, 0, 1) * 255), colour);
            void Line(Color colour, float alpha, float glow, float width, PointF a, PointF b)
            {
                if (mask && glow <= 0 || !mask && alpha <= 0)
                    return;
                using var pen = new Pen(Ink(colour, alpha, glow), width);
                g.DrawLine(pen, a, b);
            }
            PointF Pt(Vector2 v) => new(v.X, v.Y);

            // The rail: the chrome look's polish, the cyberspace look's circuit, the shadow where it meets the cushions.
            using var railOnly = new Region(new RectangleF(-OuterX, -OuterZ, 2 * OuterX, 2 * OuterZ));
            railOnly.Exclude(new RectangleF(-InnerX, -InnerZ, 2 * InnerX, 2 * InnerZ));
            var state = g.Save();
            g.SetClip(railOnly, CombineMode.Replace);
            if (look.Chrome && !mask)
            {
                using (var pen = new Pen(Color.FromArgb(140, 255, 255, 255), 0.5f * Px))
                    g.DrawPolygon(pen, Rounded(OuterX, OuterZ, OuterCorner, 1.6f * Px).Select(Pt).ToArray());
                using (var pen = new Pen(Color.FromArgb(90, 0, 0, 0), 0.6f * Px))
                    g.DrawPolygon(pen, Rounded(OuterX, OuterZ, OuterCorner, 5.5f * Px).Select(Pt).ToArray());
                Line(Color.White, 0.45f, 0, 0.6f * Px, new(-OuterX + 14 * Px, -OuterZ + 3.6f * Px), new(OuterX - 14 * Px, -OuterZ + 3.6f * Px));
                Line(Color.White, 0.18f, 0, 0.5f * Px, new(-OuterX + 14 * Px, OuterZ - 3.6f * Px), new(OuterX - 14 * Px, OuterZ - 3.6f * Px));
            }
            if (look.Circuit)
                Circuit(g, look, mask);
            using (var pen = new Pen(Ink(Color.Black, 0.45f, 0), 0.006f))
                if (!mask)
                    g.DrawRectangle(pen, -InnerX, -InnerZ, 2 * InnerX, 2 * InnerZ);
            g.Restore(state);

            // The neon round the rail's outside edge (the window's outline of it).
            using (var pen = new Pen(Ink(look.RailNeon, 0.75f, 0.7f), 0.9f * Px))
                g.DrawPolygon(pen, Rounded(OuterX, OuterZ, OuterCorner, 0.45f * Px).Select(Pt).ToArray());

            // Cyberspace's grid of light on the cloth.
            if (look.Grid is { } grid)
            {
                for (var column = 1; column < 20; column++)
                {
                    var x = L(column * W / 20, 0).X;
                    var bright = column % 5 == 0;
                    Line(grid, bright ? 0.4f : 0.22f, bright ? 0.35f : 0.18f, (bright ? 0.6f : 0.45f) * Px, new(x, -BedZ), new(x, BedZ));
                }
                for (var row = 1; row < 10; row++)
                {
                    var z = L(0, row * H / 10).Y;
                    var bright = row % 5 == 0;
                    Line(grid, bright ? 0.4f : 0.22f, bright ? 0.35f : 0.18f, (bright ? 0.6f : 0.45f) * Px, new(-BedX, z), new(BedX, z));
                }
            }

            // The logo, printed in the cloth: as tall as the window prints it, upright from the +z side.
            var logoHeight = 96f * Px;
            var logoWidth = logoHeight * logo.Width / logo.Height;
            using (var attributes = new ImageAttributes())
            {
                attributes.SetColorMatrix(new ColorMatrix { Matrix33 = mask ? 0.32f : Math.Min(1f, look.LogoAlpha * 1.6f) });
                g.DrawImage(logo, new[] { new PointF(-logoWidth / 2, -logoHeight / 2), new PointF(logoWidth / 2, -logoHeight / 2), new PointF(-logoWidth / 2, logoHeight / 2) },
                    new RectangleF(0, 0, logo.Width, logo.Height), GraphicsUnit.Pixel, attributes);
            }

            // The head string and the foot spot, as chalk.
            var head = L(W * 0.25f, 0).X;
            Line(Color.White, 0.07f, 0.04f, 0.5f * Px, new(head, -BedZ + Px), new(head, BedZ - Px));
            var foot = L(W * 0.75f, H / 2);
            using (var brush = new SolidBrush(Ink(Color.White, 0.22f, 0.1f)))
                g.FillEllipse(brush, foot.X - 1.1f * Px, foot.Y - 1.1f * Px, 2.2f * Px, 2.2f * Px);

            // The pockets: a halo of the rail's neon, the dark hole, its darker heart, and a neon ring where it cuts the rail.
            foreach (var (centre, radius) in Holes)
            {
                if (!mask)
                {
                    Disc(g, centre, radius + 1.4f * Px, Color.FromArgb(20, look.RailNeon));
                    Disc(g, centre, radius, C(0.03f, 0.01f, 0.05f));
                    Disc(g, centre, radius * 0.8f, C(0.004f, 0.002f, 0.012f));
                }
                else
                    Disc(g, centre, radius, Color.Black);
                var ringState = g.Save();
                g.SetClip(railOnly, CombineMode.Replace);
                using (var pen = new Pen(Ink(look.RailNeon, 0.85f, 0.7f), 0.9f * Px))
                {
                    var r = radius + 0.9f * Px;
                    g.DrawEllipse(pen, centre.X - r, centre.Y - r, 2 * r, 2 * r);
                }
                g.Restore(ringState);
            }

            // The sights, halfway across the rail: three each side of the middle along the long rails, three across each end.
            var halfway = (InnerX + OuterX) / 2;
            var halfwayZ = (InnerZ + OuterZ) / 2;
            for (var i = 1; i < 8; i++)
            {
                if (i == 4)
                    continue;
                var x = L(i * W / 8, 0).X;
                Sight(g, look, new(x, -halfwayZ), mask);
                Sight(g, look, new(x, halfwayZ), mask);
            }
            for (var i = 1; i < 4; i++)
            {
                var z = L(0, i * H / 4).Y;
                Sight(g, look, new(-halfway, z), mask);
                Sight(g, look, new(halfway, z), mask);
            }
        }

        if (mask)
            ToLuminance(bmp);
        return bmp;
    }

    /// <summary>The six cushions' outlines (nose a to b, back e to f), in this frame, as CushionBlock builds them, the chamfer left out.</summary>
    static IEnumerable<(Vector2 A, Vector2 B, Vector2 E, Vector2 F)> CushionOutlines()
    {
        const float d = 0.036f, cornerGap = 0.082f, sideGap = 0.0635f;
        const float corner = cornerGap - d * 1.25f, side = sideGap - d * 0.3f;
        yield return (L(cornerGap, 0), L(W / 2 - sideGap, 0), L(corner, -d), L(W / 2 - side, -d));
        yield return (L(W / 2 + sideGap, 0), L(W - cornerGap, 0), L(W / 2 + side, -d), L(W - corner, -d));
        yield return (L(cornerGap, H), L(W / 2 - sideGap, H), L(corner, H + d), L(W / 2 - side, H + d));
        yield return (L(W / 2 + sideGap, H), L(W - cornerGap, H), L(W / 2 + side, H + d), L(W - corner, H + d));
        yield return (L(0, cornerGap), L(0, H - cornerGap), L(-d, corner), L(-d, H - corner));
        yield return (L(W, cornerGap), L(W, H - cornerGap), L(W + d, corner), L(W + d, H - corner));
    }

    /// <summary>Whether a point is inside a convex outline, either winding.</summary>
    static bool InsideConvex(Vector2 p, Vector2[] outline)
    {
        var sign = 0;
        for (var i = 0; i < outline.Length; i++)
        {
            Vector2 a = outline[i], b = outline[(i + 1) % outline.Length];
            var cross = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
            var s = MathF.Sign(cross);
            if (s == 0)
                continue;
            if (sign != 0 && s != sign)
                return false;
            sign = s;
        }
        return true;
    }

    static void Disc(Graphics g, Vector2 centre, float radius, Color colour)
    {
        using var brush = new SolidBrush(colour);
        g.FillEllipse(brush, centre.X - radius, centre.Y - radius, 2 * radius, 2 * radius);
    }

    /// <summary>A sight: a pale diamond, longer across the screen's y as the window draws them, in a faint halo of the cushion neon.</summary>
    static void Sight(Graphics g, Look look, Vector2 at, bool mask)
    {
        if (!mask)
            Disc(g, at, 2.2f * Px, Color.FromArgb(31, look.CushionNeon));
        using var brush = new SolidBrush(mask ? C(0.35f, 0.35f, 0.35f) : C(0.78f, 0.95f, 0.98f, 0.85f));
        g.FillPolygon(brush, new[] { new PointF(at.X, at.Y - 1.5f * Px), new PointF(at.X + 1.1f * Px, at.Y), new PointF(at.X, at.Y + 1.5f * Px), new PointF(at.X - 1.1f * Px, at.Y) });
    }

    /// <summary>
    /// Cyberspace's rails: two traces of neon round them, joined by short tracks to nodes between the sights, as
    /// PoolArt.Circuit draws them, at the same share of the rail's width.
    /// </summary>
    static void Circuit(Graphics g, Look look, bool mask)
    {
        var band = OuterX - InnerX;
        float outer = band * 0.34f, inner = band * 0.82f;
        using (var pen = new Pen(mask ? C(0.45f, 0.45f, 0.45f) : Color.FromArgb(115, look.RailNeon), 0.5f * Px))
            g.DrawPolygon(pen, Rounded(OuterX, OuterZ, OuterCorner, outer).Select(p => new PointF(p.X, p.Y)).ToArray());
        using (var pen = new Pen(mask ? C(0.25f, 0.25f, 0.25f) : Color.FromArgb(56, look.RailNeon), 0.4f * Px))
            g.DrawPolygon(pen, Rounded(OuterX, OuterZ, OuterCorner, inner).Select(p => new PointF(p.X, p.Y)).ToArray());
        using var track = new Pen(mask ? C(0.4f, 0.4f, 0.4f) : Color.FromArgb(102, look.RailNeon), 0.4f * Px);
        using var node = new SolidBrush(mask ? C(0.7f, 0.7f, 0.7f) : Color.FromArgb(204, look.RailNeon));
        void Node(PointF from, PointF to)
        {
            g.DrawLine(track, from, to);
            g.FillEllipse(node, to.X - 0.9f * Px, to.Y - 0.9f * Px, 1.8f * Px, 1.8f * Px);
        }
        for (var i = 0; i < 16; i++)
        {
            if (i is 7 or 8)
                continue;
            var x = L((i + 0.5f) * W / 16, 0).X;
            Node(new(x, -OuterZ + outer), new(x, -OuterZ + inner));
            Node(new(x, OuterZ - outer), new(x, OuterZ - inner));
        }
        for (var i = 0; i < 8; i++)
        {
            var z = L(0, (i + 0.5f) * H / 8).Y;
            Node(new(-OuterX + outer, z), new(-OuterX + inner, z));
            Node(new(OuterX - outer, z), new(OuterX - inner, z));
        }
    }

    /// <summary>The top's specular map: the rail polished as its look is, the cloth matte, the pockets dull; the mask's glow in the alpha.</summary>
    static Bitmap TopSpecular(Look look, Bitmap mask)
    {
        int w = mask.Width, h = mask.Height;
        var src = TexWriter.Bgra(mask);
        var dst = new byte[src.Length];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var p = new Vector2((x + 0.5f) / w * 2 * OuterX - OuterX, (y + 0.5f) / h * 2 * OuterZ - OuterZ);
                var (specular, gloss) = InHole(p, 0) ? (0, 0) : MathF.Abs(p.X) <= InnerX && MathF.Abs(p.Y) <= InnerZ ? (FeltSpecular, FeltGloss) : (look.RailSpecular, look.RailGloss);
                var i = (y * w + x) * 4;
                (dst[i], dst[i + 1], dst[i + 2], dst[i + 3]) = (0, (byte)Roughness(gloss), (byte)specular, src[i + 2]);
            }
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        Write(bmp, dst);
        return bmp;
    }

    static (Bitmap Diffuse, Bitmap Specular) PaintKit()
    {
        var d = new Bitmap(KitPx, KitPx, PixelFormat.Format32bppArgb);
        using var gd = Graphics.FromImage(d);
        gd.Clear(Color.Black);
        // The specular atlas is written byte by byte, not drawn: GDI+ draws through premultiplied colour, so a cell that
        // doesn't glow (alpha 0) came out R 0, G 0, with no shine at all (grid_pt1_ and grid_pt2_'s rail sides and apron).
        var px = new byte[KitPx * KitPx * 4];
        for (var row = 0; row < Looks.Length; row++)
            foreach (var cell in Enum.GetValues<Cell>())
            {
                var (colour, specular, gloss, glow) = KitCellOf(Looks[row], cell);
                var rect = new Rectangle((int)cell * KitCell, row * KitCell, KitCell, KitCell);
                using var bd = new SolidBrush(Color.FromArgb(255, colour));
                gd.FillRectangle(bd, rect);
                for (var y = rect.Top; y < rect.Bottom; y++)
                    for (var x = rect.Left; x < rect.Right; x++)
                    {
                        var i = (y * KitPx + x) * 4;
                        (px[i], px[i + 1], px[i + 2], px[i + 3]) = (0, (byte)Roughness(gloss), (byte)specular, (byte)(glow * 255));
                    }
            }
        var s = new Bitmap(KitPx, KitPx, PixelFormat.Format32bppArgb);
        Write(s, px);
        return (d, s);
    }

    // ================================================================= the balls

    // The atlas: 8 x 4 cells of 256 x 128, each a ball's surface unrolled about its own y axis (longitude across,
    // latitude down). Rows 0-1 are 8-ball and 9-ball's balls 0-15, rows 2-3 free pyramid's.
    const int BallCellW = 256, BallCellH = 128;

    /// <summary>Where the unrolled surface's seam runs: an eighth of a turn round, between the markings at ±x and ±z.</summary>
    const float SeamTurn = MathF.PI / 4;

    /// <summary>
    /// A border round each ball's surface in its cell, painted with that same ball: its surface carried on round past
    /// the seam at the sides, its poles above and below. Without it the game's filtering, between texels and between
    /// mip levels, reached into the neighbouring ball's cell along the seam and drew a thin line down every ball
    /// (seen in game, grid_pt2_). Good for <see cref="BallMips"/> levels.
    /// </summary>
    const int BallGutter = 8, BallMips = 4;
    const int BallSurfaceW = BallCellW - 2 * BallGutter, BallSurfaceH = BallCellH - 2 * BallGutter;

    static readonly Color[] BallColours =
    [
        C(0.97f, 0.96f, 0.90f), C(1.00f, 0.79f, 0.10f), C(0.12f, 0.31f, 0.93f), C(0.91f, 0.12f, 0.14f), C(0.47f, 0.19f, 0.74f),
        C(1.00f, 0.47f, 0.08f), C(0.06f, 0.58f, 0.29f), C(0.55f, 0.09f, 0.12f), C(0.055f, 0.055f, 0.065f),
    ];

    static readonly Color Ivory = C(0.97f, 0.96f, 0.90f), PyramidYellow = C(1f, 0.74f, 0.12f), Ink = C(0.10f, 0.09f, 0.12f), PyramidInk = C(0.09f, 0.07f, 0.10f);

    /// <summary>
    /// One ball's model. Its markings are laid out in the ball's own frame as PoolArt paints them (the stripe round
    /// z, a solid's numbers at ±z and a stripe's at ±x, the cue ball's dots at all six poles), and that frame is set
    /// into the model turned as the window's frame is into this one: its x along x, its y (across) along z, its z
    /// (down into the cloth) along -y. The deck turns the ball the same way, so it rolls as the window shows it.
    /// </summary>
    static Mesh Ball(int id, bool pyramid)
    {
        const int segments = 32, rings = 16;
        var radius = pyramid ? PyramidBallR : BallR;
        int col = id % 8, row = id / 8 + (pyramid ? 2 : 0);
        var m = new Mesh(0);
        for (var r = 0; r <= rings; r++)
        {
            var theta = MathF.PI * r / rings;
            for (var s = 0; s <= segments; s++)
            {
                var phi = MathF.Tau * s / segments + SeamTurn;
                var body = new Vector3(MathF.Sin(theta) * MathF.Cos(phi), MathF.Cos(theta), MathF.Sin(theta) * MathF.Sin(phi));
                var model = new Vector3(body.X, -body.Z, body.Y);
                var u = (col * BallCellW + BallGutter + (float)s / segments * BallSurfaceW) / (8f * BallCellW);
                var v = (row * BallCellH + BallGutter + (float)r / rings * BallSurfaceH) / (4f * BallCellH);
                m.Add(model * radius, model, new Vector2(u, v));
            }
        }
        for (var r = 0; r < rings; r++)
            for (var s = 0; s < segments; s++)
            {
                int a = r * (segments + 1) + s, b = a + segments + 1;
                if (r > 0)
                    m.Tri(a, b, a + 1);
                if (r < rings - 1)
                    m.Tri(a + 1, b, b + 1);
            }
        return m;
    }

    static Bitmap PaintBalls(bool specular)
    {
        int w = 8 * BallCellW, h = 4 * BallCellH;
        var px = new byte[w * h * 4];
        var glyphs = Enumerable.Range(0, 16).Select(Glyph).ToArray();
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                int col = x / BallCellW, row = y / BallCellH;
                var pyramid = row >= 2;
                var id = col + (row % 2) * 8;
                // In the gutter, u runs on past 0 or 1, carrying the surface round past the seam, and v stops at the pole.
                float u = (x % BallCellW - BallGutter + 0.5f) / BallSurfaceW, v = Math.Clamp((y % BallCellH - BallGutter + 0.5f) / BallSurfaceH, 0f, 1f);
                float theta = v * MathF.PI, phi = u * MathF.Tau + SeamTurn;
                var d = new Vector3(MathF.Sin(theta) * MathF.Cos(phi), MathF.Cos(theta), MathF.Sin(theta) * MathF.Sin(phi));
                var i = (y * w + x) * 4;
                if (specular)
                    (px[i], px[i + 1], px[i + 2], px[i + 3]) = (0, (byte)Roughness(BallGloss), BallSpecular, 0);
                else
                {
                    var c = BallSurface(id, pyramid, d, glyphs);
                    (px[i], px[i + 1], px[i + 2], px[i + 3]) = (c.B, c.G, c.R, 255);
                }
            }
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        Write(bmp, px);
        foreach (var glyph in glyphs)
            glyph.Dispose();
        return bmp;
    }

    /// <summary>A ball's colour in a direction from its centre, in its own frame, as PoolArt.DrawBall and its markings paint it.</summary>
    static Color BallSurface(int id, bool pyramid, Vector3 d, Bitmap[] glyphs)
    {
        Vector3[] poles = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];
        if (pyramid)
        {
            if (id == 0)
                return Dots(PyramidYellow, C(0.52f, 0.20f, 0.04f), d, poles);
            var colour = Ivory;
            foreach (var axis in new[] { Vector3.UnitZ, -Vector3.UnitZ })
                colour = Numeral(colour, PyramidInk, d, axis, 0.42f, glyphs[id]);
            return colour;
        }
        if (id == 0)
            return Dots(Ivory, C(0.86f, 0.16f, 0.22f), d, poles);

        var baseColour = BallColours[id > 8 ? id - 8 : id];
        var surface = id > 8 ? Lerp(baseColour, Ivory, SmoothStep(0.50f, 0.585f, MathF.Abs(d.Z))) : baseColour;
        var numberAxis = id > 8 ? Vector3.UnitX : Vector3.UnitZ;
        foreach (var axis in new[] { numberAxis, -numberAxis })
        {
            // The ivory circle, then the number in it.
            surface = Lerp(surface, Ivory, Edge(d, axis, 0.45f));
            surface = Numeral(surface, Ink, d, axis, 0.45f, glyphs[id]);
        }
        return surface;
    }

    static Color Dots(Color body, Color dot, Vector3 d, Vector3[] poles)
    {
        var colour = body;
        foreach (var pole in poles)
            colour = Lerp(colour, dot, Edge(d, pole, 0.2f));
        return colour;
    }

    /// <summary>1 inside a round mark of this angular radius about the axis, 0 outside, soft over a hundredth of a radian.</summary>
    static float Edge(Vector3 d, Vector3 axis, float angularRadius)
    {
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(d, axis), -1f, 1f));
        return 1f - SmoothStep(angularRadius - 0.012f, angularRadius + 0.012f, angle);
    }

    /// <summary>
    /// The number printed about an axis, upright with the ball's +y as up, read from outside: the glyph's square
    /// spans the circle's width at 0.8 of it.
    /// </summary>
    static Color Numeral(Color under, Color ink, Vector3 d, Vector3 axis, float angularRadius, Bitmap glyph)
    {
        if (Vector3.Dot(d, axis) < MathF.Cos(angularRadius))
            return under;
        var up = Vector3.UnitY;
        var right = Vector3.Cross(-axis, up);
        var size = MathF.Sin(angularRadius) * 0.8f;
        float gx = (Vector3.Dot(d, right) / size + 1) / 2, gy = (1 - Vector3.Dot(d, up) / size) / 2;
        if (gx < 0 || gx >= 1 || gy < 0 || gy >= 1)
            return under;
        var coverage = glyph.GetPixel((int)(gx * glyph.Width), (int)(gy * glyph.Height)).R / 255f;
        return Lerp(under, ink, coverage);
    }

    /// <summary>A ball's number, white on black, centred in a square; none for the cue ball.</summary>
    static Bitmap Glyph(int id)
    {
        var bmp = new Bitmap(96, 96, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Black);
        if (id == 0)
            return bmp;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var text = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var font = new Font("Arial", id >= 10 ? 46 : 58, FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, Brushes.White, new RectangleF(0, 4, 96, 96), format);
        return bmp;
    }

    // ================================================================= the cue

    // Along the cue from its tip (0) to its butt (1), as PoolArt.DrawCue colours it.
    static readonly (float From, float To, Color Colour)[] CuePieces =
    [
        (0f, 0.006f, C(0.24f, 0.52f, 0.95f)), (0.006f, 0.03f, C(0.95f, 0.94f, 0.88f)), (0.03f, 0.56f, C(0.86f, 0.74f, 0.55f)),
        (0.56f, 0.572f, C(0.78f, 0.84f, 0.88f)), (0.572f, 0.79f, C(0.13f, 0.07f, 0.11f)), (0.79f, 0.975f, C(0.035f, 0.035f, 0.05f)),
    ];

    /// <summary>A cue: its tip at the origin, lying along -x, round, thickening to the butt. Its row of the cue texture gives the player's colour.</summary>
    static Mesh Cue(int row)
    {
        const int sides = 12;
        var stations = new List<float> { 0f, 0.006f, 0.03f, 0.2f, 0.4f, 0.56f, 0.572f, 0.79f, 0.975f, 1f };
        var v = (row * 8 + 4f) / 16f;
        var m = new Mesh(0);
        float Radius(float t) => CueTipR + (CueButtR - CueTipR) * t;
        var first = m.V.Count;
        foreach (var t in stations)
            for (var k = 0; k <= sides; k++)
            {
                var a = MathF.Tau * k / sides;
                var normal = new Vector3(0, MathF.Cos(a), MathF.Sin(a));
                m.Add(new Vector3(-t * CueLength, 0, 0) + normal * Radius(t), normal, new Vector2(Math.Clamp(t, 0.002f, 0.998f), v));
            }
        for (var s = 0; s < stations.Count - 1; s++)
            for (var k = 0; k < sides; k++)
            {
                int a = first + s * (sides + 1) + k, b = a + sides + 1;
                m.Quad(a, b, b + 1, a + 1);
            }
        // The tip's face and the butt's end.
        foreach (var (t, outward) in new[] { (0f, 1f), (1f, -1f) })
        {
            var centre = m.Add(new Vector3(-t * CueLength, 0, 0), new Vector3(outward, 0, 0), new Vector2(Math.Clamp(t, 0.002f, 0.998f), v));
            var ring = Enumerable.Range(0, sides).Select(k =>
            {
                var a = MathF.Tau * k / sides;
                return m.Add(new Vector3(-t * CueLength, MathF.Cos(a) * Radius(t), MathF.Sin(a) * Radius(t)), new Vector3(outward, 0, 0), new Vector2(Math.Clamp(t, 0.002f, 0.998f), v));
            }).ToList();
            for (var k = 0; k < sides; k++)
                m.Tri(centre, ring[k], ring[(k + 1) % sides]);
        }
        return m;
    }

    /// <summary>The cue's colours along it, a row of 8 pixels for each player's colour: cyan, then magenta. The inlay, the wrap's rings and the butt in that colour glow.</summary>
    static (Bitmap Diffuse, Bitmap Specular) PaintCue()
    {
        const int w = 512, h = 16;
        var d = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var s = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        foreach (var (tint, row) in new[] { (Cyan, 0), (Magenta, 1) })
            for (var x = 0; x < w; x++)
            {
                var t = (x + 0.5f) / w;
                var colour = t >= 0.975f ? tint : CuePieces.First(p => t < p.To).Colour;
                var (specular, gloss, glow) = t switch
                {
                    < 0.03f => (60, 90, 0f),
                    < 0.56f => (110, 150, 0f),
                    < 0.572f => (240, 215, 0f),
                    _ => (190, 175, 0f),
                };
                var inlay = t is > 0.6f and < 0.77f;
                var wrapRing = t > 0.79f && Enumerable.Range(0, 4).Any(r => MathF.Abs(t - (0.81f + r * 0.045f)) < 0.004f);
                if (t >= 0.975f || wrapRing)
                    glow = 0.55f;
                for (var y = row * 8; y < row * 8 + 8; y++)
                {
                    var c = colour;
                    var g = glow;
                    // The inlay runs along one side of the forearm: on the cue's upper rows of its strip.
                    if (inlay && y % 8 is 3 or 4)
                    {
                        c = tint;
                        g = 0.5f;
                    }
                    if (wrapRing)
                        c = Lerp(colour, tint, 0.6f);
                    d.SetPixel(x, y, Color.FromArgb(255, c));
                    s.SetPixel(x, y, Color.FromArgb((int)(g * 255), specular, Roughness(gloss), 0));
                }
            }
        return (d, s);
    }

    // ================================================================= helpers

    /// <summary>The logo's picture cropped to what is drawn of it, so it can be sized as the window sizes its own.</summary>
    static Bitmap Cropped(string path)
    {
        using var source = new Bitmap(path);
        var px = TexWriter.Bgra(source);
        int minX = source.Width, minY = source.Height, maxX = -1, maxY = -1;
        for (var y = 0; y < source.Height; y++)
            for (var x = 0; x < source.Width; x++)
                if (px[(y * source.Width + x) * 4 + 3] > 8)
                {
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                }
        if (maxX < 0)
            throw new InvalidDataException($"{path} has nothing drawn in it.");
        return source.Clone(new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1), PixelFormat.Format32bppArgb);
    }

    static Color Lerp(Color a, Color b, float t) => Color.FromArgb(255,
        (int)MathF.Round(a.R + (b.R - a.R) * t), (int)MathF.Round(a.G + (b.G - a.G) * t), (int)MathF.Round(a.B + (b.B - a.B) * t));

    static float SmoothStep(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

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
