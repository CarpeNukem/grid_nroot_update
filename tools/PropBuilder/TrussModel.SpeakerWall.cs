// The speaker wall behind the DJ (the owner, 2026-12-11: "yes, ask VFX to build the speaker wall (in gear shaders, so
// got light on them)", "make them separately toggleable also?"). A stage version of the Grid DJ mod's small speaker
// wall: five stacks standing on the stage between the back towers, in the back screen's place, each its own piece
// (WALL1 .. WALL5, north to south: the dance floor's left to right) that the deck shows or hides on its own. Subs on
// the floor, mids and horns over them, stepping up to an LED panel in the middle stack, whose top meets the back
// screen's (the owner picked "Tall stacks on stage": the stage hides its own top from the floor below about y 27.2 at
// the back of the floor and 28.4 at the front, so the floor sees the stacks' upper halves, the stage all of them).
//
//   speaker_wall_outer.mdl   WALL1, WALL5  1.0 wide, 3.38 tall: two 18" subs, two 12" under a horn, two 10", a wide horn
//   speaker_wall_inner.mdl   WALL2, WALL4  1.0 wide, 3.76 tall: two 18" subs, a 15" under a horn, three 8", six 5"
//   speaker_wall_centre.mdl  WALL3         1.6 wide, 4.08 tall: two double-18" subs, five 6.5", the LED panel
//
// Each stack faces its local +z with its origin at its own middle (the centre of its box, as a tower's: MdlWriter
// writes half-float positions, and a 4 m model measured from its foot would put its top on a 4 mm grid). The deck
// turns it by its yaw (-pi/2: west, towards the floor). Each stack is symmetric, so one model serves both ends.
//
// Its own material, wall (wall_d, flat_n, wall_s; flat_n is the truss's own): bg.shpk, lit by the game's lights as the
// truss and the furniture under a housing lamp are. Specular as the truss's: R specular, G ROUGHNESS, B METALNESS,
// A glow, and A is 0 everywhere: nothing on the wall glows or pulses on its own, and the LED panel is dark for the deck
// to draw on.
//
// The cones pump (the owner, 2026-12-11, of the deck's first rings: "them rims look silly... DJ mod had some subwoofers
// also... and nicer effects"; the DJ Carpe wall's cones pumped toward the audience on the kick). A driver's cone and
// dust cap are their own model, one per kind, speaker_cone_<kind>.mdl:
//   - its origin is the driver's middle on the baffle, facing +z;
//   - the deck stands one on every driver and pushes it out along its facing, up to Travel;
//   - a rubber skirt behind its rim reaches back past the surround, so no gap opens even at full travel.
// The cabinet keeps the flange, the bolts and the surround, and a dark disc behind each hole, so a hole without its
// cone never shows through the box.
using System.Drawing;
using System.Numerics;
using System.Text.Json.Nodes;

public static partial class TrussModel
{
    // ---- where the wall stands, house frame
    const float WallFloor = 25.875f;      // the stage top under the wall, as the venue model has it (the overlay over it is 25.885)
    const float WallBack = 14.42f;        // the stacks' backs: 0.03 inside the stage's east face (x 14.45)
    const float WallDepth = 0.62f;        // so their fronts stand at x 13.80, 0.105 behind the back heads' (MH5, MH6) full swing
    const float WallGap = 0.004f;         // each stack stands this far inside its column: 8 mm between neighbours
    const float WallYaw = -MathF.PI / 2f;

    // ---- a cabinet
    const float CabBevel = 0.012f;        // every edge
    const float CabFrame = 0.035f;        // the front frame round the recessed baffle
    const float CabLip = 0.018f;          // how far the baffle sits behind the frame
    const float CabFeet = 0.02f;          // rubber feet under the bottom cabinet (clear of the stage's overlay)
    const float CornerCap = 0.05f, CornerProud = 0.003f;   // steel corner protectors
    const float FlangeWidth = 0.016f;     // a driver's steel flange round its surround
    const float DrawClear = 0.006f;       // what the deck draws on a baffle or the LED panel goes at least this far in front

    // ---- the LED panel: LedCols x LedRows pixels LedPitch apart, louvres over each row
    const int LedCols = 32, LedRows = 45;
    const float LedPitch = 0.0465f;
    static float LedW => LedCols * LedPitch;
    static float LedH => LedRows * LedPitch;

    enum Cab { Sub18, Sub18Twin, TwoWay12, Twin10, WideHorn, TwoWay15, Triple8, Six5, Bar6, Led, StageSub }

    static readonly (string Name, float Width, Cab[] Cabinets)[] WallModels =
    [
        ("speaker_wall_outer", 1.0f, [Cab.Sub18, Cab.Sub18, Cab.TwoWay12, Cab.Twin10, Cab.WideHorn]),
        ("speaker_wall_inner", 1.0f, [Cab.Sub18, Cab.Sub18, Cab.TwoWay15, Cab.Triple8, Cab.Six5]),
        ("speaker_wall_centre", 1.6f, [Cab.Sub18Twin, Cab.Sub18Twin, Cab.Bar6, Cab.Led]),
    ];

    // North to south, side by side: 5.6 wide in all, centred on the DJ's line (z 2.0) as the back screen was. 1.2 stays
    // free at the north end (z -2.0 .. -0.8), where the back walkway's stairs (x 14.45 .. 17.68, z -2 .. 2) come up.
    static readonly (string Id, int Model, float Z)[] WallStacks =
        [("WALL1", 0, -0.3f), ("WALL2", 1, 0.7f), ("WALL3", 2, 2.0f), ("WALL4", 1, 3.3f), ("WALL5", 0, 4.3f)];

    // A driver: its surround's outer radius, its cone's (the surround's inner), its dust cap's, how deep the cone goes
    // behind the baffle, sides round, bolts in its flange, and how far its cone may pump out (about 0.15 of the radius:
    // the DJ wall's 0.06 on its bigger woofers).
    static readonly Dictionary<string, (float R, float Cone, float Cap, float Depth, int Sides, int Bolts, float Travel)> Drivers = new()
    {
        ["sub_18"] = (0.232f, 0.200f, 0.075f, 0.085f, 48, 8, 0.035f),
        ["woofer_15"] = (0.190f, 0.163f, 0.062f, 0.070f, 48, 8, 0.0285f),
        ["mid_12"] = (0.152f, 0.130f, 0.050f, 0.055f, 40, 6, 0.023f),
        ["mid_10"] = (0.127f, 0.108f, 0.042f, 0.045f, 40, 6, 0.019f),
        ["mid_8"] = (0.101f, 0.086f, 0.034f, 0.036f, 32, 6, 0.015f),
        ["mid_6"] = (0.082f, 0.069f, 0.028f, 0.030f, 32, 4, 0.012f),
        ["high_5"] = (0.064f, 0.053f, 0.024f, 0.022f, 24, 4, 0.0095f),
    };
    const float SkirtSpare = 0.006f;      // the skirt reaches this much further back than the cone's travel
    const float RippleOut = 1.6f;         // a ripple's middle grows to this x the driver's radius (the DJ wall's lesson)
    const float RippleBand = 1.18f;       // stage_ripple's light ends at this x its scale
    const float RippleClear = 0.005f;     // and stops this short of the nearest other driver's flange
    static string ConeModel(string kind) => "speaker_cone_" + kind;

    enum CutKind { Driver, Port, Horn, Slot }

    /// <summary>
    /// A hole in a baffle and what fills it, x across from the cabinet's middle, y up from its bottom: a driver or a
    /// round port in a square tile W wide, or a horn's or a slot port's mouth, W x H.
    /// </summary>
    readonly record struct Cut(CutKind Kind, float X, float Y, float W, float H, string Driver = "", float R = 0f);

    static Cut Drv(string kind, float x, float y, float half) => new(CutKind.Driver, x, y, 2 * half, 2 * half, kind, Drivers[kind].R);
    static Cut RoundPort(float x, float y, float r, float half) => new(CutKind.Port, x, y, 2 * half, 2 * half, "", r);
    static Cut HornMouth(float x, float y, float w, float h) => new(CutKind.Horn, x, y, w, h);
    static Cut SlotPort(float x, float y, float w, float h) => new(CutKind.Slot, x, y, w, h);

    /// <summary>A cabinet's height and the holes in its baffle (whose opening is CabBevel + CabFrame inside its edges).</summary>
    static (float Height, Cut[] Cuts) Layout(Cab cab) => cab switch
    {
        Cab.Sub18 => (0.70f, [Drv("sub_18", 0f, 0.35f, 0.26f), SlotPort(-0.375f, 0.35f, 0.06f, 0.44f), SlotPort(0.375f, 0.35f, 0.06f, 0.44f)]),
        Cab.Sub18Twin => (0.70f, [Drv("sub_18", -0.40f, 0.35f, 0.26f), Drv("sub_18", 0.40f, 0.35f, 0.26f), SlotPort(0f, 0.35f, 0.10f, 0.44f)]),
        Cab.TwoWay12 => (0.96f, [Drv("mid_12", -0.235f, 0.34f, 0.18f), Drv("mid_12", 0.235f, 0.34f, 0.18f), HornMouth(0f, 0.74f, 0.80f, 0.26f)]),
        Cab.Twin10 => (0.60f, [Drv("mid_10", -0.235f, 0.30f, 0.155f), Drv("mid_10", 0.235f, 0.30f, 0.155f)]),
        Cab.WideHorn => (0.40f, [HornMouth(0f, 0.20f, 0.84f, 0.27f)]),
        Cab.TwoWay15 => (1.00f, [Drv("woofer_15", 0f, 0.36f, 0.22f), RoundPort(-0.36f, 0.36f, 0.042f, 0.06f), RoundPort(0.36f, 0.36f, 0.042f, 0.06f), HornMouth(0f, 0.78f, 0.74f, 0.24f)]),
        Cab.Triple8 => (0.64f, [Drv("mid_8", -0.31f, 0.32f, 0.13f), Drv("mid_8", 0f, 0.32f, 0.13f), Drv("mid_8", 0.31f, 0.32f, 0.13f)]),
        Cab.Six5 => (0.70f, [.. new[] { 0.22f, 0.48f }.SelectMany(y => new[] { -0.29f, 0f, 0.29f }.Select(x => Drv("high_5", x, y, 0.10f)))]),
        Cab.Bar6 => (0.44f, [.. new[] { -0.6f, -0.3f, 0f, 0.3f, 0.6f }.Select(x => Drv("mid_6", x, 0.22f, 0.12f))]),
        Cab.StageSub => (SubH, [Drv("sub_18", -0.28f, SubH / 2, 0.26f), Drv("sub_18", 0.28f, SubH / 2, 0.26f)]),
        _ => (2.22f, []),
    };

    /// <summary>A driver as the deck needs it: kind, its middle on the baffle (model frame), its tile's free half-width.</summary>
    readonly record struct WallDriver(string Kind, Vector3 Middle, float Free);

    // ---- the atlas: 512 x 512. Solid cells (32 px) in the top-left quarter, the cone strip under them, the LED face on
    // the right.
    const int WallPx = 512, WallCellPx = 32, WallPerRow = 8;
    const int ConeX = 0, ConeY = 256, ConeH = 128, ConePad = 8, ConePeriod = 240;   // u wraps every ConePeriod px from ConePad
    const int LedX = 256, LedY = 0, LedPx = 8;

    enum WallCell { Cabinet, Baffle, Steel, Black, Rubber, Surround, DustCap, Horn, Throat, Port, PortBack, LedFin }

    /// <summary>Colour, specular strength, gloss (0 matt, 255 glass), metalness, in WallCell order. No glow.</summary>
    static readonly (Color Colour, int Specular, int Gloss, int Metal)[] WallLooks =
    [
        (Color.FromArgb(28, 28, 31), 70, 90, 0),        // Cabinet: black textured paint, with some sheen for the rig's lights to catch
        (Color.FromArgb(18, 18, 20), 40, 55, 0),        // Baffle: matt black
        (Color.FromArgb(152, 154, 160), 240, 195, 245), // Steel: corner protectors, handles, bolts (the truss's steel)
        (Color.FromArgb(20, 20, 23), 90, 115, 0),       // Black: powder-coated steel, the drivers' and horns' flanges
        (Color.FromArgb(10, 10, 10), 10, 0, 0),         // Rubber: feet
        (Color.FromArgb(16, 16, 17), 60, 120, 0),       // Surround: a rubber roll with a sheen
        (Color.FromArgb(24, 24, 27), 150, 185, 0),      // DustCap: glossy
        (Color.FromArgb(18, 18, 20), 120, 165, 0),      // Horn: smooth moulded plastic
        (Color.FromArgb(70, 72, 76), 200, 170, 245),    // Throat: a compression driver's phase plug, bare aluminium
        (Color.FromArgb(9, 9, 10), 20, 20, 0),          // Port: inside a port
        (Color.FromArgb(3, 3, 3), 0, 0, 0),             // PortBack: the dark at its end
        (Color.FromArgb(12, 12, 14), 40, 60, 0),        // LedFin: the LED panel's louvres
    ];

    static Vector2 WUv(WallCell cell)
        => new(((int)cell % WallPerRow + 0.5f) * WallCellPx / WallPx, ((int)cell / WallPerRow + 0.5f) * WallCellPx / WallPx);

    /// <summary>
    /// Builds the wall's three models and its textures, adds its five stacks to placements (after every other piece) and
    /// returns their slots for hang_points.json.
    /// </summary>
    static JsonArray SpeakerWall(string outDir, JsonArray placements)
    {
        string[] materials = [Material("wall")];
        var built = new List<(float Height, List<WallDriver> Drivers, (Vector3 Middle, float W, float H)? Led)>();
        for (var i = 0; i < WallModels.Length; i++)
        {
            var mesh = WallStack(i, out var height, out var drivers, out var led);
            Write(outDir, WallModels[i].Name, materials, mesh);
            built.Add((height, drivers, led));
        }

        foreach (var kind in Drivers.Keys)
            Write(outDir, ConeModel(kind), materials, ConeMesh(kind));

        var slots = new JsonArray();
        var facing = Forward(WallYaw);
        var onFace = new List<(JsonObject Json, Vector3 Middle, string Kind)>();
        foreach (var s in WallStacks)
        {
            var (name, width, _) = WallModels[s.Model];
            var (height, drivers, led) = built[s.Model];
            var w = width - 2 * WallGap;
            var at = new Vector3(WallBack - WallDepth / 2f, WallFloor + height / 2f, s.Z);
            Vector3 House(Vector3 local) => at + Turn(local, WallYaw);
            placements.Add(new JsonObject
            {
                ["model"] = name + ".mdl", ["id"] = s.Id, ["position"] = Vec(at), ["yaw"] = Round(WallYaw), ["forward"] = Vec(facing),
            });

            var driverList = new JsonArray();
            foreach (var d in drivers)
            {
                var j = DriverJson(d, House(d.Middle), facing);
                driverList.Add(j);
                onFace.Add((j, House(d.Middle), d.Kind));
            }
            var cabinets = new JsonArray();
            var horns = new JsonArray();
            var y = -height / 2f + CabFeet;
            foreach (var cab in WallModels[s.Model].Cabinets)
            {
                var (h, cuts) = Layout(cab);
                cabinets.Add(CabinetJson(cab, House(new(0f, y + h / 2f, WallDepth / 2f)), w, h, WallYaw));
                foreach (var c in cuts.Where(c => c.Kind == CutKind.Horn))
                    horns.Add(HornJson(cab, House(new(c.X, y + c.Y, WallDepth / 2f - CabLip)), c.W, c.H, WallYaw));
                y += h;
            }
            var size3 = new JsonArray(Round(w), Round(height), Round(WallDepth));
            var extra = new JsonObject
            {
                ["facing"] = Vec(facing),
                ["model"] = name + ".mdl",
                ["size"] = size3,
                ["underside_middle"] = Vec(at with { Y = WallFloor }),
                ["face"] = new JsonObject
                {
                    ["middle"] = Vec(House(new(0f, 0f, WallDepth / 2f))), ["facing"] = Vec(facing),
                    ["width"] = Round(w), ["height"] = Round(height),
                },
                ["drivers"] = driverList,
                ["cabinets"] = cabinets,
                ["horns"] = horns,
                ["box"] = new JsonObject { ["centre"] = Vec(at), ["size"] = size3.DeepClone(), ["yaw"] = Round(WallYaw) },
            };
            if (led is { } l)
                extra["led_panel"] = new JsonObject
                {
                    ["middle"] = Vec(House(l.Middle)), ["across"] = Vec(Turn(Vector3.UnitX, WallYaw)), ["up"] = Vec(Vector3.UnitY),
                    ["facing"] = Vec(facing), ["width"] = Round(l.W), ["height"] = Round(l.H),
                    ["columns"] = LedCols, ["rows"] = LedRows, ["pitch"] = LedPitch, ["draw_out"] = DrawClear,
                };
            extra["note"] = "position = the middle of the stack (its box's centre). " + DriverNote + " Draw at least draw_out (0.006) " +
                            "in front of a baffle or the LED panel. face = the front's middle, for the waves. " + CabinetNote + " " + HornNote;
            slots.Add(Slot(s.Id, "speaker_wall", "standing on the stage top behind the DJ, in the back screen's place", at, WallYaw, extra));
        }

        LimitRipples(onFace);
        WallTextures(outDir);
        return slots;
    }

    const string DriverNote = "A driver's middle is on its baffle; its surround reaches radius, its steel flange flange_radius, and the baffle is " +
        "free to free_radius (a square tile). Its cone (cone_model, origin at the middle, facing as the driver) pumps out along facing by at " +
        "most travel. stage_ring's scale = ring_radius (its core over the flange); stage_ripple grows from ring_radius to ripple_radius.";

    const string CabinetNote = "A cabinet's front: middle = the middle of its front frame's face, across and up its sides' directions. " +
        "The frame runs frame in from every edge round the recessed baffle; steel corner caps corner square stand proud of it. " +
        "Draw at least draw_out (0.006) in front.";

    /// <summary>
    /// A cabinet's front for hang_points.json (the owner, 2026-12-11: "add the neon outlines round the cabinets too"):
    /// the middle of its front frame, its size and directions, so the deck can draw round it.
    /// </summary>
    static JsonObject CabinetJson(Cab cab, Vector3 middle, float width, float height, float yaw) => new()
    {
        ["kind"] = cab.ToString(), ["middle"] = Vec(middle), ["across"] = Vec(Turn(Vector3.UnitX, yaw)), ["up"] = Vec(Vector3.UnitY),
        ["facing"] = Vec(Forward(yaw)), ["width"] = Round(width), ["height"] = Round(height),
        ["frame"] = Round(CabBevel + CabFrame), ["corner"] = Round(CornerCap), ["proud"] = Round(CornerProud), ["draw_out"] = DrawClear,
    };

    const string HornNote = "A horn: mouth = the middle of its mouth on the baffle, width x height, across and up its sides' directions; it " +
        "runs depth back along -facing to a throat throat_width x throat_height; at s of the way from the throat (0) to the mouth (1), s " +
        "linear in depth, its width and height are throat + (mouth - throat) s^flare_power. Its flange runs flange round the mouth, " +
        "flange_proud in front. Its light: effect, placed at mouth and turned as the stack (its +z along facing), scale 1.";

    /// <summary>
    /// A horn for hang_points.json (the owner, 2026-12-11, of the Grid DJ wall: "in Grid DJ there was nice lighting on those
    /// subwoofers"): its mouth, size and shape, and the effect that lights it.
    /// </summary>
    static JsonObject HornJson(Cab cab, Vector3 mouth, float width, float height, float yaw) => new()
    {
        ["kind"] = cab.ToString(), ["mouth"] = Vec(mouth), ["across"] = Vec(Turn(Vector3.UnitX, yaw)), ["up"] = Vec(Vector3.UnitY),
        ["facing"] = Vec(Forward(yaw)), ["width"] = Round(width), ["height"] = Round(height), ["depth"] = Round(HornDepth),
        ["throat_width"] = Round(HornThroatW), ["throat_height"] = Round(HornThroatH), ["flare_power"] = 2,
        ["flange"] = Round(HornFlange), ["flange_proud"] = Round(HornFlangeProud),
        ["effect"] = HornEffect(cab),
    };

    /// <summary>A horn's light, one effect for each horn shape (its throat is the same size in all, so one can't be scaled to another).</summary>
    static string HornEffect(Cab cab) => "vfx/gridstage/stage_horn_" + cab.ToString().ToLowerInvariant() + ".avfx";

    /// <summary>A driver for hang_points.json: where it is, its sizes, its cone and its rings.</summary>
    static JsonObject DriverJson(WallDriver d, Vector3 middle, Vector3 facing)
    {
        var size = Drivers[d.Kind];
        return new JsonObject
        {
            ["kind"] = d.Kind, ["middle"] = Vec(middle), ["radius"] = Round(size.R),
            ["flange_radius"] = Round(size.R + FlangeWidth), ["free_radius"] = Round(d.Free), ["facing"] = Vec(facing),
            ["cone_model"] = ConeModel(d.Kind) + ".mdl", ["travel"] = Round(size.Travel),
            ["ring_radius"] = Round(size.R + FlangeWidth / 2), ["ripple_radius"] = Round(RippleOut * size.R),
        };
    }

    /// <summary>
    /// Each driver's ripple_radius: RippleOut x its radius, or less where another driver on the same face is closer, so a
    /// ripple's light (to RippleBand x its scale) stops RippleClear short of that driver's flange.
    /// </summary>
    static void LimitRipples(List<(JsonObject Json, Vector3 Middle, string Kind)> face)
    {
        foreach (var (json, middle, kind) in face)
        {
            var room = face.Where(o => o.Json != json)
                .Select(o => Vector3.Distance(o.Middle, middle) - Drivers[o.Kind].R - FlangeWidth)
                .DefaultIfEmpty(float.PositiveInfinity).Min();
            json["ripple_radius"] = Round(MathF.Min(RippleOut * Drivers[kind].R, (room - RippleClear) / RippleBand));
        }
    }

    /// <summary>One stack, origin at its middle: rubber feet, then its cabinets one on another.</summary>
    static Mesh WallStack(int model, out float height, out List<WallDriver> drivers, out (Vector3 Middle, float W, float H)? led)
    {
        var (_, width, cabs) = WallModels[model];
        var w = width - 2 * WallGap;
        height = CabFeet + cabs.Sum(c => Layout(c).Height);
        drivers = [];
        led = null;
        var m = new Mesh(0);
        float d = WallDepth / 2f, y0 = -height / 2f;
        foreach (var (sx, sz) in Corners())
            Box(m, new(sx * (w / 2 - 0.07f) - 0.04f, y0, sz * (d - 0.07f) - 0.04f), new(sx * (w / 2 - 0.07f) + 0.04f, y0 + CabFeet, sz * (d - 0.07f) + 0.04f), WUv(WallCell.Rubber));
        var y = y0 + CabFeet;
        foreach (var cab in cabs)
        {
            var (h, cuts) = Layout(cab);
            Cabinet(m, w, y, h, cab, cuts, drivers, ref led);
            y += h;
        }
        return m;
    }

    /// <summary>A cabinet from yb to yb + h, w wide: bevelled box, front frame, recessed baffle and what fills its holes, steel corners, handles, a connector plate.</summary>
    static void Cabinet(Mesh m, float w, float yb, float h, Cab cab, Cut[] cuts, List<WallDriver> drivers, ref (Vector3 Middle, float W, float H)? led,
        float depth = WallDepth)
    {
        float x0 = -w / 2, x1 = w / 2, y1 = yb + h, zb = -depth / 2, zf = depth / 2, face = zf - CabLip;
        var inset = CabBevel + CabFrame;
        var opening = cab == Cab.Led
            ? (-LedW / 2, LedW / 2, yb + (h - LedH) / 2, yb + (h + LedH) / 2)
            : (x0 + inset, x1 - inset, yb + inset, y1 - inset);
        BevelBox(m, new(x0, yb, zb), new(x1, y1, zf), CabBevel, WUv(WallCell.Cabinet), opening, CabLip);

        if (cab == Cab.Led)
        {
            LedFace(m, opening.Item1, opening.Item2, opening.Item3, opening.Item4, face);
            led = (new Vector3(0f, (opening.Item3 + opening.Item4) / 2, face), LedW, LedH);
        }
        else
        {
            var tiles = new List<(float X0, float X1, float Y0, float Y1)>();
            foreach (var c in cuts)
            {
                var t = (c.X - c.W / 2, c.X + c.W / 2, yb + c.Y - c.H / 2, yb + c.Y + c.H / 2);
                if (t.Item1 < opening.Item1 - 1e-4f || t.Item2 > opening.Item2 + 1e-4f || t.Item3 < opening.Item3 - 1e-4f || t.Item4 > opening.Item4 + 1e-4f)
                    throw new InvalidDataException($"{cab}: a {c.Kind} at ({c.X}, {c.Y}) reaches past the baffle's opening.");
                foreach (var o in tiles)
                    if (t.Item1 < o.X1 - 1e-4f && o.X0 < t.Item2 - 1e-4f && t.Item3 < o.Y1 - 1e-4f && o.Y0 < t.Item4 - 1e-4f)
                        throw new InvalidDataException($"{cab}: two holes overlap at ({c.X}, {c.Y}).");
                tiles.Add(t);
            }
            Baffle(m, opening, face, tiles, WUv(WallCell.Baffle));
            foreach (var c in cuts)
            {
                var centre = new Vector3(c.X, yb + c.Y, face);
                switch (c.Kind)
                {
                    case CutKind.Driver:
                        HoleTile(m, centre, c.W / 2, c.R - 0.002f, Drivers[c.Driver].Sides, WUv(WallCell.Baffle));
                        DriverAt(m, centre, c.Driver);
                        drivers.Add(new WallDriver(c.Driver, centre, c.W / 2));
                        break;
                    case CutKind.Port:
                        HoleTile(m, centre, c.W / 2, c.R + 0.012f, 24, WUv(WallCell.Baffle));
                        PortAt(m, centre, c.R);
                        break;
                    case CutKind.Horn:
                        HornAt(m, centre, c.W, c.H);
                        break;
                    default:
                        SlotAt(m, centre, c.W, c.H);
                        break;
                }
            }
        }

        // Steel corner protectors on all eight corners.
        foreach (var (sx, sy) in Corners())
        {
            float cx = sx > 0 ? x1 : x0, cy = sy > 0 ? y1 : yb;
            Vector3 lo = new(sx > 0 ? cx - CornerCap : cx - CornerProud, sy > 0 ? cy - CornerCap : cy - CornerProud, zf - CornerCap);
            Vector3 hi = new(sx > 0 ? cx + CornerProud : cx + CornerCap, sy > 0 ? cy + CornerProud : cy + CornerCap, zf + CornerProud);
            Box(m, lo, hi, WUv(WallCell.Steel));
            Box(m, lo with { Z = zb - CornerProud }, hi with { Z = zb + CornerCap }, WUv(WallCell.Steel));
        }
        // Recessed handles on both sides, and a connector plate at the back.
        if (h >= 0.6f)
            foreach (var sx in new[] { -1f, 1f })
                Box(m, new(sx > 0 ? x1 - 0.004f : x0 - 0.002f, y1 - 0.2f, -0.13f), new(sx > 0 ? x1 + 0.002f : x0 + 0.004f, y1 - 0.12f, 0.13f), WUv(WallCell.Steel));
        Box(m, new(-0.08f, yb + 0.08f, zb - 0.003f), new(0.08f, yb + 0.16f, zb + 0.004f), WUv(WallCell.Steel));
        foreach (var sx in new[] { -1f, 1f })
            Disc(m, new(sx * 0.04f, yb + 0.12f, zb - 0.0035f), -Vector3.UnitZ, 0.022f, 16, WUv(WallCell.Black));
    }

    // ---- the cabinet's shapes

    static Vector3 AxisVec(int axis, float s) => axis == 0 ? new(s, 0, 0) : axis == 1 ? new(0, s, 0) : new(0, 0, s);

    static Vector3 At(int a, float va, int b, float vb, int c, float vc)
    {
        var v = new float[3];
        (v[a], v[b], v[c]) = (va, vb, vc);
        return new(v[0], v[1], v[2]);
    }

    /// <summary>
    /// A box with its edges bevelled by b (flat faces, bevel strips, corner triangles). With an opening, its front (+z)
    /// is a frame round that rectangle and the opening's walls go lip deep: what fills it is the caller's.
    /// </summary>
    static void BevelBox(Mesh m, Vector3 lo, Vector3 hi, float b, Vector2 uv, (float X0, float X1, float Y0, float Y1)? opening = null, float lip = 0f)
    {
        float[] Lo = [lo.X, lo.Y, lo.Z], Hi = [hi.X, hi.Y, hi.Z], ILo = [lo.X + b, lo.Y + b, lo.Z + b], IHi = [hi.X - b, hi.Y - b, hi.Z - b];
        float Outer(int a, int s) => s > 0 ? Hi[a] : Lo[a];
        float Inner(int a, int s) => s > 0 ? IHi[a] : ILo[a];
        int[] signs = [-1, 1];
        for (var a = 0; a < 3; a++)
            foreach (var s in signs)
            {
                if (a == 2 && s > 0 && opening is not null)
                    continue;
                int a1 = (a + 1) % 3, a2 = (a + 2) % 3;
                var n = AxisVec(a, s);
                var p = Outer(a, s);
                m.Quad(m.Add(At(a, p, a1, ILo[a1], a2, ILo[a2]), n, uv), m.Add(At(a, p, a1, IHi[a1], a2, ILo[a2]), n, uv),
                    m.Add(At(a, p, a1, IHi[a1], a2, IHi[a2]), n, uv), m.Add(At(a, p, a1, ILo[a1], a2, IHi[a2]), n, uv));
            }
        for (var a1 = 0; a1 < 3; a1++)
            for (var a2 = a1 + 1; a2 < 3; a2++)
            {
                var a3 = 3 - a1 - a2;
                foreach (var s1 in signs)
                    foreach (var s2 in signs)
                    {
                        var n = Vector3.Normalize(AxisVec(a1, s1) + AxisVec(a2, s2));
                        m.Quad(m.Add(At(a1, Outer(a1, s1), a2, Inner(a2, s2), a3, ILo[a3]), n, uv), m.Add(At(a1, Outer(a1, s1), a2, Inner(a2, s2), a3, IHi[a3]), n, uv),
                            m.Add(At(a1, Inner(a1, s1), a2, Outer(a2, s2), a3, IHi[a3]), n, uv), m.Add(At(a1, Inner(a1, s1), a2, Outer(a2, s2), a3, ILo[a3]), n, uv));
                    }
            }
        foreach (var sx in signs)
            foreach (var sy in signs)
                foreach (var sz in signs)
                {
                    var n = Vector3.Normalize(new Vector3(sx, sy, sz));
                    m.Tri(m.Add(new(Outer(0, sx), Inner(1, sy), Inner(2, sz)), n, uv), m.Add(new(Inner(0, sx), Outer(1, sy), Inner(2, sz)), n, uv),
                        m.Add(new(Inner(0, sx), Inner(1, sy), Outer(2, sz)), n, uv));
                }
        if (opening is not { } o)
            return;
        float z = hi.Z, fx0 = ILo[0], fx1 = IHi[0], fy0 = ILo[1], fy1 = IHi[1];
        void Flat(float xa, float xb, float ya, float yb_)
        {
            if (xb - xa < 1e-5f || yb_ - ya < 1e-5f)
                return;
            m.Quad(m.Add(new(xa, ya, z), Vector3.UnitZ, uv), m.Add(new(xb, ya, z), Vector3.UnitZ, uv), m.Add(new(xb, yb_, z), Vector3.UnitZ, uv), m.Add(new(xa, yb_, z), Vector3.UnitZ, uv));
        }
        Flat(fx0, fx1, fy0, o.Y0);
        Flat(fx0, fx1, o.Y1, fy1);
        Flat(fx0, o.X0, o.Y0, o.Y1);
        Flat(o.X1, fx1, o.Y0, o.Y1);
        var back = z - lip;
        m.Quad(m.Add(new(o.X0, o.Y0, z), Vector3.UnitY, uv), m.Add(new(o.X1, o.Y0, z), Vector3.UnitY, uv), m.Add(new(o.X1, o.Y0, back), Vector3.UnitY, uv), m.Add(new(o.X0, o.Y0, back), Vector3.UnitY, uv));
        m.Quad(m.Add(new(o.X0, o.Y1, z), -Vector3.UnitY, uv), m.Add(new(o.X1, o.Y1, z), -Vector3.UnitY, uv), m.Add(new(o.X1, o.Y1, back), -Vector3.UnitY, uv), m.Add(new(o.X0, o.Y1, back), -Vector3.UnitY, uv));
        m.Quad(m.Add(new(o.X0, o.Y0, z), Vector3.UnitX, uv), m.Add(new(o.X0, o.Y1, z), Vector3.UnitX, uv), m.Add(new(o.X0, o.Y1, back), Vector3.UnitX, uv), m.Add(new(o.X0, o.Y0, back), Vector3.UnitX, uv));
        m.Quad(m.Add(new(o.X1, o.Y0, z), -Vector3.UnitX, uv), m.Add(new(o.X1, o.Y1, z), -Vector3.UnitX, uv), m.Add(new(o.X1, o.Y1, back), -Vector3.UnitX, uv), m.Add(new(o.X1, o.Y0, back), -Vector3.UnitX, uv));
    }

    /// <summary>The baffle: the opening at z, less every hole's tile (the tiles are built on their own), in bands.</summary>
    static void Baffle(Mesh m, (float X0, float X1, float Y0, float Y1) o, float z, List<(float X0, float X1, float Y0, float Y1)> tiles, Vector2 uv)
    {
        var ys = new SortedSet<float> { o.Y0, o.Y1 };
        foreach (var t in tiles)
        {
            ys.Add(t.Y0);
            ys.Add(t.Y1);
        }
        var yl = ys.ToList();
        void Flat(float xa, float xb, float ya, float yb)
        {
            if (xb - xa < 1e-5f || yb - ya < 1e-5f)
                return;
            m.Quad(m.Add(new(xa, ya, z), Vector3.UnitZ, uv), m.Add(new(xb, ya, z), Vector3.UnitZ, uv), m.Add(new(xb, yb, z), Vector3.UnitZ, uv), m.Add(new(xa, yb, z), Vector3.UnitZ, uv));
        }
        for (var j = 0; j + 1 < yl.Count; j++)
        {
            float ya = yl[j], yb = yl[j + 1], ym = (ya + yb) / 2;
            var x = o.X0;
            foreach (var t in tiles.Where(t => t.Y0 < ym && t.Y1 > ym).OrderBy(t => t.X0))
            {
                Flat(x, t.X0, ya, yb);
                x = MathF.Max(x, t.X1);
            }
            Flat(x, o.X1, ya, yb);
        }
    }

    /// <summary>A square of baffle round a round hole (sides a multiple of 8, so the square's corners are on the list).</summary>
    static void HoleTile(Mesh m, Vector3 c, float half, float r, int sides, Vector2 uv)
    {
        if (sides % 8 != 0)
            throw new ArgumentException("A hole's tile needs sides a multiple of 8.");
        for (var i = 0; i < sides; i++)
        {
            float t0 = MathF.Tau * i / sides, t1 = MathF.Tau * (i + 1) / sides;
            Vector3 Sq(float t) => c + new Vector3(MathF.Cos(t), MathF.Sin(t), 0) * (half / MathF.Max(MathF.Abs(MathF.Cos(t)), MathF.Abs(MathF.Sin(t))));
            Vector3 Ci(float t) => c + new Vector3(MathF.Cos(t), MathF.Sin(t), 0) * r;
            m.Quad(m.Add(Sq(t0), Vector3.UnitZ, uv), m.Add(Sq(t1), Vector3.UnitZ, uv), m.Add(Ci(t1), Vector3.UnitZ, uv), m.Add(Ci(t0), Vector3.UnitZ, uv));
        }
    }

    /// <summary>
    /// A surface of revolution about axis through c: profile points (r, along the axis, normal in (r, axis)), sides
    /// round, vertices shared round the ring; uv(point, fraction round).
    /// </summary>
    static void Lathe(Mesh m, Vector3 c, Vector3 axis, (float R, float Z, Vector2 N)[] profile, int sides, Func<int, float, Vector2> uv)
    {
        var (u, v) = Across(axis);
        var first = m.V.Count;
        var n = profile.Length;
        for (var i = 0; i <= sides; i++)
        {
            var t = MathF.Tau * i / sides;
            var radial = u * MathF.Cos(t) + v * MathF.Sin(t);
            for (var k = 0; k < n; k++)
            {
                var p = profile[k];
                m.Add(c + radial * p.R + axis * p.Z, radial * p.N.X + axis * p.N.Y, uv(k, i / (float)sides));
            }
        }
        for (var i = 0; i < sides; i++)
            for (var k = 0; k < n - 1; k++)
            {
                int a = first + i * n + k, b = a + n;
                m.Quad(a, b, b + 1, a + 1);
            }
    }

    static Func<int, float, Vector2> Solid(WallCell cell) => (_, _) => WUv(cell);

    /// <summary>
    /// A driver in its hole, facing +z from the baffle at c: steel flange and bolts, the surround's roll, and a dark disc
    /// behind the cone's place. The cone and its dust cap are their own model (ConeMesh), which the deck stands here.
    /// </summary>
    static void DriverAt(Mesh m, Vector3 c, string kind)
    {
        var d = Drivers[kind];
        float rf = d.R + FlangeWidth, z0 = 0.0005f;
        Lathe(m, c, Vector3.UnitZ, [(rf, 0.003f, new(0, 1)), (d.R - 0.001f, 0.003f, new(0, 1))], d.Sides, Solid(WallCell.Black));
        Lathe(m, c, Vector3.UnitZ, [(rf, 0f, new(1, 0)), (rf, 0.003f, new(1, 0))], d.Sides, Solid(WallCell.Black));
        var boltR = d.R > 0.09f ? 0.006f : 0.004f;
        for (var k = 0; k < d.Bolts; k++)
        {
            var t = MathF.Tau * (k + 0.5f) / d.Bolts;
            var p = c + new Vector3(MathF.Cos(t), MathF.Sin(t), 0) * (d.R + FlangeWidth / 2) + new Vector3(0, 0, 0.0035f);
            Disc(m, p, Vector3.UnitZ, boltR, 8, WUv(WallCell.Steel));
        }
        // The surround: a half roll from the flange in to the cone.
        float a = (d.R - d.Cone) / 2, rs = (d.R + d.Cone) / 2;
        var roll = Enumerable.Range(0, 5).Select(j =>
        {
            var t = MathF.PI * j / 4;
            return (rs + a * MathF.Cos(t), z0 + 0.85f * a * MathF.Sin(t), Vector2.Normalize(new(0.85f * MathF.Cos(t), MathF.Sin(t))));
        }).ToArray();
        Lathe(m, c, Vector3.UnitZ, roll, d.Sides, Solid(WallCell.Surround));
        // Behind the cone's place, past its skirt at full travel: dark, so a hole never shows through the box.
        Disc(m, c - new Vector3(0, 0, d.Depth + 0.012f), Vector3.UnitZ, d.Cone, d.Sides, WUv(WallCell.PortBack));
    }

    /// <summary>
    /// A driver's cone and dust cap, origin at the driver's middle on the baffle, facing +z, as they sit at rest: the cone
    /// flat at the surround and deeper towards the cap, the domed cap, and a rubber skirt behind the cone's rim reaching
    /// SkirtSpare past its travel, so the cone pumped out never shows a gap.
    /// </summary>
    static Mesh ConeMesh(string kind)
    {
        var d = Drivers[kind];
        var m = new Mesh(0);
        var c = Vector3.Zero;
        const float z0 = 0.0005f;
        // The cone: flat at the surround, deeper towards the cap.
        const int steps = 3;
        var cone = Enumerable.Range(0, steps + 1).Select(j =>
        {
            var s = j / (float)steps;
            float r = d.Cone + (d.Cap - d.Cone) * s, z = z0 - d.Depth * MathF.Pow(s, 1.25f);
            float dr = d.Cap - d.Cone, dz = -d.Depth * 1.25f * MathF.Pow(MathF.Max(s, 1e-3f), 0.25f);
            return (r, z, Vector2.Normalize(new(dz, -dr)));
        }).ToArray();
        Lathe(m, c, Vector3.UnitZ, cone, d.Sides, (k, t) => new(
            (ConeX + ConePad + t * ConePeriod) / WallPx,
            (ConeY + 8 + k / (float)steps * (ConeH - 16)) / WallPx));
        // The dust cap.
        var zc = z0 - d.Depth;
        var cap = Enumerable.Range(0, 4).Select(j =>
        {
            var f = MathF.PI / 2 * j / 3;
            return (d.Cap * MathF.Cos(f), zc + 0.45f * d.Cap * MathF.Sin(f), Vector2.Normalize(new(0.45f * MathF.Cos(f), MathF.Sin(f))));
        }).ToArray();
        Lathe(m, c, Vector3.UnitZ, cap, d.Sides, Solid(WallCell.DustCap));
        // The skirt: just inside the rim, from it back.
        var rk = d.Cone - 0.0008f;
        Lathe(m, c, Vector3.UnitZ, [(rk, z0 - d.Travel - SkirtSpare, new(1, 0)), (rk, z0, new(1, 0))], d.Sides, Solid(WallCell.Surround));
        return m;
    }

    /// <summary>A round port: a rounded lip into a tube, dark at its end.</summary>
    static void PortAt(Mesh m, Vector3 c, float r)
    {
        const float lip = 0.012f, depth = 0.2f;
        var curve = Enumerable.Range(0, 4).Select(j =>
        {
            var t = MathF.PI / 2 + MathF.PI / 2 * j / 3;
            return (r + lip + lip * MathF.Cos(t), -lip + lip * MathF.Sin(t), new Vector2(MathF.Cos(t), MathF.Sin(t)));
        }).ToArray();
        Lathe(m, c, Vector3.UnitZ, curve, 24, Solid(WallCell.Black));
        Lathe(m, c, Vector3.UnitZ, [(r, -lip, new(-1, 0)), (r, -depth, new(-1, 0))], 24, Solid(WallCell.Port));
        Disc(m, c - new Vector3(0, 0, depth), Vector3.UnitZ, r, 24, WUv(WallCell.PortBack));
    }

    /// <summary>A slot port: its four walls going back, dark at its end.</summary>
    static void SlotAt(Mesh m, Vector3 c, float w, float h)
    {
        const float depth = 0.25f;
        TaperedWalls(m, c, [(w, h, 0f), (w, h, -depth)], WUv(WallCell.Port));
        Rect(m, c - new Vector3(0, 0, depth), w, h, WUv(WallCell.PortBack));
    }

    // A horn: HornDepth deep from its mouth to the compression driver's throat, HornThroatW x HornThroatH; at s of the way
    // from the throat (0) to the mouth (1), s linear in depth, its width and height are throat + (mouth - throat) s^2, in
    // HornRings rings. Its flange runs HornFlange round the mouth, HornFlangeProud in front of the baffle.
    const float HornDepth = 0.22f, HornThroatW = 0.05f, HornThroatH = 0.04f, HornFlange = 0.015f, HornFlangeProud = 0.003f;
    const int HornRings = 6;

    /// <summary>A horn: its mouth flush with the baffle (a flange round it, screws in its corners), flaring from the compression driver's throat.</summary>
    static void HornAt(Mesh m, Vector3 c, float w, float h)
    {
        const float depth = HornDepth, tw = HornThroatW, th = HornThroatH, flange = HornFlange;
        var rings = Enumerable.Range(0, HornRings).Select(j =>
        {
            var s = j / (HornRings - 1f);
            return (tw + (w - tw) * s * s, th + (h - th) * s * s, -depth * (1 - s));
        }).ToArray();
        TaperedWalls(m, c, rings, WUv(WallCell.Horn));
        Rect(m, c - new Vector3(0, 0, depth), tw, th, WUv(WallCell.Throat));
        // The flange: a flat frame 3 mm proud, its outer edge, a screw in each corner.
        float fz = HornFlangeProud, hw = w / 2, hh = h / 2, ow = hw + flange, oh = hh + flange;
        var black = WUv(WallCell.Black);
        void Flat(float xa, float xb, float ya, float yb)
            => m.Quad(m.Add(c + new Vector3(xa, ya, fz), Vector3.UnitZ, black), m.Add(c + new Vector3(xb, ya, fz), Vector3.UnitZ, black),
                m.Add(c + new Vector3(xb, yb, fz), Vector3.UnitZ, black), m.Add(c + new Vector3(xa, yb, fz), Vector3.UnitZ, black));
        Flat(-ow, ow, -oh, -hh);
        Flat(-ow, ow, hh, oh);
        Flat(-ow, -hw, -hh, hh);
        Flat(hw, ow, -hh, hh);
        TaperedWalls(m, c, [(2 * ow, 2 * oh, fz), (2 * ow, 2 * oh, 0f)], black, outward: true);
        foreach (var (sx, sy) in Corners())
            Disc(m, c + new Vector3(sx * (hw + flange / 2), sy * (hh + flange / 2), fz + 0.0005f), Vector3.UnitZ, 0.004f, 8, WUv(WallCell.Steel));
    }

    /// <summary>
    /// Four walls through rectangles (w, h) centred on c's axis at depths z, in order: each wall's normal into the
    /// opening and forward (outward: away from the axis), smoothed along the walls' length.
    /// </summary>
    static void TaperedWalls(Mesh m, Vector3 c, (float W, float H, float Z)[] rings, Vector2 uv, bool outward = false)
    {
        // Each side: which axis it's across (x or y), its sign; along it, the other axis.
        foreach (var (axis, sign) in new[] { (0, -1f), (0, 1f), (1, -1f), (1, 1f) })
        {
            var other = 1 - axis;
            Vector3 Corner(int k, float along)
            {
                var (w, h, z) = rings[k];
                var half = axis == 0 ? new Vector2(w / 2, h / 2) : new Vector2(h / 2, w / 2);
                var p = axis == 0 ? new Vector3(sign * half.X, along * half.Y, z) : new Vector3(along * half.Y, sign * half.X, z);
                return c + p;
            }
            Vector3 Normal(int k)
            {
                // The wall's slope where ring k is: how far its side moves out (across) per step back.
                int k0 = Math.Max(0, k - 1), k1 = Math.Min(rings.Length - 1, k + 1);
                var (w0, h0, z0) = rings[k0];
                var (w1, h1, z1) = rings[k1];
                float across = ((axis == 0 ? w1 - w0 : h1 - h0) / 2), dz = z1 - z0;
                var n = Vector3.Normalize(AxisVec(axis, -sign * dz) + new Vector3(0, 0, across));   // at right angles to the wall
                if (Vector3.Dot(n, AxisVec(axis, sign)) > 0)                                          // into the opening
                    n = -n;
                return outward ? -n : n;
            }
            for (var k = 0; k + 1 < rings.Length; k++)
            {
                Vector3 n0 = Normal(k), n1 = Normal(k + 1);
                m.Quad(m.Add(Corner(k, -1), n0, uv), m.Add(Corner(k, 1), n0, uv), m.Add(Corner(k + 1, 1), n1, uv), m.Add(Corner(k + 1, -1), n1, uv));
            }
        }
    }

    /// <summary>A flat rectangle w x h facing +z, centred on c.</summary>
    static void Rect(Mesh m, Vector3 c, float w, float h, Vector2 uv)
        => m.Quad(m.Add(c + new Vector3(-w / 2, -h / 2, 0), Vector3.UnitZ, uv), m.Add(c + new Vector3(w / 2, -h / 2, 0), Vector3.UnitZ, uv),
            m.Add(c + new Vector3(w / 2, h / 2, 0), Vector3.UnitZ, uv), m.Add(c + new Vector3(-w / 2, h / 2, 0), Vector3.UnitZ, uv));

    /// <summary>The LED panel's face (the atlas's LED region laid over it once) and a louvre over each row of pixels.</summary>
    static void LedFace(Mesh m, float x0, float x1, float y0, float y1, float z)
    {
        Vector2 Uv(float x, float y) => new((LedX + (x - x0) / (x1 - x0) * LedCols * LedPx) / WallPx, (LedY + (y1 - y) / (y1 - y0) * LedRows * LedPx) / WallPx);
        m.Quad(m.Add(new(x0, y0, z), Vector3.UnitZ, Uv(x0, y0)), m.Add(new(x1, y0, z), Vector3.UnitZ, Uv(x1, y0)),
            m.Add(new(x1, y1, z), Vector3.UnitZ, Uv(x1, y1)), m.Add(new(x0, y1, z), Vector3.UnitZ, Uv(x0, y1)));
        const float thick = 0.0025f, out_ = 0.004f;
        for (var r = 1; r < LedRows; r++)
        {
            var y = y1 - r * LedPitch;
            Box(m, new(x0, y - thick, z), new(x1, y, z + out_), WUv(WallCell.LedFin));
        }
    }

    // ---- the wall's paint

    static void WallTextures(string outDir)
    {
        var d = new byte[WallPx * WallPx * 4];
        var s = new byte[WallPx * WallPx * 4];
        void Put(int x, int y, Color c, int spec, int gloss, int metal)
        {
            var i = (y * WallPx + x) * 4;
            (d[i], d[i + 1], d[i + 2], d[i + 3]) = (c.B, c.G, c.R, 255);
            (s[i], s[i + 1], s[i + 2], s[i + 3]) = ((byte)metal, (byte)Roughness(gloss), (byte)Math.Clamp(spec, 0, 255), 0);
        }
        for (var y = 0; y < WallPx; y++)
            for (var x = 0; x < WallPx; x++)
                Put(x, y, Color.FromArgb(10, 10, 11), 20, 20, 0);
        for (var i = 0; i < WallLooks.Length; i++)
        {
            int x0 = i % WallPerRow * WallCellPx, y0 = i / WallPerRow * WallCellPx;
            var look = WallLooks[i];
            for (var y = y0; y < y0 + WallCellPx; y++)
                for (var x = x0; x < x0 + WallCellPx; x++)
                    Put(x, y, look.Colour, look.Specular, look.Gloss, look.Metal);
        }
        // The cone strip: dark paper with fine radial fibres (periodic across, ConePeriod px round the cone) and two
        // ribs near its outer edge (v from the surround, 0, to the cap, 1).
        for (var y = ConeY; y < ConeY + ConeH; y++)
            for (var x = ConeX; x < ConeX + 256; x++)
            {
                var u = (x - ConeX - ConePad + ConePeriod) % ConePeriod / (float)ConePeriod;
                var v = Math.Clamp((y - ConeY - 8) / (float)(ConeH - 16), 0f, 1f);
                var fibre = 0.5f * MathF.Sin(MathF.Tau * 60 * u) + 0.3f * MathF.Sin(MathF.Tau * 97 * u + 1.3f) + 0.2f * MathF.Sin(MathF.Tau * 23 * u + 0.4f);
                var rib = MathF.Exp(-MathF.Pow((v - 0.09f) / 0.025f, 2)) + MathF.Exp(-MathF.Pow((v - 0.19f) / 0.025f, 2));
                var g = (int)MathF.Round(15 + 2.5f * fibre + 5 * rib);
                Put(x, y, Color.FromArgb(g, g, g + 2), (int)(45 + 12 * fibre + 25 * rib), 95, 0);
            }
        // The LED face: black, a lens in every pixel a little under its middle (the louvre shades it from above).
        for (var row = 0; row < LedRows; row++)
            for (var col = 0; col < LedCols; col++)
                for (var py = 0; py < LedPx; py++)
                    for (var px = 0; px < LedPx; px++)
                    {
                        float dx = px + 0.5f - LedPx / 2f, dy = py + 0.5f - (LedPx / 2f + 0.6f);
                        var lens = Math.Clamp(2.6f - MathF.Sqrt(dx * dx + dy * dy), 0f, 1f);
                        var g = (int)MathF.Round(9 + 14 * lens);
                        Put(LedX + col * LedPx + px, LedY + row * LedPx + py, Color.FromArgb(g, g, g + 3),
                            (int)(70 + 150 * lens), (int)(130 + 95 * lens), 0);
                    }
        using (var diffuse = FromBytes(d, WallPx))
            TexWriter.Save(outDir, "wall_d", diffuse, maxMips: 4);
        using (var specular = FromBytes(s, WallPx))
            TexWriter.Save(outDir, "wall_s", specular, maxMips: 4);
    }
}
