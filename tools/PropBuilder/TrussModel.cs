// The Grid's DJ stage truss and its speakers, as world objects the deck stands (the owner, 2026-12-10: "cross is the DJ
// spot, go with the box", "Include speakers", "I want it to be shipped with deck"). All our own shapes: no game or
// third-party meshes. The deck hangs its moving heads (MovingHeadModel) and lasers' beams on the slots written to
// hang_points.json, and stands every piece below where placements.json says.
//
// The box: 50 cm square truss (four 50 mm chords, 19 mm Warren lacing on every face) on four towers standing on the DJ
// stage, centre lines x 6.0 / 13.2, z -2.2 / 6.2 (house frame of the Mist large house at W29 P2, territory 1376; yalms,
// +y up, north = -z), the bottom chords' underside 4 yalms over the stage top (29.87), the top 30.37. LED strips on every
// span's audience-side chords, in their own models (below), which the deck swaps with the beat.
//
// Every model is in its own frame round its own origin (MdlWriter writes half-float positions: a whole box in one model
// would put its 19 mm lacing on a 4 mm grid). Pieces that turn (outrigger, array, sub, laser) face their local +z; the
// deck turns them about +y by the yaw in placements.json, as StageRig turns the moving heads' bases:
// forward = (sin yaw, 0, cos yaw), so -pi/2 faces west.
//
//   truss_tower.mdl      x4  base plate, four uprights and the corner block; origin at the tower's centre, mid-height
//   truss_span_<s><k>    x8  a span in two halves per side (w, e, n, s; 1 and 2); origin at the half's centre, on
//                            the bottom chords' underside
//   truss_led_<s>_<c>    x4  a side's LED strips, one model per colour (c = dark, white, h00 .. h11, as the moving
//                            head's lenses): the deck shows one at a time; origin at the side's middle, on the bottom
//                            chords' underside
//   truss_outrigger.mdl  x4  steel cantilever off a tower's outer corner, its knee brace and the chain hoist; origin at
//                            the tower's centre, on the truss top, facing out along the diagonal
//   pa_array.mdl         x4  bumper and six line-array cabinets in a J; origin at the pick (the shackle's top)
//   sub.mdl              x2  a double-18 subwoofer; origin at the middle of its underside. Built as the wall's cabinets
//                            (TrussModel.Sub.cs): the wall's material, the truss's for its power light
//   laser.mdl            x4  clamp, bracket and housing, tilted down LaserTiltDeg; origin at the clamp's top (the chord's
//                            underside)
//   speaker_wall_<k>.mdl x5  the speaker wall behind the DJ, five stacks the deck shows one by one (outer, inner, centre:
//                            TrussModel.SpeakerWall.cs); origin at each stack's middle. Its own material, wall.
//   speaker_cone_<kind>  x7  a driver's cone and dust cap, one per kind, which the deck stands on every driver of the wall
//                            and the subs and pumps; origin at the driver's middle on its baffle, facing +z
//
// One material, truss: an atlas of solid cells (truss_d, flat_n, truss_s). Specular texture as MovingHeadModel's:
// R = specular strength, G = ROUGHNESS, B = METALNESS, A = glow (glow = g_EmissiveColor x diffuse^2 x A). Without B the
// aluminium drew as grey plastic (the owner: "truss doesn't look metal", 2026-12-10); vanilla brass and gold furniture
// paint B 230-250 (Brass Pricket, Golden Ewer), rugs and wood 0.
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

public static partial class TrussModel
{
    // Must match the deck's code that serves these files: the models name their material by these paths. Bump the
    // prefix with every change, here and there, or the game keeps the old files.
    public const string Folder = "bgcommon/hou/indoor/general/0453";
    public const string Prefix = "grid_truss4_";
    static string Material(string name) => $"{Folder}/material/{Prefix}{name}.mtrl";

    // ---- the stage, house frame (Meddle export 2026-12-08 12:37; VFX/build/stage_rig/truss_proposal.json)
    public const float StageTop = 25.87f;
    public const float Under = 29.87f;                    // the bottom chords' underside
    public const float Section = 0.5f;                    // the box, outside to outside
    public const float ChordR = 0.025f;                   // 50 mm chords
    public const float ChordOff = Section / 2 - ChordR;   // a chord's axis off the centre line
    public const float Top = Under + Section;
    public const float FrontX = 6.0f, BackX = 13.2f, NorthZ = -2.2f, SouthZ = 6.2f;
    static readonly Vector3 Dj = new(6.92f, StageTop, 2.01f);
    static readonly Vector3 Mannequin = new(0f, 7f, -20f);

    const float LaceR = 0.0095f, Bay = 0.5f;
    const int ChordSides = 12, LaceSides = 6;
    const float PlateSide = 0.6f, PlateT = 0.012f;
    const float TowerMid = (Top - StageTop) / 2f;         // a tower's origin over the stage top
    const int SpanPieces = 2;

    // Outriggers: the arrays' pick points this far out along each tower's outward diagonal, this far under the top.
    const float PaOut = 1.05f, PickDrop = 0.67f;
    const float BeamY = -0.07f, BeamHalf = 0.03f;         // the cantilever's centre under the truss top, its half size
    // A line-array cabinet: front width, back width, depth, height; the J's splay between cabinets (degrees), the top
    // cabinet's own tilt.
    const float CabW = 1.0f, CabWBack = 0.72f, CabD = 0.48f, CabH = 0.33f;
    static readonly float[] Splay = [2f, 1f, 2f, 3f, 5f, 7f];
    const float BumperFront = 0.24f, BumperTop = -0.06f, BumperT = 0.05f;
    // The subwoofer: width, height, depth.
    const float SubW = 1.2f, SubH = 0.62f, SubD = 0.85f;
    static readonly (string Id, float X, float Z)[] Subs = [("SUB1", 5.45f, -0.9f), ("SUB2", 5.45f, 4.9f)];
    // The laser: housing size, its middle under the clamp, its tilt down.
    const float LaserW = 0.28f, LaserH = 0.13f, LaserD = 0.36f, LaserDrop = 0.17f, LaserTiltDeg = 15f;

    // The moving heads and lasers on the spans (the proposal's slots): which span, and where along it.
    static readonly (string Id, char Side, float Along)[] Heads =
    [
        ("MH1", 'w', -1.15f), ("MH2", 'w', 0.95f), ("MH3", 'w', 3.05f), ("MH4", 'w', 5.15f),
        ("MH5", 'e', 0.10f), ("MH6", 'e', 3.90f), ("MH7", 'n', 10.8f), ("MH8", 's', 10.8f),
    ];
    static readonly (string Id, char Side, float Along)[] Lasers = [("LZ1", 'w', 2.0f), ("LZ2", 'e', 2.0f), ("LZ3", 'n', 8.4f), ("LZ4", 's', 8.4f)];

    // ---- the atlas: 256 x 256, 8 x 8 cells of 32 px, each a solid colour.
    enum Cell
    {
        Alu, Steel, Black, Cabinet, Grille, Cone, Rubber, Glass, LedDiffuser, LedCyan, Galv,
        // Then the LED strips lit in each colour (MovingHeadModel.LensColour: white, then the hues): an edge cell and a core.
        LedFirst,
    }

    const int AtlasPx = 256, CellPx = 32, PerRow = AtlasPx / CellPx;
    static Vector2 Uv(int cell) => new((cell % PerRow + 0.5f) * CellPx / AtlasPx, (cell / PerRow + 0.5f) * CellPx / AtlasPx);
    static Vector2 Uv(Cell cell) => Uv((int)cell);
    static int EdgeCell(int lens) => (int)Cell.LedFirst + 2 * lens;
    static int CoreCell(int lens) => EdgeCell(lens) + 1;
    static int Roughness(int gloss) => 255 - Math.Clamp(gloss, 0, 255);

    // Bare metal, drawn as metal (specular B): the truss, its steel fittings, the chain. Painted and powder-coated steel
    // reads as paint, so it stays out.
    const int Metalness = 245;
    static readonly Cell[] BareMetal = [Cell.Alu, Cell.Steel, Cell.Galv];

    /// <summary>Colour, specular strength, gloss (0 matt, 255 glass), glow (0 to 1), in Cell order.</summary>
    static readonly (Color Colour, int Specular, int Gloss, float Glow)[] Looks =
    [
        // Bare metal: smooth and bright, as polished truss reflects the room (the owner: "must be more reflective",
        // 2026-12-10, after the first metal look at G 80 / 105).
        (Color.FromArgb(212, 215, 221), 255, 222, 0),  // Alu: the truss, polished aluminium (metal: the colour tints its shine)
        (Color.FromArgb(152, 154, 160), 240, 195, 0),  // Steel: couplers, plates, clamps
        (Color.FromArgb(20, 20, 23), 90, 115, 0),      // Black: powder-coated steel (bumpers, hoists, brackets)
        (Color.FromArgb(25, 25, 28), 45, 60, 0),       // Cabinet: textured black paint
        (Color.FromArgb(13, 13, 15), 70, 80, 0),       // Grille: black perforated steel
        (Color.FromArgb(8, 8, 9), 25, 35, 0),          // Cone
        (Color.FromArgb(10, 10, 10), 10, 0, 0),        // Rubber: feet, surrounds
        (Color.FromArgb(10, 12, 16), 250, 245, 0),     // Glass: the laser's window
        (Color.FromArgb(24, 24, 28), 140, 170, 0),     // LedDiffuser: a strip's diffuser, unlit
        (Color.FromArgb(0, 220, 255), 0, 0, 0.8f),     // LedCyan: status lights
        (Color.FromArgb(162, 164, 168), 210, 150, 0),  // Galv: chain, shackles
    ];

    static readonly List<(string Model, int Vertices)> Written = [];

    public static void Build(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Written.Clear();
        string[] materials = [Material("truss")];
        var placements = new JsonArray();
        void Place(string model, string id, Vector3 at, float yaw) => placements.Add(new JsonObject
        {
            ["model"] = model + ".mdl", ["id"] = id, ["position"] = Vec(at), ["yaw"] = Round(yaw), ["forward"] = Vec(Forward(yaw)),
        });

        // Towers: one model, four places.
        var towers = new (string Id, float X, float Z)[] { ("T_NW", FrontX, NorthZ), ("T_NE", BackX, NorthZ), ("T_SE", BackX, SouthZ), ("T_SW", FrontX, SouthZ) };
        Write(outDir, "truss_tower", materials, Tower());
        foreach (var t in towers)
            Place("truss_tower", t.Id, new(t.X, StageTop + TowerMid, t.Z), 0f);

        // Spans, each side in SpanPieces halves (built in house coordinates, then moved to the half's own origin).
        foreach (var side in "wens")
        {
            var (a, b, outward) = SpanLine(side);
            var length = Vector3.Distance(a, b);
            var bays = (int)MathF.Round(length / Bay / (2 * SpanPieces)) * 2 * SpanPieces;   // even per piece: the W runs on across the joint
            for (var p = 0; p < SpanPieces; p++)
            {
                var mesh = new Mesh(0);
                float t0 = length * p / SpanPieces, t1 = length * (p + 1) / SpanPieces;
                SpanPiece(mesh, a, b, outward, t0, t1, bays / SpanPieces, p == 0, p == SpanPieces - 1);
                var mid = Vector3.Lerp(a, b, (t0 + t1) / 2f / length) with { Y = Under };
                Move(mesh, -mid);
                var name = $"truss_span_{side}{p + 1}";
                Write(outDir, name, materials, mesh);
                Place(name, $"SPAN_{char.ToUpperInvariant(side)}{p + 1}", mid, 0f);
            }
        }

        // The LED strips, a model per side in every colour (the deck swaps them with the beat, as the lenses): origin at
        // the side's middle on the bottom chords' underside.
        foreach (var side in "wens")
        {
            var (a, b, outward) = SpanLine(side);
            var mid = ((a + b) / 2f) with { Y = Under };
            var variants = new JsonArray();
            for (var lens = -1; lens <= MovingHeadModel.Hues; lens++)
            {
                var mesh = Led(a, b, outward, lens);
                Move(mesh, -mid);
                Write(outDir, LedName(side, lens), materials, mesh);
                variants.Add(LedName(side, lens) + ".mdl");
            }
            Place(LedName(side, -1), $"LED_{char.ToUpperInvariant(side)}", mid, 0f);
            ((JsonObject)placements[^1]!)["variants"] = variants;
        }

        // Outriggers and the arrays hanging from them, one per tower, out along its outward diagonal.
        Write(outDir, "truss_outrigger", materials, Outrigger());
        Write(outDir, "pa_array", materials, Array_(out var arrayFacing));
        var middle = new Vector3((FrontX + BackX) / 2f, 0f, (NorthZ + SouthZ) / 2f);
        var paSlots = new JsonArray();
        var paIds = new Dictionary<string, string> { ["T_NW"] = "PA1", ["T_SW"] = "PA2", ["T_NE"] = "PA3", ["T_SE"] = "PA4" };
        foreach (var t in towers.OrderBy(t => paIds[t.Id]))
        {
            var d = Vector3.Normalize(new Vector3(MathF.Sign(t.X - middle.X), 0f, MathF.Sign(t.Z - middle.Z)));
            var yaw = MathF.Atan2(d.X, d.Z);
            Place("truss_outrigger", "RIG_" + paIds[t.Id], new(t.X, Top, t.Z), yaw);
            var pick = new Vector3(t.X, Top - PickDrop, t.Z) + d * PaOut;
            Place("pa_array", paIds[t.Id], pick, yaw);
            paSlots.Add(Slot(paIds[t.Id], "speaker_array", $"hung from tower {t.Id}'s outrigger, {PaOut.ToString(CultureInfo.InvariantCulture)} out along its diagonal", pick, yaw,
                extra: new JsonObject
                {
                    ["facing"] = Vec(Forward(yaw)),
                    ["aim_middle"] = Vec(Turn(arrayFacing, yaw)),
                    ["note"] = "position = the pick (the shackle's top); the cabinets hang below it, the J curling down",
                }));
        }

        // Subwoofers on the stage, either side of the DJ, facing the dance floor (west).
        var subDrivers = WriteSub(outDir);
        var subSlots = new JsonArray();
        foreach (var s in Subs)
        {
            var yaw = -MathF.PI / 2f;
            Place("sub", s.Id, new(s.X, StageTop, s.Z), yaw);
            subSlots.Add(Slot(s.Id, "sub", "standing on the stage top", new(s.X, StageTop, s.Z), yaw,
                extra: new JsonObject
                {
                    ["facing"] = Vec(Forward(yaw)), ["drivers"] = SubDrivers(subDrivers, new(s.X, StageTop, s.Z), yaw),
                    ["cabinets"] = new JsonArray(CabinetJson(Cab.StageSub, new Vector3(s.X, StageTop, s.Z) + Turn(new(0f, SubFeet + SubH / 2f, SubD / 2f), yaw), SubW, SubH, yaw)),
                    ["note"] = "position = the middle of its underside. " + DriverNote + " " + CabinetNote,
                }));
        }

        // Lasers, hung under the spans' outer bottom chords.
        Write(outDir, "laser", materials, Laser(out var aperture, out var resting));
        var laserSlots = new JsonArray();
        foreach (var l in Lasers)
        {
            var (at, yaw, on) = OnChord(l.Side, l.Along);
            Place("laser", l.Id, at, yaw);
            laserSlots.Add(Slot(l.Id, "laser", on, at, yaw, extra: new JsonObject
            {
                ["hang_direction"] = Vec(-Vector3.UnitY),
                ["aperture"] = Vec(at + Turn(aperture, yaw)),
                ["resting_direction"] = Vec(Turn(resting, yaw)),
            }));
        }

        // Moving heads: the deck's own fixtures; only their slots here (their base carries its own clamp).
        var headSlots = new JsonArray();
        foreach (var h in Heads)
        {
            var (at, yaw, on) = OnChord(h.Side, h.Along);
            headSlots.Add(Slot(h.Id, "moving_head", on, at, yaw, extra: new JsonObject
            {
                ["hang_direction"] = Vec(-Vector3.UnitY),
                ["note"] = "position = the chord's underside, where MovingHeadModel's base (origin at its clamp) sits",
            }));
        }

        // The speaker wall behind the DJ, after every other piece (TrussModel.SpeakerWall.cs).
        var wallSlots = SpeakerWall(outDir, placements);

        // The atlas.
        var d_ = new byte[AtlasPx * AtlasPx * 4];
        var s_ = new byte[AtlasPx * AtlasPx * 4];
        for (var i = 0; i < Looks.Length; i++)
            Fill(d_, s_, i, Looks[i], BareMetal.Contains((Cell)i) ? Metalness : 0);
        for (var lens = 0; lens <= MovingHeadModel.Hues; lens++)
        {
            var c = MovingHeadModel.LensColour(lens);
            Fill(d_, s_, EdgeCell(lens), (c, 0, 0, 1f));
            Fill(d_, s_, CoreCell(lens), (Mix(c, Color.White, 0.6f), 0, 0, 1f));
        }
        using (var diffuse = FromBytes(d_))
            TexWriter.Save(outDir, "truss_d", diffuse, maxMips: 4);
        using (var specular = FromBytes(s_))
            TexWriter.Save(outDir, "truss_s", specular, maxMips: 4);
        var flat = new byte[4 * 4 * 4];
        for (var i = 0; i < flat.Length; i += 4)
            (flat[i], flat[i + 1], flat[i + 2], flat[i + 3]) = (255, 128, 128, 255);
        using (var n = FromBytes(flat, 4))
            TexWriter.Save(outDir, "flat_n", n, maxMips: 1);

        var header = new JsonObject
        {
            ["frame"] = "house frame of the Mist large house (territory 1376, Light Raiden Mist W29 P2): yalms, +y up, north = -z; mannequin-local = house - (0, 7, -20)",
            ["yaw"] = "rotation about +y, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw): forward = (sin yaw, 0, cos yaw); -pi/2 faces west",
            ["folder"] = Folder, ["prefix"] = Prefix, ["material"] = Material("truss"),
            ["textures"] = new JsonArray(Prefix + "truss_d", Prefix + "flat_n", Prefix + "truss_s"),
            ["wall_material"] = Material("wall"),
            ["wall_textures"] = new JsonArray(Prefix + "wall_d", Prefix + "flat_n", Prefix + "wall_s"),
            ["stage_top"] = StageTop, ["bottom_chord_underside"] = Under, ["truss_top"] = Top,
            ["chord_radius"] = ChordR, ["chord_off_centre_line"] = ChordOff,
            ["centre_lines"] = new JsonObject { ["x_front"] = FrontX, ["x_back"] = BackX, ["z_north"] = NorthZ, ["z_south"] = SouthZ },
            ["dj"] = Vec(Dj), ["dj_facing"] = Vec(-Vector3.UnitX),
        };
        Save(Path.Combine(outDir, "placements.json"), new JsonObject { ["header"] = header.DeepClone(), ["placements"] = placements });
        Save(Path.Combine(outDir, "hang_points.json"), new JsonObject
        {
            ["header"] = header,
            ["moving_heads"] = headSlots, ["lasers"] = laserSlots, ["speaker_arrays"] = paSlots, ["subs"] = subSlots,
            ["speaker_walls"] = wallSlots,
        });
        foreach (var (model, vertices) in Written)
            Console.WriteLine($"{model}.mdl: {vertices} vertices");
        Console.WriteLine("done: " + outDir);
    }

    // ---- where things are

    /// <summary>A side's span centre line (from tower face to tower face, at the box's mid-height) and its outward.</summary>
    static (Vector3 A, Vector3 B, Vector3 Outward) SpanLine(char side)
    {
        float y = Under + Section / 2f, h = Section / 2f;
        return side switch
        {
            'w' => (new(FrontX, y, NorthZ + h), new(FrontX, y, SouthZ - h), -Vector3.UnitX),
            'e' => (new(BackX, y, NorthZ + h), new(BackX, y, SouthZ - h), Vector3.UnitX),
            'n' => (new(FrontX + h, y, NorthZ), new(BackX - h, y, NorthZ), -Vector3.UnitZ),
            _ => (new(FrontX + h, y, SouthZ), new(BackX - h, y, SouthZ), Vector3.UnitZ),
        };
    }

    /// <summary>
    /// A slot under a span's outer bottom chord: `along` is z on the west / east spans, x on the north / south ones.
    /// The fixture faces out of the box.
    /// </summary>
    static (Vector3 At, float Yaw, string On) OnChord(char side, float along)
    {
        var (_, _, o) = SpanLine(side);
        var name = side switch { 'w' => "west (front)", 'e' => "east (back)", 'n' => "north", _ => "south" };
        Vector3 at = side switch
        {
            'w' => new(FrontX - ChordOff, Under, along),
            'e' => new(BackX + ChordOff, Under, along),
            'n' => new(along, Under, NorthZ - ChordOff),
            _ => new(along, Under, SouthZ + ChordOff),
        };
        return (at, MathF.Atan2(o.X, o.Z), $"the {name} span's outer bottom chord, its underside");
    }

    static Vector3 Forward(float yaw) => new(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
    static Vector3 Turn(Vector3 v, float yaw) => Vector3.Transform(v, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw));

    static JsonObject Slot(string id, string kind, string on, Vector3 at, float yaw, JsonObject extra)
    {
        var slot = new JsonObject
        {
            ["id"] = id, ["kind"] = kind, ["on"] = on,
            ["position"] = Vec(at), ["position_mannequin_local"] = Vec(at - Mannequin),
            ["yaw"] = Round(yaw), ["forward"] = Vec(Forward(yaw)), ["tube_radius"] = ChordR, ["present"] = true,
        };
        foreach (var (k, v) in extra.ToList())
        {
            extra.Remove(k);
            slot[k] = v;
        }
        return slot;
    }

    // ---- the models

    /// <summary>A tower: base plate and riser, four uprights, lacing to the bottom chords, the corner block over it.</summary>
    static Mesh Tower()
    {
        var m = new Mesh(0);
        var y0 = StageTop + PlateT * 2;
        Box(m, new(-PlateSide / 2, StageTop, -PlateSide / 2), new(PlateSide / 2, StageTop + PlateT, PlateSide / 2), Uv(Cell.Steel));
        Box(m, new(-0.3f + 0.08f, StageTop + PlateT, -0.3f + 0.08f), new(0.3f - 0.08f, y0, 0.3f - 0.08f), Uv(Cell.Steel));
        foreach (var (sx, sz) in Corners())
        {
            Box(m, new(sx * 0.27f - 0.02f, StageTop + PlateT, sz * 0.27f - 0.02f), new(sx * 0.27f + 0.02f, StageTop + PlateT + 0.006f, sz * 0.27f + 0.02f), Uv(Cell.Steel));
        }
        Vector3 C(float sx, float sz, float y) => new(sx * ChordOff, y, sz * ChordOff);
        foreach (var (sx, sz) in Corners())
            Tube(m, C(sx, sz, y0), C(sx, sz, Top), ChordR, ChordSides, Uv(Cell.Alu), capB: true);
        // Lacing up to the block: Warren diagonals on each face, square frames at both ends.
        var block = Under;
        Lace(m, y => C(-1, -1, y), y => C(1, -1, y), y0 + 0.06f, block, Bay, 0);
        Lace(m, y => C(1, -1, y), y => C(1, 1, y), y0 + 0.06f, block, Bay, 1);
        Lace(m, y => C(1, 1, y), y => C(-1, 1, y), y0 + 0.06f, block, Bay, 0);
        Lace(m, y => C(-1, 1, y), y => C(-1, -1, y), y0 + 0.06f, block, Bay, 1);
        Frame(m, y => C(-1, -1, y), y => C(1, -1, y), y => C(1, 1, y), y => C(-1, 1, y), y0 + 0.06f);
        // The corner block: rings at the span chords' heights, an X on every face.
        foreach (var y in new[] { Under + ChordR, Top - ChordR })
            Frame(m, yy => C(-1, -1, yy), yy => C(1, -1, yy), yy => C(1, 1, yy), yy => C(-1, 1, yy), y, diagonal: false);
        foreach (var ((ax, az), (bx, bz)) in new[] { ((-1f, -1f), (1f, -1f)), ((1f, -1f), (1f, 1f)), ((1f, 1f), (-1f, 1f)), ((-1f, 1f), (-1f, -1f)) })
        {
            Tube(m, C(ax, az, Under + ChordR), C(bx, bz, Top - ChordR), LaceR, LaceSides, Uv(Cell.Alu));
            Tube(m, C(bx, bz, Under + ChordR), C(ax, az, Top - ChordR), LaceR, LaceSides, Uv(Cell.Alu));
        }
        Move(m, new(0, -(StageTop + TowerMid), 0));
        return m;
    }

    static IEnumerable<(float X, float Z)> Corners() => [(-1, -1), (1, -1), (1, 1), (-1, 1)];

    /// <summary>
    /// The part t0..t1 (metres from a) of a span's box truss from a to b: chords, Warren lacing on all four faces,
    /// end frames and couplers at the span's own ends, House coordinates (the LED strips are their own models: Led).
    /// </summary>
    static void SpanPiece(Mesh m, Vector3 a, Vector3 b, Vector3 outward, float t0, float t1, int bays, bool first, bool last)
    {
        var along = Vector3.Normalize(b - a);
        Vector3 P(float t) => a + along * t;
        Vector3 Ch(float so, float sy, float t) => P(t) + outward * (so * ChordOff) + Vector3.UnitY * (sy * ChordOff);
        foreach (var (so, sy) in Corners())
            Tube(m, Ch(so, sy, t0), Ch(so, sy, t1), ChordR, ChordSides, Uv(Cell.Alu));
        float s0 = first ? t0 + 0.08f : t0, s1 = last ? t1 - 0.08f : t1;
        // The four faces' lacing, the pattern turned on alternate faces (as real truss is welded).
        var faces = new (float, float, float, float)[] { (-1, -1, 1, -1), (1, -1, 1, 1), (1, 1, -1, 1), (-1, 1, -1, -1) };
        for (var f = 0; f < faces.Length; f++)
        {
            var (ao, ay, bo, by) = faces[f];
            Lace(m, t => Ch(ao, ay, t), t => Ch(bo, by, t), s0, s1, (s1 - s0) / bays, f % 2, fixedBays: bays);
        }
        if (first)
        {
            Frame(m, t => Ch(-1, -1, t), t => Ch(1, -1, t), t => Ch(1, 1, t), t => Ch(-1, 1, t), s0);
            foreach (var (so, sy) in Corners())
                Coupler(m, Ch(so, sy, t0), along);
        }
        if (last)
        {
            Frame(m, t => Ch(-1, -1, t), t => Ch(1, -1, t), t => Ch(1, 1, t), t => Ch(-1, 1, t), s1);
            foreach (var (so, sy) in Corners())
                Coupler(m, Ch(so, sy, t1), -along);
        }
    }

    /// <summary>A side's LED model name: lens -1 = dark (off), 0 = white, 1.. = hue (lens - 1) x 30 degrees, red first.</summary>
    public static string LedName(char side, int lens) => $"truss_led_{side}_" + (lens < 0 ? "dark" : MovingHeadModel.LensName(lens)["lens_".Length..]);

    /// <summary>
    /// A side's two LED strips, on the outer faces of its audience-side chords (bottom and top), end to end between the
    /// towers: a diffuser strip and a brighter core along its middle. lens -1 = both the dark diffuser. House coordinates.
    /// </summary>
    static Mesh Led(Vector3 a, Vector3 b, Vector3 outward, int lens)
    {
        var m = new Mesh(0);
        var along = Vector3.Normalize(b - a);
        var length = Vector3.Distance(a, b);
        Vector2 edge = lens < 0 ? Uv(Cell.LedDiffuser) : Uv(EdgeCell(lens)), core = lens < 0 ? Uv(Cell.LedDiffuser) : Uv(CoreCell(lens));
        foreach (var sy in new[] { -1f, 1f })
        {
            var c = (a + b) / 2f + outward * (ChordOff + ChordR + 0.003f) + Vector3.UnitY * (sy * ChordOff);
            var half = (length - 0.2f) / 2f;
            OBox(m, c, along, Vector3.UnitY, outward, new(half, 0.009f, 0.0025f), edge);
            OBox(m, c + outward * 0.0015f, along, Vector3.UnitY, outward, new(half, 0.003f, 0.0015f), core);
        }
        return m;
    }

    /// <summary>A conical coupler on a chord's end (a span meeting a tower's corner block), with its pin.</summary>
    static void Coupler(Mesh m, Vector3 end, Vector3 inward)
    {
        Tube(m, end, end + inward * 0.07f, ChordR + 0.007f, ChordSides, Uv(Cell.Steel), capA: true, capB: true);
        var (u, _) = Across(inward);
        Tube(m, end + inward * 0.035f - u * 0.045f, end + inward * 0.035f + u * 0.045f, 0.006f, 8, Uv(Cell.Steel), capA: true, capB: true);
    }

    /// <summary>Warren lacing between two chords, from s0 to s1 in steps of about `bay`.</summary>
    static void Lace(Mesh m, Func<float, Vector3> chordA, Func<float, Vector3> chordB, float s0, float s1, float bay, int phase, int fixedBays = 0)
    {
        var n = fixedBays > 0 ? fixedBays : Math.Max(1, (int)MathF.Round((s1 - s0) / bay));
        for (var k = 0; k < n; k++)
        {
            float u0 = s0 + (s1 - s0) * k / n, u1 = s0 + (s1 - s0) * (k + 1) / n;
            if ((k + phase) % 2 == 0)
                Tube(m, chordA(u0), chordB(u1), LaceR, LaceSides, Uv(Cell.Alu));
            else
                Tube(m, chordB(u0), chordA(u1), LaceR, LaceSides, Uv(Cell.Alu));
        }
    }

    /// <summary>A square frame across the truss at s: four rungs between the chords, and one diagonal.</summary>
    static void Frame(Mesh m, Func<float, Vector3> a, Func<float, Vector3> b, Func<float, Vector3> c, Func<float, Vector3> d, float s, bool diagonal = true)
    {
        Tube(m, a(s), b(s), LaceR, LaceSides, Uv(Cell.Alu));
        Tube(m, b(s), c(s), LaceR, LaceSides, Uv(Cell.Alu));
        Tube(m, c(s), d(s), LaceR, LaceSides, Uv(Cell.Alu));
        Tube(m, d(s), a(s), LaceR, LaceSides, Uv(Cell.Alu));
        if (diagonal)
            Tube(m, a(s), c(s), LaceR, LaceSides, Uv(Cell.Alu));
    }

    /// <summary>
    /// The outrigger, facing +z (out along the tower's diagonal), origin at the tower's centre on the truss top: a steel
    /// box-section cantilever clamped to the outer corner chord, a knee brace down to the upright, the chain hoist at its
    /// end and its chain down to the array's pick.
    /// </summary>
    static Mesh Outrigger()
    {
        var m = new Mesh(0);
        var corner = ChordOff * MathF.Sqrt(2f);               // the outer corner chord's axis, along +z
        float y = BeamY, end = PaOut + 0.1f;
        Box(m, new(-BeamHalf, y - BeamHalf, corner - 0.02f), new(BeamHalf, y + BeamHalf, end), Uv(Cell.Black));
        Box(m, new(-BeamHalf - 0.004f, y - BeamHalf - 0.004f, end - 0.004f), new(BeamHalf + 0.004f, y + BeamHalf + 0.004f, end), Uv(Cell.Steel));
        // Two half-couplers round the corner chord (one at the beam, one at the brace's foot).
        var braceFoot = Under - 0.6f - Top;
        foreach (var cy in new[] { y, braceFoot })
        {
            Tube(m, new(0, cy - 0.04f, corner), new(0, cy + 0.04f, corner), ChordR + 0.012f, ChordSides, Uv(Cell.Steel), capA: true, capB: true);
            Box(m, new(-0.02f, cy - 0.03f, corner + ChordR + 0.008f), new(0.02f, cy + 0.03f, corner + ChordR + 0.05f), Uv(Cell.Steel));
        }
        Tube(m, new(0, braceFoot, corner + ChordR + 0.04f), new(0, y - BeamHalf, PaOut - 0.2f), 0.02f, 10, Uv(Cell.Black), capA: true, capB: true);
        // The hoist under the beam's end: hanger plate, motor body with its gearbox and control box, hook block, chain.
        float z = PaOut;
        Box(m, new(-0.04f, y - BeamHalf - 0.04f, z - 0.05f), new(0.04f, y - BeamHalf, z + 0.05f), Uv(Cell.Steel));
        float motorTop = y - BeamHalf - 0.04f, motorBottom = motorTop - 0.30f;
        Tube(m, new(-0.12f, motorTop - 0.13f, z), new(0.12f, motorTop - 0.13f, z), 0.105f, 20, Uv(Cell.Black), capA: true, capB: true);
        Box(m, new(-0.11f, motorTop - 0.28f, z - 0.09f), new(0.11f, motorTop - 0.20f, z + 0.09f), Uv(Cell.Black));
        Box(m, new(0.12f, motorTop - 0.22f, z - 0.06f), new(0.20f, motorTop - 0.06f, z + 0.06f), Uv(Cell.Black));
        Box(m, new(0.2f, motorTop - 0.16f, z - 0.01f), new(0.203f, motorTop - 0.14f, z + 0.01f), Uv(Cell.LedCyan));
        Tube(m, new(0, motorTop - 0.28f, z), new(0, motorBottom, z), 0.03f, 10, Uv(Cell.Steel), capB: true);
        var pick = -PickDrop;
        Chain(m, new(0, motorBottom, z), new(0, pick, z));
        Tube(m, new(-0.025f, pick + 0.01f, z), new(0.025f, pick + 0.01f, z), 0.012f, 8, Uv(Cell.Galv), capA: true, capB: true);
        // The chain's slack in its bag, hanging beside the motor.
        Tube(m, new(-0.16f, motorTop - 0.26f, z), new(-0.16f, motorTop - 0.52f, z), 0.07f, 12, Uv(Cell.Black), capB: true);
        return m;
    }

    /// <summary>A short chain: alternating flat links, galvanised.</summary>
    static void Chain(Mesh m, Vector3 top, Vector3 bottom)
    {
        var length = Vector3.Distance(top, bottom);
        const float link = 0.035f;
        var n = Math.Max(1, (int)(length / link));
        for (var k = 0; k < n; k++)
        {
            var c = Vector3.Lerp(top, bottom, (k + 0.5f) / n);
            var across = k % 2 == 0 ? Vector3.UnitX : Vector3.UnitZ;
            OBox(m, c, Vector3.UnitY, across, Vector3.Cross(Vector3.UnitY, across), new(length / n / 2 + 0.004f, 0.009f, 0.003f), Uv(Cell.Galv));
        }
    }

    /// <summary>
    /// The line array, facing +z, origin at the pick (the shackle's top): the bumper, then six cabinets, each hinged on
    /// the one above's front bottom edge, splayed down a little more each (a J). `aim` = where the middle cabinet faces.
    /// </summary>
    static Mesh Array_(out Vector3 aim)
    {
        var m = new Mesh(0);
        // Shackle and bumper.
        Tube(m, new(0, 0, 0), new(0, BumperTop, 0), 0.012f, 8, Uv(Cell.Galv), capA: true);
        Tube(m, new(-0.03f, BumperTop + 0.015f, 0), new(0.03f, BumperTop + 0.015f, 0), 0.01f, 8, Uv(Cell.Galv), capA: true, capB: true);
        float back = BumperFront - 0.62f;
        Box(m, new(-0.58f, BumperTop - BumperT, back), new(0.58f, BumperTop, BumperFront), Uv(Cell.Black));
        Box(m, new(-0.5f, BumperTop - BumperT + 0.01f, back + 0.06f), new(0.5f, BumperTop + 0.002f, BumperFront - 0.06f), Uv(Cell.Steel));
        var hinge = new Vector3(0, BumperTop - BumperT, BumperFront);
        var tilt = 0f;
        aim = Vector3.UnitZ;
        for (var k = 0; k < Splay.Length; k++)
        {
            tilt += Splay[k] * MathF.PI / 180f;
            var f = new Vector3(0, -MathF.Sin(tilt), MathF.Cos(tilt));   // the cabinet's front, tilted down
            var u = new Vector3(0, MathF.Cos(tilt), MathF.Sin(tilt));    // its up
            Vector3 L(float x, float y, float z) => hinge + Vector3.UnitX * x + u * y + f * z;
            // The body: a trapezoid in plan, front wider.
            Hexa(m, [L(-CabW / 2, 0, 0), L(CabW / 2, 0, 0), L(CabW / 2, -CabH, 0), L(-CabW / 2, -CabH, 0),
                     L(-CabWBack / 2, 0, -CabD), L(CabWBack / 2, 0, -CabD), L(CabWBack / 2, -CabH, -CabD), L(-CabWBack / 2, -CabH, -CabD)], Uv(Cell.Cabinet));
            // The grille, a little proud of the front, inside a frame.
            Hexa(m, [L(-CabW / 2 + 0.025f, -0.02f, 0.004f), L(CabW / 2 - 0.025f, -0.02f, 0.004f), L(CabW / 2 - 0.025f, -CabH + 0.02f, 0.004f), L(-CabW / 2 + 0.025f, -CabH + 0.02f, 0.004f),
                     L(-CabW / 2 + 0.025f, -0.02f, -0.002f), L(CabW / 2 - 0.025f, -0.02f, -0.002f), L(CabW / 2 - 0.025f, -CabH + 0.02f, -0.002f), L(-CabW / 2 + 0.025f, -CabH + 0.02f, -0.002f)], Uv(Cell.Grille));
            // Front rigging plates down both front corners, and a status LED on the back.
            foreach (var sx in new[] { -1f, 1f })
                Hexa(m, [L(sx * (CabW / 2 - 0.004f), 0.015f, -0.005f), L(sx * (CabW / 2 + 0.008f), 0.015f, -0.005f), L(sx * (CabW / 2 + 0.008f), -CabH - 0.015f, -0.005f), L(sx * (CabW / 2 - 0.004f), -CabH - 0.015f, -0.005f),
                         L(sx * (CabW / 2 - 0.012f), 0.015f, -0.04f), L(sx * (CabW / 2), 0.015f, -0.04f), L(sx * (CabW / 2), -CabH - 0.015f, -0.04f), L(sx * (CabW / 2 - 0.012f), -CabH - 0.015f, -0.04f)], Uv(Cell.Steel));
            Hexa(m, [L(-0.03f, -0.05f, -CabD - 0.004f), L(0.03f, -0.05f, -CabD - 0.004f), L(0.03f, -0.065f, -CabD - 0.004f), L(-0.03f, -0.065f, -CabD - 0.004f),
                     L(-0.03f, -0.05f, -CabD + 0.002f), L(0.03f, -0.05f, -CabD + 0.002f), L(0.03f, -0.065f, -CabD + 0.002f), L(-0.03f, -0.065f, -CabD + 0.002f)], Uv(Cell.LedCyan));
            if (k == Splay.Length / 2)
                aim = f;
            hinge = L(0, -CabH, 0);
        }
        return m;
    }

    /// <summary>
    /// The laser, facing +z, origin at its clamp's top (the chord's underside): clamp plate and bolt, a bracket, the
    /// housing tilted down LaserTiltDeg with a dark window in its front and a status light at the back. `aperture` is
    /// the window's middle, `resting` the way the beam leaves it.
    /// </summary>
    static Mesh Laser(out Vector3 aperture, out Vector3 resting)
    {
        var m = new Mesh(0);
        Box(m, new(-0.045f, -0.03f, -0.065f), new(0.045f, 0f, 0.065f), Uv(Cell.Steel));
        Tube(m, new(0, -0.03f, 0), new(0, -0.07f, 0), 0.014f, 12, Uv(Cell.Steel));
        Box(m, new(-LaserW / 2 - 0.02f, -0.085f, -0.03f), new(LaserW / 2 + 0.02f, -0.07f, 0.03f), Uv(Cell.Black));
        foreach (var sx in new[] { -1f, 1f })
            Box(m, new(sx * (LaserW / 2 + 0.01f) - 0.01f, -LaserDrop - 0.02f, -0.03f), new(sx * (LaserW / 2 + 0.01f) + 0.01f, -0.07f, 0.03f), Uv(Cell.Black));
        var t = LaserTiltDeg * MathF.PI / 180f;
        var f = new Vector3(0, -MathF.Sin(t), MathF.Cos(t));
        var u = new Vector3(0, MathF.Cos(t), MathF.Sin(t));
        var c = new Vector3(0, -LaserDrop, 0);
        OBox(m, c, Vector3.UnitX, u, f, new(LaserW / 2, LaserH / 2, LaserD / 2), Uv(Cell.Black));
        for (var k = 0; k < 5; k++)                                       // cooling fins on top
            OBox(m, c + u * (LaserH / 2 + 0.008f) + f * (-0.12f + k * 0.06f), Vector3.UnitX, u, f, new(LaserW / 2 - 0.02f, 0.008f, 0.006f), Uv(Cell.Steel));
        aperture = c + f * (LaserD / 2 + 0.002f);
        OBox(m, aperture - f * 0.001f, Vector3.UnitX, u, f, new(0.05f, 0.025f, 0.0015f), Uv(Cell.Glass));
        OBox(m, c - f * (LaserD / 2 + 0.001f) + u * 0.03f, Vector3.UnitX, u, f, new(0.015f, 0.006f, 0.0015f), Uv(Cell.LedCyan));
        resting = f;
        return m;
    }

    // ---- writing

    static void Write(string outDir, string name, string[] materials, Mesh mesh)
    {
        if (mesh.V.Count > 65535)
            throw new InvalidDataException($"{name} has {mesh.V.Count} vertices: more than a mesh holds.");
        MdlWriter.Write(Path.Combine(outDir, name + ".mdl"), materials, [mesh]);
        ObjWriter.Write(Path.Combine(outDir, "build", name + ".obj"), [mesh]);
        Written.Add((name, mesh.V.Count));
    }

    static void Move(Mesh m, Vector3 by)
    {
        foreach (var v in m.V)
            (v[0], v[1], v[2]) = (v[0] + by.X, v[1] + by.Y, v[2] + by.Z);
    }

    static float Round(float x) => MathF.Round(x, 5);
    static JsonArray Vec(Vector3 v) => new(Round(v.X), Round(v.Y), Round(v.Z));

    static void Save(string path, JsonNode node)
        => File.WriteAllText(path, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");

    // ---- shapes (as MovingHeadModel's, plus a turned box and a hexahedron)

    /// <summary>An axis-aligned box, every face outward.</summary>
    static void Box(Mesh m, Vector3 lo, Vector3 hi, Vector2 uv)
        => OBox(m, (lo + hi) / 2, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, (hi - lo) / 2, uv);

    /// <summary>A box turned onto three axes (unit, at right angles), half its size along each.</summary>
    static void OBox(Mesh m, Vector3 c, Vector3 ax, Vector3 ay, Vector3 az, Vector3 half, Vector2 uv)
    {
        Vector3 P(float x, float y, float z) => c + ax * (x * half.X) + ay * (y * half.Y) + az * (z * half.Z);
        Hexa(m, [P(-1, 1, 1), P(1, 1, 1), P(1, -1, 1), P(-1, -1, 1), P(-1, 1, -1), P(1, 1, -1), P(1, -1, -1), P(-1, -1, -1)], uv);
    }

    /// <summary>
    /// A convex solid of eight corners: the front face 0-1-2-3 and the back face 4-5-6-7, corner k of the back behind
    /// corner k of the front. Each face flat, its normal away from the solid's middle.
    /// </summary>
    static void Hexa(Mesh m, Vector3[] p, Vector2 uv)
    {
        var middle = p.Aggregate(Vector3.Zero, (s, q) => s + q) / 8f;
        int[][] faces = [[0, 1, 2, 3], [5, 4, 7, 6], [4, 5, 1, 0], [3, 2, 6, 7], [4, 0, 3, 7], [1, 5, 6, 2]];
        foreach (var f in faces)
        {
            var n = Vector3.Cross(p[f[1]] - p[f[0]], p[f[2]] - p[f[0]]);
            if (n.LengthSquared() < 1e-14f)
                n = Vector3.Cross(p[f[2]] - p[f[0]], p[f[3]] - p[f[0]]);
            var centre = (p[f[0]] + p[f[1]] + p[f[2]] + p[f[3]]) / 4f;
            if (Vector3.Dot(n, centre - middle) < 0)
                n = -n;
            m.Quad(m.Add(p[f[0]], n, uv), m.Add(p[f[1]], n, uv), m.Add(p[f[2]], n, uv), m.Add(p[f[3]], n, uv));
        }
    }

    /// <summary>Two unit vectors at right angles to an axis and to each other.</summary>
    static (Vector3 U, Vector3 V) Across(Vector3 axis)
    {
        var u = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
        return (u, Vector3.Cross(axis, u));
    }

    /// <summary>A round tube from a to b, with flat ends where asked.</summary>
    static void Tube(Mesh m, Vector3 a, Vector3 b, float radius, int sides, Vector2 uv, bool capA = false, bool capB = false)
    {
        var axis = Vector3.Normalize(b - a);
        var (u, v) = Across(axis);
        for (var i = 0; i < sides; i++)
        {
            float t0 = MathF.Tau * i / sides, t1 = MathF.Tau * (i + 1) / sides;
            Vector3 r0 = u * MathF.Cos(t0) + v * MathF.Sin(t0), r1 = u * MathF.Cos(t1) + v * MathF.Sin(t1);
            m.Quad(m.Add(a + r0 * radius, r0, uv), m.Add(a + r1 * radius, r1, uv), m.Add(b + r1 * radius, r1, uv), m.Add(b + r0 * radius, r0, uv));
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

    // ---- paint (as MovingHeadModel's: bytes written directly, never through GDI+ drawing)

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

    static Color Mix(Color a, Color b, float t)
        => Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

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
}
