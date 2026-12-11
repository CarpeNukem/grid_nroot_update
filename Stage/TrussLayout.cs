using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace GridNrootUpdate.Stage;

/// <summary>One piece of the truss as the VFX project placed it: a model (or a choice of models) at a spot.</summary>
/// <param name="Id">The piece's name in placements.json (T_NW, SPAN_W1, LED_W, PA1, LZ1...).</param>
/// <param name="Model">Its model's name, without .mdl.</param>
/// <param name="At">Its origin, in the venue house's frame.</param>
/// <param name="Yaw">Its turn about +y: its +z faces (sin yaw, 0, cos yaw).</param>
/// <param name="Variants">The models the deck swaps between here (an LED strip's colours), or empty.</param>
internal sealed record TrussPiece(string Id, string Model, Vector3 At, float Yaw, string[] Variants);

/// <summary>A slot on the truss for something the deck hangs or stands (a moving head, a laser's beams, a speaker).</summary>
/// <param name="At">Where it hangs from (a chord's underside) or stands, in the venue house's frame.</param>
/// <param name="Yaw">The way it faces, as <see cref="TrussPiece.Yaw"/>.</param>
/// <param name="Aperture">A laser's window, where its beams start (zero for other kinds).</param>
/// <param name="Resting">A laser's beam direction at rest, as the truss hangs it (zero for other kinds).</param>
internal sealed record HangPoint(string Id, string Kind, Vector3 At, float Yaw, bool Present, Vector3 Aperture, Vector3 Resting);

/// <summary>
/// A speaker in a wall stack or a stage sub: its kind (sub_18, mid_8...), its middle on the baffle and the way it faces,
/// its surround's radius, its flange's and how far the baffle is free round it; its cone's model (without .mdl, or
/// empty) and how far the cone may pump out; its ring's scale (stage_ring's core over the flange) and how far a ripple
/// may grow (the VFX project, 2026-12-11).
/// </summary>
internal sealed record WallDriver(
    string Kind, Vector3 Middle, Vector3 Facing, float Radius, float Flange, float Free, string Cone, float Travel, float RingRadius, float RippleRadius);

/// <summary>The middle stack's LED panel: its middle, the way its width and height run, its size, its pixels, and how far in front of it to draw.</summary>
internal sealed record WallPanel(Vector3 Middle, Vector3 Across, Vector3 Up, float Width, float Height, int Columns, int Rows, float DrawOut);

/// <summary>
/// A stack of the speaker wall behind the DJ (the VFX project, 2026-12-11; the owner: "build the speaker wall (in gear
/// shaders, so got light on them)", "make them separately toggleable"): its id (WALL1 to WALL5, north to south), its
/// front's middle and facing, size, speakers, its LED panel (the middle stack's), and its box, which beams stop at
/// while it stands.
/// </summary>
internal sealed record WallStack(string Id, Vector3 Face, Vector3 Facing, float Width, float Height, WallDriver[] Drivers, WallPanel? Panel, Solid Box)
{
    /// <summary>Its horns, bottom to top (none in an older layout).</summary>
    public WallHorn[] Horns { get; init; } = [];
}

/// <summary>
/// A horn in a wall stack (the VFX project's horn lights, 2026-12-11): its cabinet's kind, its mouth's middle on the
/// baffle and the way its width and height run and it faces, its mouth's size, how deep its throat is behind it and
/// the throat's size (the opening at s of the way out is throat + (mouth - throat) x s^FlarePower), and its light's effect.
/// </summary>
internal sealed record WallHorn(
    string Kind, Vector3 Mouth, Vector3 Across, Vector3 Up, Vector3 Facing, float Width, float Height, float Depth,
    float ThroatWidth, float ThroatHeight, float FlarePower, string Effect);

/// <summary>
/// The DJ truss as the VFX project designed it (its TrussModel, built by tools/PropBuilder truss): where every piece
/// stands, and where the moving heads and lasers hang. Read from the deck's own copies of placements.json and
/// hang_points.json, embedded with the models.
/// </summary>
internal sealed class TrussLayout
{
    public required string Folder { get; init; }

    public required string Prefix { get; init; }

    public required TrussPiece[] Pieces { get; init; }

    public required HangPoint[] Heads { get; init; }

    public required HangPoint[] Lasers { get; init; }

    /// <summary>
    /// What beams stop at, venue frame: the truss's towers (from the stage top to the truss top) and spans, and the
    /// speakers, outriggers and subs as the VFX project boxed them (solid_boxes.json, 2026-12-10).
    /// </summary>
    public required Solid[] Solids { get; init; }

    /// <summary>The speaker wall's stacks, north to south (none in an older layout). Their boxes aren't in <see cref="Solids"/>: they stop beams only while shown.</summary>
    public WallStack[] Walls { get; init; } = [];

    /// <summary>The stage subs' speakers, by the sub's piece (SUB1, SUB2): none in an older layout.</summary>
    public IReadOnlyDictionary<string, WallDriver[]> SubDrivers { get; init; } = new Dictionary<string, WallDriver[]>();

    /// <summary>Every cone model the speakers use, each once.</summary>
    public IEnumerable<string> ConeModels
        => Walls.SelectMany(w => w.Drivers).Concat(SubDrivers.Values.SelectMany(d => d)).Select(d => d.Cone).Where(c => c.Length > 0).Distinct();

    /// <summary><see cref="Solids"/> moved by <paramref name="shift"/>.</summary>
    public Solid[] SolidsAt(Vector3 shift) => Solids.Select(s => s.Moved(shift)).ToArray();

    /// <summary>Every model a piece uses, each once, in the order they are first named.</summary>
    public IEnumerable<string> Models => Pieces.SelectMany(p => p.Variants.Length > 0 ? p.Variants : [p.Model]).Distinct();

    public static TrussLayout Load(Func<string, byte[]> resource)
    {
        using var placements = JsonDocument.Parse(resource("placements.json"));
        using var hangs = JsonDocument.Parse(resource("hang_points.json"));
        var header = placements.RootElement.GetProperty("header");
        var pieces = placements.RootElement.GetProperty("placements").EnumerateArray().Select(Piece).ToArray();
        var speakerBoxes = SpeakerBoxes(resource);
        return new TrussLayout
        {
            Folder = header.GetProperty("folder").GetString() ?? throw new InvalidOperationException("placements.json names no folder."),
            Prefix = header.GetProperty("prefix").GetString() ?? throw new InvalidOperationException("placements.json names no prefix."),
            Pieces = pieces,
            Heads = Slots(hangs.RootElement, "moving_heads"),
            Lasers = Slots(hangs.RootElement, "lasers"),
            Solids = [.. Boxes(header, pieces), .. speakerBoxes.Where(b => !IsWall(b.Id)).Select(b => b.Box)],
            Walls = WallStacks(hangs.RootElement, speakerBoxes),
            SubDrivers = hangs.RootElement.TryGetProperty("subs", out var subs)
                ? subs.EnumerateArray().Where(s => s.TryGetProperty("drivers", out _))
                    .ToDictionary(s => s.GetProperty("id").GetString()!, s => Drivers(s.GetProperty("drivers")))
                : new Dictionary<string, WallDriver[]>(),
        };
    }

    /// <summary>Whether a piece is one of the speaker wall's stacks.</summary>
    public static bool IsWall(string id) => id.StartsWith("WALL", StringComparison.Ordinal);

    private static WallDriver[] Drivers(JsonElement drivers)
        => drivers.EnumerateArray().Select(d =>
        {
            var radius = d.GetProperty("radius").GetSingle();
            float Number(string name, float otherwise) => d.TryGetProperty(name, out var value) ? value.GetSingle() : otherwise;
            return new WallDriver(
                d.GetProperty("kind").GetString() ?? "",
                Vector(d.GetProperty("middle")),
                d.TryGetProperty("facing", out var facing) ? Vector(facing) : new Vector3(-1f, 0f, 0f),
                radius,
                d.GetProperty("flange_radius").GetSingle(),
                d.GetProperty("free_radius").GetSingle(),
                d.TryGetProperty("cone_model", out var cone) ? ModelName(cone.GetString() ?? "") : "",
                Number("travel", 0f),
                Number("ring_radius", radius + 0.008f),
                Number("ripple_radius", radius + 0.008f));
        }).ToArray();

    private static WallStack[] WallStacks(JsonElement root, IReadOnlyList<(string Id, Solid Box)> boxes)
    {
        if (!root.TryGetProperty("speaker_walls", out var walls))
            return [];
        return walls.EnumerateArray().Where(w => !w.TryGetProperty("present", out var present) || present.GetBoolean()).Select(w =>
        {
            var id = w.GetProperty("id").GetString()!;
            var face = w.GetProperty("face");
            var drivers = Drivers(w.GetProperty("drivers"));
            WallPanel? panel = null;
            if (w.TryGetProperty("led_panel", out var p))
                panel = new WallPanel(Vector(p.GetProperty("middle")), Vector(p.GetProperty("across")), Vector(p.GetProperty("up")),
                    p.GetProperty("width").GetSingle(), p.GetProperty("height").GetSingle(),
                    p.GetProperty("columns").GetInt32(), p.GetProperty("rows").GetInt32(), p.GetProperty("draw_out").GetSingle());
            var box = boxes.FirstOrDefault(b => b.Id == id).Box;
            var horns = w.TryGetProperty("horns", out var list)
                ? list.EnumerateArray().Select(h => new WallHorn(
                    h.GetProperty("kind").GetString() ?? "",
                    Vector(h.GetProperty("mouth")), Vector(h.GetProperty("across")), Vector(h.GetProperty("up")), Vector(h.GetProperty("facing")),
                    h.GetProperty("width").GetSingle(), h.GetProperty("height").GetSingle(), h.GetProperty("depth").GetSingle(),
                    h.GetProperty("throat_width").GetSingle(), h.GetProperty("throat_height").GetSingle(),
                    h.TryGetProperty("flare_power", out var power) ? power.GetSingle() : 2f,
                    h.GetProperty("effect").GetString() ?? "")).ToArray()
                : [];
            return new WallStack(id, Vector(face.GetProperty("middle")), Vector(face.GetProperty("facing")),
                face.GetProperty("width").GetSingle(), face.GetProperty("height").GetSingle(), drivers, panel, box) { Horns = horns };
        }).ToArray();
    }

    /// <summary>The VFX project's oriented boxes round the speakers (solid_boxes.json), by their pieces' ids; none when it isn't there.</summary>
    private static (string Id, Solid Box)[] SpeakerBoxes(Func<string, byte[]> resource)
    {
        byte[] file;
        try
        {
            file = resource("solid_boxes.json");
        }
        catch (Exception)
        {
            return [];
        }
        using var boxes = JsonDocument.Parse(file);
        return boxes.RootElement.GetProperty("boxes").EnumerateArray()
            .Select(b => (
                b.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                new Solid(Vector(b.GetProperty("centre")), Vector(b.GetProperty("size")) / 2f + new Vector3(SolidMargin), b.GetProperty("yaw").GetSingle())))
            .ToArray();
    }

    // A little past the truss's own outside, so beams don't graze it.
    private const float SolidMargin = 0.02f;

    /// <summary>
    /// The towers (each placement of truss_tower, from the stage top to the truss top) and the box's four spans (along
    /// its centre lines, from the bottom chords' underside to the top), as world-aligned boxes: the header says how big.
    /// </summary>
    private static Solid[] Boxes(JsonElement header, TrussPiece[] pieces)
    {
        float Number(string name) => header.GetProperty(name).GetSingle();
        var stageTop = Number("stage_top");
        var under = Number("bottom_chord_underside");
        var top = Number("truss_top");
        var half = Number("chord_off_centre_line") + Number("chord_radius") + SolidMargin;
        var lines = header.GetProperty("centre_lines");
        float xf = lines.GetProperty("x_front").GetSingle(), xb = lines.GetProperty("x_back").GetSingle();
        float zn = lines.GetProperty("z_north").GetSingle(), zs = lines.GetProperty("z_south").GetSingle();
        var boxes = pieces.Where(p => p.Model == "truss_tower")
            .Select(p => (new Vector3(p.At.X - half, stageTop, p.At.Z - half), new Vector3(p.At.X + half, top, p.At.Z + half)))
            .ToList();
        boxes.Add((new Vector3(xf - half, under, zn), new Vector3(xf + half, top, zs)));
        boxes.Add((new Vector3(xb - half, under, zn), new Vector3(xb + half, top, zs)));
        boxes.Add((new Vector3(xf, under, zn - half), new Vector3(xb, top, zn + half)));
        boxes.Add((new Vector3(xf, under, zs - half), new Vector3(xb, top, zs + half)));
        return boxes.Select(b => new Solid((b.Item1 + b.Item2) / 2f, (b.Item2 - b.Item1) / 2f, 0f)).ToArray();
    }

    private static TrussPiece Piece(JsonElement e)
        => new(
            e.GetProperty("id").GetString()!,
            ModelName(e.GetProperty("model").GetString()!),
            Vector(e.GetProperty("position")),
            e.GetProperty("yaw").GetSingle(),
            e.TryGetProperty("variants", out var variants) ? variants.EnumerateArray().Select(v => ModelName(v.GetString()!)).ToArray() : []);

    private static HangPoint[] Slots(JsonElement root, string kind)
        => root.TryGetProperty(kind, out var slots)
            ? slots.EnumerateArray().Select(e => new HangPoint(
                e.GetProperty("id").GetString()!,
                e.GetProperty("kind").GetString() ?? kind,
                Vector(e.GetProperty("position")),
                e.GetProperty("yaw").GetSingle(),
                !e.TryGetProperty("present", out var present) || present.GetBoolean(),
                e.TryGetProperty("aperture", out var aperture) ? Vector(aperture) : Vector3.Zero,
                e.TryGetProperty("resting_direction", out var resting) ? Vector(resting) : Vector3.Zero)).ToArray()
            : [];

    private static string ModelName(string file) => file.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;

    /// <summary>The way a yaw faces: +z turned by it about +y.</summary>
    public static Vector3 Facing(float yaw) => new(MathF.Sin(yaw), 0f, MathF.Cos(yaw));

    /// <summary>
    /// A laser hung at the venue, its body turned to the crowd: its beams land <paramref name="spread"/> crowd radii past
    /// the crowd's middle on the side its span faces. A laser whose beams would cross over the DJ on the way (within
    /// <paramref name="djClear"/> of them seen from above: the one behind them) aims out over the crowd's heads instead,
    /// its tilt never more than passes <paramref name="headroom"/> over the DJ's feet (most), resting
    /// <paramref name="underMost"/> under that so its programs have room to move. The body's turn, its window, the beams'
    /// resting yaw and tilt (as <see cref="RigShow.AimAt"/>), and the most the beams may tilt down (π/2: any).
    /// </summary>
    public static (float Housing, LaserMount Mount) LaserAtCrowd(
        HangPoint laser, Vector3 crowd, float radius, Vector3 dj, float djClear, float headroom, float underMost,
        IReadOnlyList<Solid> solids, float solidClear, float spread = 0.5f)
    {
        var land = crowd + Facing(laser.Yaw) * (radius * spread);
        var housing = MathF.Atan2(land.X - laser.At.X, land.Z - laser.At.Z);
        var aperture = ApertureAt(laser, laser.At, housing);
        if (!PassesOver(aperture, land, dj, djClear))
        {
            // Past the truss: the landing moved in towards the crowd's middle, and on past it, until the beam there
            // passes solidClear clear of every tower and span (the VFX project's catch, 2026-12-10: the side lasers'
            // beams ran through the front towers). Kept as it was when nothing clears.
            for (var s = spread; s >= -spread - 1e-4f; s -= 0.02f)
            {
                var tryLand = crowd + Facing(laser.Yaw) * (radius * s);
                var tryHousing = MathF.Atan2(tryLand.X - laser.At.X, tryLand.Z - laser.At.Z);
                var tryAperture = ApertureAt(laser, laser.At, tryHousing);
                if (!Blocked(tryAperture, tryLand, solids, solidClear))
                {
                    (land, housing, aperture) = (tryLand, tryHousing, tryAperture);
                    break;
                }
            }
            var (yaw, tilt) = RigShow.AimAt(aperture, land);
            var (panLeast, panMost) = PanRoom(aperture, yaw, tilt, dj, djClear, headroom);
            return (housing, new LaserMount(laser.Id, aperture, yaw, tilt, MathF.PI / 2f, panLeast, panMost));
        }

        // Behind the DJ: towards the crowd's far side, as low as clears the DJ's head. Measured to the DJ's own spot,
        // which a beam passing them at all reaches no sooner: the drop there is the most it can be.
        var away = Vector3.Normalize(new Vector3(crowd.X - aperture.X, 0f, crowd.Z - aperture.Z));
        land = crowd + away * radius;
        housing = MathF.Atan2(land.X - laser.At.X, land.Z - laser.At.Z);
        aperture = ApertureAt(laser, laser.At, housing);
        var (farYaw, _) = RigShow.AimAt(aperture, land);
        var most = MostTilt(aperture, dj, headroom);
        return (housing, new LaserMount(laser.Id, aperture, farYaw, most - underMost, most, float.NegativeInfinity, float.PositiveInfinity));
    }

    // A little more turn kept off the DJ than their clear circle needs, and the furthest side a program can reach.
    private const float PanMargin = 3f * MathF.PI / 180f, PanFar = MathF.PI / 2f;

    /// <summary>
    /// How far a laser's programs may turn its beams either way from rest (yaw, tilt) without sweeping across the DJ's
    /// spot: the DJ's bearing from the window, give or take what <paramref name="djClear"/> takes at their distance,
    /// is kept out when the programs' beams could pass there lower than <paramref name="headroom"/> over the DJ's feet.
    /// Infinity on a side with nothing to keep off (the DJ behind, or so far that every beam clears them).
    /// </summary>
    public static (float Least, float Most) PanRoom(Vector3 window, float yaw, float tilt, Vector3 dj, float djClear, float headroom)
    {
        var toDj = new Vector2(dj.X - window.X, dj.Z - window.Z);
        var distance = toDj.Length();
        if (distance <= djClear || tilt + RigShow.LaserTiltSwing <= MostTilt(window, dj, headroom))
            return (float.NegativeInfinity, float.PositiveInfinity);
        var bearing = MathF.IEEERemainder(MathF.Atan2(toDj.X, toDj.Y) - yaw, MathF.Tau);
        var half = MathF.Asin(djClear / distance) + PanMargin;
        if (MathF.Abs(bearing) - half > PanFar)
            return (float.NegativeInfinity, float.PositiveInfinity);
        return bearing < 0f
            ? (MathF.Min(-PanMargin, bearing + half), float.PositiveInfinity)
            : (float.NegativeInfinity, MathF.Max(PanMargin, bearing - half));
    }

    /// <summary>Whether the line from one point to another passes within <paramref name="clear"/> of any of the boxes.</summary>
    public static bool Blocked(Vector3 from, Vector3 to, IReadOnlyList<Solid> boxes, float clear)
    {
        var length = Vector3.Distance(from, to);
        var direction = (to - from) / MathF.Max(1e-6f, length);
        return boxes.Any(b => b.Enter(from, direction, clear) < length);
    }

    /// <summary>The most a beam from <paramref name="from"/> may tilt down and still pass <paramref name="headroom"/> over <paramref name="spot"/>.</summary>
    public static float MostTilt(Vector3 from, Vector3 spot, float headroom)
        => MathF.Atan2(from.Y - (spot.Y + headroom), MathF.Max(0.01f, new Vector2(spot.X - from.X, spot.Z - from.Z).Length()));

    /// <summary>
    /// A laser hung moved by <paramref name="shift"/>, its body as the truss turns it (out of the box), its beams landing
    /// <paramref name="reach"/> out from under it on a floor at <paramref name="floorY"/>.
    /// </summary>
    public static (float Housing, LaserMount Mount) LaserOutward(HangPoint laser, Vector3 shift, float floorY, float reach)
    {
        var aperture = ApertureAt(laser, laser.At + shift, laser.Yaw);
        var land = new Vector3(aperture.X, floorY, aperture.Z) + Facing(laser.Yaw) * reach;
        var (yaw, tilt) = RigShow.AimAt(aperture, land);
        return (laser.Yaw, new LaserMount(laser.Id, aperture, yaw, tilt, MathF.PI / 2f, float.NegativeInfinity, float.PositiveInfinity));
    }

    /// <summary>A laser's window with its body hung at <paramref name="clamp"/>, turned to <paramref name="housingYaw"/>.</summary>
    public static Vector3 ApertureAt(HangPoint laser, Vector3 clamp, float housingYaw)
        => clamp + Turned(housingYaw, Turned(-laser.Yaw, laser.Aperture - laser.At));

    private static Vector3 Turned(float yaw, Vector3 v) => Vector3.Transform(v, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw));

    /// <summary>Whether, seen from above, the line from one point to another passes within <paramref name="within"/> of a third.</summary>
    public static bool PassesOver(Vector3 from, Vector3 to, Vector3 point, float within)
    {
        var d = new Vector2(to.X - from.X, to.Z - from.Z);
        var p = new Vector2(point.X - from.X, point.Z - from.Z);
        var along = Vector2.Dot(p, d) / MathF.Max(1e-6f, d.LengthSquared());
        return along is > 0f and < 1f && Vector2.Distance(p, d * along) < within;
    }

    private static Vector3 Vector(JsonElement e)
    {
        var v = e.EnumerateArray().Select(x => x.GetSingle()).ToArray();
        return v.Length == 3 ? new Vector3(v[0], v[1], v[2]) : throw new InvalidOperationException("A position isn't three numbers.");
    }
}
