using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GridNrootUpdate.Stage;

/// <summary>A head as STAGE's scene shows it: where its lens is, where it points, how far, its colour and brightness now.</summary>
internal readonly record struct SceneHead(string Id, Vector3 Lens, Vector3 Way, float Throw, Vector3 Colour, float Brightness);

/// <summary>What the scene shows of the show now: the switches, the looks, and (while the rig is up) the beams.</summary>
internal sealed class SceneLook
{
    public Func<string, bool> IsOn { get; init; } = _ => true;
    public bool Screens { get; init; } = true;
    public string MidShow { get; init; } = "Logo";
    public string SideShow { get; init; } = "Logo";
    public string MidLogo { get; init; } = "The Grid";
    public string SideLogo { get; init; } = "The Grid";
    public bool Edge { get; init; } = true;
    public bool Fog { get; init; }
    public bool Haze { get; init; }
    public bool Ball { get; init; }
    public bool Truss { get; init; } = true;

    /// <summary>Drawn from above (a plan, north up as on the game's map) rather than as the floor sees it.</summary>
    public bool Top { get; init; }
    public bool SpeakerLights { get; init; } = true;
    public bool SpeakerWaves { get; init; } = true;
    public Vector3 SpeakerColour { get; init; } = new(0f, 0.9f, 1f);

    /// <summary>The speaker wall behind the DJ: put up (each stack also by <see cref="IsOn"/>), and its stacks.</summary>
    public bool Wall { get; init; }
    public IReadOnlyList<WallStack> WallStacks { get; init; } = [];

    /// <summary>The wall's horns' light now: its brightness (0.5 at rest, 1 on beats 2 and 4) and colour.</summary>
    public float HornLevel { get; init; } = 0.5f;
    public Vector3 HornColour { get; init; } = new(0.3f, 0.5f, 1f);

    /// <summary>A stack stands: the back screen is down for the wall.</summary>
    public bool WallUp => Wall && Truss && WallStacks.Any(w => IsOn(w.Id));

    /// <summary>The speakers' waves in flight, each 0 (just out) to 1 (gone).</summary>
    public IReadOnlyList<float> Waves { get; init; } = [];
    /// <summary>The dance floor's real tiles, each where it stands and what it shows now.</summary>
    public IReadOnlyList<SceneTile> Tiles { get; init; } = [];

    /// <summary>What the floor's doing, under its label: its pattern, or why it isn't playing one.</summary>
    public string FloorNote { get; init; } = string.Empty;
    public bool Moments { get; init; } = true;
    public bool SparksHeld { get; init; }
    public Vector3 ShowColour { get; init; } = new(0f, 0.9f, 1f);
    public Vector3 LaserColour { get; init; } = new(0f, 1f, 0.4f);
    public float ConeDegrees { get; init; } = 30f;
    public IReadOnlyList<SceneHead> Heads { get; init; } = [];
    public IReadOnlyDictionary<string, Vector3[]> LaserEnds { get; init; } = new Dictionary<string, Vector3[]>();
    public string? Hovered { get; init; }
    public float Seconds { get; init; }

    /// <summary>The music's bands now (0 to 1, lowest first), or none for a stand-in movement.</summary>
    public IReadOnlyList<float>? Bands { get; init; }

    /// <summary>No music heard for a while: the screens show their logos, the edge sits low.</summary>
    public bool Resting { get; init; }

    /// <summary>A band's level at t (0 lowest, 1 highest), or a stand-in movement at this phase.</summary>
    public float Band(float t, float phase)
    {
        if (Bands is { Count: > 0 } bands)
            return Resting ? 0.08f : Math.Clamp(bands[Math.Clamp((int)(t * (bands.Count - 1) + 0.5f), 0, bands.Count - 1)], 0f, 1f);
        return Resting ? 0.08f : 0.5f + 0.5f * MathF.Sin(phase + Seconds * 3f);
    }
}

/// <summary>One of the dance floor's tiles: its middle (house frame, x and z) and its colour now.</summary>
internal readonly record struct SceneTile(float X, float Z, Vector3 Colour);

internal enum ShapeKind { Fill, Line, Circle, Frame, Text }

/// <summary>One thing to draw, in the scene's pixels: a filled polygon, a line (Size its width), a disc (Size its radius), a box's outline (its corners) or text (centred on its point).</summary>
internal readonly record struct SceneShape(ShapeKind Kind, Vector2[] Points, Vector4 Colour, float Size = 1f, string? Text = null);

/// <summary>Where a part of the scene answers the mouse: its key and its box (several boxes may share a key).</summary>
internal readonly record struct SceneHit(string Key, Vector2 Min, Vector2 Max);

/// <summary>
/// STAGE's SCENE tab (the owner, 2026-12-11: "make a visual of a scene with all controls you can put on, including
/// TVs, lasers, spotlight, whatever... so it will look like interactive scene control"): the venue's stage as the
/// floor sees it, from the back of the room and a little above, every fixture where it hangs (hang_points.json, the
/// moments' spots, the screens', the edge's), lit as the show lights it now. Pure: what to draw and where the mouse
/// lands, in pixels; StagePanel draws it and acts on the clicks (and the tests draw it into a picture).
/// Left is north (-z): the floor faces east.
/// </summary>
internal static partial class StageScene
{
    // The house frame of the venue (the Mist large house): yalms, +y up, north -z.
    private const float FloorY = 21.907f, DeckY = 25.87f, EdgeY = 24.90f, ChordY = 29.87f, TrussTop = 30.37f;
    private const float FrontX = 6f, BackX = 13.2f, NorthZ = -2.2f, SouthZ = 6.2f, ChordOff = 0.225f;

    // The eye: the back of the room, raised, looking east along the floor's middle.
    private static readonly Vector3 Eye = new(-30f, 32f, 2f);

    public static readonly (string Id, Vector3 At)[] HeadSpots =
    [
        ("MH1", new(5.775f, ChordY, -1.15f)), ("MH2", new(5.775f, ChordY, 0.95f)), ("MH3", new(5.775f, ChordY, 3.05f)),
        ("MH4", new(5.775f, ChordY, 5.15f)), ("MH5", new(13.425f, ChordY, 0.1f)), ("MH6", new(13.425f, ChordY, 3.9f)),
        ("MH7", new(10.8f, ChordY, -2.425f)), ("MH8", new(10.8f, ChordY, 6.425f)),
    ];

    public static readonly (string Id, Vector3 At)[] LaserSpots =
    [
        ("LZ1", new(5.775f, ChordY, 2f)), ("LZ2", new(13.425f, ChordY, 2f)), ("LZ3", new(8.4f, ChordY, -2.425f)), ("LZ4", new(8.4f, ChordY, 6.425f)),
    ];

    /// <summary>The screens: their ids as the rig switches them, bottom middles, the way their width runs, width (height half of it).</summary>
    public static readonly (string Id, Vector3 Bottom, Vector3 Across, float Width)[] ScreenSpots =
    [
        ("screen_back", new(12.975f, 27.04f, 2.0f), new(0f, 0f, 1f), 5.6f),
        ("screen_north", new(9.50f, 27.60f, -2.75f), Across(-1.1071f), 4.0f),
        ("screen_south", new(9.50f, 27.60f, 6.75f), Across(-2.0344f), 4.0f),
    ];

    private static readonly Vector3[] Co2 = [new(5.10f, DeckY, -1.80f), new(5.15f, DeckY, 0.45f), new(5.15f, DeckY, 3.55f), new(5.10f, DeckY, 5.80f)];
    private static readonly Vector3[] Sparks = [new(5.62f, DeckY, 0.95f), new(5.62f, DeckY, 3.05f), new(6.80f, DeckY, -2.81f), new(6.80f, DeckY, 6.83f)];
    private static readonly Vector3[] Flames = [new(7.30f, DeckY, -4.00f), new(7.30f, DeckY, 8.00f)];
    private static readonly Vector3[] Speakers = [new(5.258f, 29.7f, -2.942f), new(5.258f, 29.7f, 6.942f), new(13.942f, 29.7f, -2.942f), new(13.942f, 29.7f, 6.942f)];
    private static readonly Vector3[] Subs = [new(5.45f, DeckY, -0.9f), new(5.45f, DeckY, 4.9f)];
    private static readonly Vector3 Dj = new(6.92f, DeckY, 2.01f), Ball = new(-5.88f, 26.9f, 2.0f);
    private static readonly Vector3[] FogMachines = [new(4.2f, FloorY, -0.6f), new(4.2f, FloorY, 4.6f)];
    private static readonly Vector3 Hazer = new(13.7f, DeckY, 7.9f);

    // The deck's top, round from the front's north corner; the front's faces are its first three edges.
    private static readonly Vector2[] Deck = [new(4.749f, -2.005f), new(4.749f, 6.027f), new(7.59f, 8.868f), new(14.45f, 8.868f), new(14.45f, -4.847f), new(7.59f, -4.847f)];
    private static readonly (Vector2 From, Vector2 To)[] Fronts = [(new(7.59f, -4.847f), new(4.749f, -2.005f)), (new(4.749f, -2.005f), new(4.749f, 6.027f)), (new(4.749f, 6.027f), new(7.59f, 8.868f))];
    // The edge's LEDs either side of the logo (StageEdge.Venue).
    private static readonly Vector3[][] EdgeRuns =
    [
        [new(4.749f, EdgeY, 1.001f), new(4.749f, EdgeY, -2.005f), new(7.59f, EdgeY, -4.847f)],
        [new(4.749f, EdgeY, 2.999f), new(4.749f, EdgeY, 6.027f), new(7.59f, EdgeY, 8.868f)],
    ];

    // What the scene spans (u, v at the eye): the stage, a little of the floor; its width over its height.
    private static readonly (float U0, float U1, float V0, float V1) View = Bounds();
    public static float Aspect => (View.U1 - View.U0) / (View.V1 - View.V0);

    public static readonly Vector4 Accent = new(0.0f, 0.94f, 1f, 1f), Magenta = new(1f, 0.25f, 0.8f, 1f);
    private static readonly Vector4 Sky = new(0.035f, 0.045f, 0.08f, 1f), Steel = new(0.42f, 0.45f, 0.52f, 1f),
        SteelDim = new(0.2f, 0.22f, 0.27f, 1f), Body = new(0.12f, 0.13f, 0.16f, 1f), Off = new(0.28f, 0.29f, 0.32f, 1f),
        DeckTop = new(0.10f, 0.11f, 0.14f, 1f), DeckFace = new(0.06f, 0.065f, 0.085f, 1f), FloorDark = new(0.07f, 0.08f, 0.11f, 1f);

    private static Vector3 Across(float yaw) => new(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));

    private static (float, float, float, float) Bounds()
    {
        var points = new List<Vector3>();
        foreach (var d in Deck)
        {
            points.Add(new(d.X, DeckY, d.Y));
            points.Add(new(d.X, FloorY, d.Y));
        }
        foreach (var x in new[] { FrontX, BackX })
            foreach (var z in new[] { NorthZ, SouthZ })
                points.Add(new(x, TrussTop + 0.4f, z));
        points.Add(new(2.8f, FloorY, 2f));
        float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
        foreach (var p in points)
        {
            var (u, v) = Uv(p);
            u0 = MathF.Min(u0, u);
            u1 = MathF.Max(u1, u);
            v0 = MathF.Min(v0, v);
            v1 = MathF.Max(v1, v);
        }
        var padU = (u1 - u0) * 0.04f;
        var padV = (v1 - v0) * 0.05f;
        return (u0 - padU, u1 + padU, v0 - padV, v1 + padV);
    }

    private static (float U, float V) Uv(Vector3 p)
    {
        var d = MathF.Max(0.5f, p.X - Eye.X);
        return ((p.Z - Eye.Z) / d, (Eye.Y - p.Y) / d);
    }

    /// <summary>The part under a point: the smallest box over it (a head over its screen, the ball over the edge), or none.</summary>
    public static string? At(IReadOnlyList<SceneHit> hits, Vector2 point)
    {
        string? found = null;
        var least = float.MaxValue;
        foreach (var hit in hits)
        {
            if (point.X < hit.Min.X || point.Y < hit.Min.Y || point.X > hit.Max.X || point.Y > hit.Max.Y)
                continue;
            var area = (hit.Max.X - hit.Min.X) * (hit.Max.Y - hit.Min.Y);
            if (area < least)
            {
                least = area;
                found = hit.Key;
            }
        }
        return found;
    }

    /// <summary>The scene in a box of this size: what to draw, back to front, and where the mouse lands (see <see cref="At"/>).</summary>
    public static (List<SceneShape> Shapes, List<SceneHit> Hits) Draw(SceneLook look, Vector2 size)
    {
        if (look.Top)
            return DrawTop(look, size);
        var s = new Painter(size);
        s.Fill([Vector2.Zero, new(size.X, 0f), size, new(0f, size.Y)], Sky);
        DrawFloor(s, look);
        DrawDeck(s);

        // The back: the speaker wall, or its screen (down while the wall stands), its span and towers, its heads and laser.
        DrawWall(s, look);
        if (!look.WallUp)
            Screen(s, look, ScreenSpots[0]);
        Span(s, look, new(BackX, 0f, NorthZ), new(BackX, 0f, SouthZ));
        Tower(s, look, BackX, NorthZ);
        Tower(s, look, BackX, SouthZ);
        Span(s, look, new(FrontX, 0f, NorthZ), new(BackX, 0f, NorthZ));
        Span(s, look, new(FrontX, 0f, SouthZ), new(BackX, 0f, SouthZ));
        foreach (var speaker in Speakers.Where(p => p.X > Dj.X))
            Speaker(s, look, speaker);
        Screen(s, look, ScreenSpots[1]);
        Screen(s, look, ScreenSpots[2]);
        Box(s, Hazer + new Vector3(0f, 0.3f, 0f), 0.7f, 0.6f, look.Haze ? Lit(look.ShowColour, 0.35f) : Body, "haze", Steel);

        // On the deck: the DJ, the subs, the moments' nozzles.
        Box(s, Dj + new Vector3(0f, 0.5f, 0f), 1.8f, 1.0f, Body, null, SteelDim);
        s.Text(s.At(Dj + new Vector3(0f, 0.5f, 0f)), "DJ", new(0.6f, 0.62f, 0.7f, 1f));
        foreach (var sub in Subs)
            Sub(s, look, sub);
        if (look.Moments)
        {
            Nozzles(s, Co2, "shot:Co2", new(0.85f, 0.9f, 1f, 1f));
            Nozzles(s, Sparks, "shot:Sparks", look.SparksHeld ? new(1f, 0.85f, 0.3f, 1f) : new(1f, 0.7f, 0.2f, 1f));
            Nozzles(s, Flames, "shot:Flames", new(1f, 0.35f, 0.1f, 1f));
        }

        // The front: its towers and span, the speakers, its heads and laser, the edge's LEDs.
        Tower(s, look, FrontX, NorthZ);
        Tower(s, look, FrontX, SouthZ);
        Span(s, look, new(FrontX, 0f, NorthZ), new(FrontX, 0f, SouthZ));
        foreach (var speaker in Speakers.Where(p => p.X < Dj.X))
            Speaker(s, look, speaker);
        DrawFronts(s, look);
        DrawWaves(s, look);
        // What the floor's doing: from here its tiles are mostly under the picture's foot.
        if (look.FloorNote.Length > 0)
            s.Text(new Vector2(s.Size.X / 2f, s.Size.Y - 12f), look.FloorNote, new(0.55f, 0.58f, 0.68f, 1f));
        if (look.Moments)
        {
            foreach (var machine in FogMachines)
                Box(s, machine + new Vector3(0f, 0.25f, 0f), 0.8f, 0.5f, look.Fog ? Lit(look.ShowColour, 0.3f) : Body, "fog", Steel);
        }

        // The light: beams and lasers over everything, then the fixtures on top.
        DrawBeams(s, look);
        DrawLasers(s, look);
        foreach (var (id, at) in HeadSpots)
            Head(s, look, id, at);
        foreach (var (id, at) in LaserSpots)
            LaserUnit(s, look, id, at);

        // Over the floor, nearest of all: the mirror ball.
        if (look.Moments)
            MirrorBall(s, look);

        // The part under the mouse, outlined.
        if (look.Hovered is { } hovered)
        {
            foreach (var hit in s.Hits)
            {
                if (hit.Key == hovered)
                    s.Frame(hit.Min - new Vector2(2f), hit.Max + new Vector2(2f), Accent);
            }
        }
        return (s.Shapes, s.Hits);
    }

    /// <summary>A floor tile, as wide as the venue's, in its colour now, with a faint seam.</summary>
    private static void FloorTile(Painter s, SceneTile tile)
    {
        const float Half = FloorTiles.TileSize / 2f;
        Vector3 a = new(tile.X + Half, FloorY, tile.Z - Half), b = new(tile.X + Half, FloorY, tile.Z + Half),
            c = new(tile.X - Half, FloorY, tile.Z + Half), d = new(tile.X - Half, FloorY, tile.Z - Half);
        s.Fill([s.At(a), s.At(b), s.At(c), s.At(d)], new Vector4(tile.Colour, 1f));
        s.Line(s.At(a), s.At(b), new(0.14f, 0.16f, 0.21f, 1f), 1f);
        s.Line(s.At(a), s.At(d), new(0.14f, 0.16f, 0.21f, 1f), 1f);
    }

    private static void DrawFloor(Painter s, SceneLook look)
    {
        // The room's floor, then its light tiles as they are now, farthest first.
        s.Fill([s.At(new(4.749f, FloorY, -16f)), s.At(new(4.749f, FloorY, 20f)), s.At(new(-20f, FloorY, 20f)), s.At(new(-20f, FloorY, -16f))], FloorDark);
        foreach (var tile in look.Tiles.Where(t => t.X < 4.749f).OrderByDescending(t => t.X))
            FloorTile(s, tile);
        // The floor answers where it shows under the stage.
        var near = s.At(new Vector3(-3f, FloorY, 2f));
        s.Hit("floor", new(0f, s.At(new Vector3(4.749f, FloorY, 2f)).Y), new(s.Size.X, MathF.Min(s.Size.Y, near.Y + 40f)));

        if (!look.Fog)
            return;
        // Low fog: a soft sheet over the floor in front of the stage.
        var fog = Lit(look.ShowColour, 0.5f) with { W = 0.22f };
        for (var layer = 0; layer < 3; layer++)
        {
            var y = FloorY + 0.25f + layer * 0.3f;
            s.Fill([s.At(new(4.6f, y, -12f)), s.At(new(4.6f, y, 16f)), s.At(new(-14f, y, 16f)), s.At(new(-14f, y, -12f))], fog with { W = 0.12f });
        }
    }

    private static void DrawDeck(Painter s)
    {
        var top = Array.ConvertAll(Deck, d => s.At(new Vector3(d.X, DeckY, d.Y)));
        s.Fill(top, DeckTop);
        for (var i = 0; i < top.Length; i++)
            s.Line(top[i], top[(i + 1) % top.Length], SteelDim, 1f);
    }

    private static void DrawFronts(Painter s, SceneLook look)
    {
        foreach (var (from, to) in Fronts)
        {
            Vector3 a = new(from.X, DeckY, from.Y), b = new(to.X, DeckY, to.Y);
            s.Fill([s.At(a), s.At(b), s.At(b with { Y = FloorY }), s.At(a with { Y = FloorY })], DeckFace);
            s.Line(s.At(a), s.At(b), Steel, 1.5f);
        }

        // The edge's LEDs: lit bars in the show's colour, dark when off. Answers as one.
        var lit = look.Edge;
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var run in EdgeRuns)
        {
            for (var i = 0; i + 1 < run.Length; i++)
            {
                var steps = (int)MathF.Ceiling(Vector3.Distance(run[i], run[i + 1]) / 0.35f);
                for (var k = 0; k < steps; k++)
                {
                    var at = Vector3.Lerp(run[i], run[i + 1], (k + 0.5f) / steps);
                    // Low bands by the logo, high ones out at the wings.
                    var bar = lit ? 0.12f + 0.68f * look.Band(Math.Clamp(MathF.Abs(at.Z - 2f) / 8f, 0f, 1f), at.Z * 1.7f) : 0.08f;
                    Vector2 foot = s.At(at with { Y = EdgeY - 0.3f }), head = s.At(at with { Y = EdgeY - 0.3f + bar });
                    s.Line(foot, head, lit ? Lit(look.ShowColour, 0.9f) : Off, MathF.Max(1.5f, s.Px(at, 0.18f)));
                    min = Vector2.Min(min, Vector2.Min(foot, head));
                    max = Vector2.Max(max, Vector2.Max(foot, head));
                }
            }
        }
        // The logo between the runs (over where the mirror ball hangs in front).
        var logo = s.At(new Vector3(4.749f, EdgeY + 0.75f, 2f));
        s.Text(logo, "GRID", lit ? Magenta : Off);
        s.Hit("edge", min - new Vector2(0f, 3f), max + new Vector2(0f, 3f));
    }

    private static void Span(Painter s, SceneLook look, Vector3 from, Vector3 to)
    {
        // Two chords each side of the line, top and bottom, and the lacing between.
        var colour = look.Truss ? Steel : SteelDim with { W = 0.5f };
        var side = Vector3.Normalize(Vector3.Cross(to - from, Vector3.UnitY)) * ChordOff;
        foreach (var off in new[] { side, -side })
        {
            Vector3 a = from + off, b = to + off;
            s.Line(s.At(a with { Y = TrussTop }), s.At(b with { Y = TrussTop }), colour, 1.2f);
            s.Line(s.At(a with { Y = ChordY }), s.At(b with { Y = ChordY }), colour, 1.2f);
            var steps = (int)(Vector3.Distance(a, b) / 0.5f);
            for (var k = 0; k < steps; k++)
            {
                var p = Vector3.Lerp(a, b, (float)k / steps);
                var q = Vector3.Lerp(a, b, (float)(k + 1) / steps);
                s.Line(s.At(p with { Y = k % 2 == 0 ? ChordY : TrussTop }), s.At(q with { Y = k % 2 == 0 ? TrussTop : ChordY }), colour with { W = colour.W * 0.6f }, 1f);
            }
        }
    }

    private static void Tower(Painter s, SceneLook look, float x, float z)
    {
        var colour = look.Truss ? Steel : SteelDim with { W = 0.5f };
        foreach (var dz in new[] { -ChordOff, ChordOff })
            s.Line(s.At(new(x, DeckY, z + dz)), s.At(new(x, TrussTop, z + dz)), colour, 1.2f);
    }

    private static void Screen(Painter s, SceneLook look, (string Id, Vector3 Bottom, Vector3 Across, float Width) screen)
    {
        var half = screen.Across * (screen.Width / 2f);
        var up = new Vector3(0f, screen.Width / 2f, 0f);
        Vector3 bl = screen.Bottom - half, br = screen.Bottom + half;
        var quad = new[] { s.At(bl + up), s.At(br + up), s.At(br), s.At(bl) };
        var on = look.Screens && look.IsOn(screen.Id);
        var middle = screen.Id == "screen_back";
        var show = look.Resting ? "Logo" : middle ? look.MidShow : look.SideShow;
        if (!on)
        {
            // Gone from the stage (the rig takes a switched-off screen away): a faint dashed outline where it stood,
            // still there to click back on.
            var ghost = Off with { W = 0.55f };
            for (var i = 0; i < 4; i++)
            {
                Vector2 a = quad[i], b = quad[(i + 1) % 4];
                var dashes = Math.Max(2, (int)(Vector2.Distance(a, b) / 9f));
                for (var k = 0; k < dashes; k += 2)
                    s.Line(Vector2.Lerp(a, b, k / (float)dashes), Vector2.Lerp(a, b, (k + 1) / (float)dashes), ghost, 1f);
            }
            s.Text(Centre(quad), "off", ghost);
        }
        else
        {
            s.Fill(quad, Body);
            var inset = Inset(quad, 0.06f);
            s.Fill(inset, new(0.05f, 0.04f, 0.1f, 1f));
            var c = look.ShowColour;
            if (show == "Logo")
            {
                var name = (middle ? look.MidLogo : look.SideLogo).ToUpperInvariant();
                s.Text(Centre(inset), name, Magenta);
            }
            else
            {
                // A spectrum's bars, or a wave line, across the face.
                const int Bars = 12;
                for (var k = 0; k < Bars; k++)
                {
                    var t = (k + 0.5f) / Bars;
                    var level = show == "Spectrum"
                        ? 0.1f + 0.85f * look.Band(t, k * 1.3f)
                        : 0.5f + 0.4f * (look.Band(t, k * 0.9f) - 0.5f) * (k % 2 == 0 ? 1f : -1f);
                    var foot = Vector2.Lerp(inset[3], inset[2], t);
                    var top = Vector2.Lerp(Vector2.Lerp(inset[0], inset[1], t), foot, 1f - level);
                    if (show == "Spectrum")
                        s.Line(foot, top, Lit(c, 0.9f), MathF.Max(1.5f, Vector2.Distance(inset[3], inset[2]) / Bars * 0.6f));
                    else if (k + 1 < Bars)
                    {
                        var t2 = (k + 1.5f) / Bars;
                        var level2 = 0.5f + 0.4f * (look.Band(t2, (k + 1) * 0.9f) - 0.5f) * ((k + 1) % 2 == 0 ? 1f : -1f);
                        var foot2 = Vector2.Lerp(inset[3], inset[2], t2);
                        var top2 = Vector2.Lerp(Vector2.Lerp(inset[0], inset[1], t2), foot2, 1f - level2);
                        s.Line(top, top2, Lit(c, 0.9f), 2f);
                    }
                }
            }
        }
        s.HitQuad(screen.Id, quad);
    }

    private static void Box(Painter s, Vector3 middle, float width, float height, Vector4 fill, string? key, Vector4 edge)
    {
        var half = new Vector3(0f, 0f, width / 2f);
        var up = new Vector3(0f, height / 2f, 0f);
        var quad = new[] { s.At(middle - half + up), s.At(middle + half + up), s.At(middle + half - up), s.At(middle - half - up) };
        s.Fill(quad, fill);
        for (var i = 0; i < 4; i++)
            s.Line(quad[i], quad[(i + 1) % 4], edge, 1f);
        if (key is not null)
            s.HitQuad(key, quad, 3f);
    }

    /// <summary>A hanging speaker: a slim cabinet of boxes down from the truss, each with its meter (highs at the top) when lit.</summary>
    private static void Speaker(Painter s, SceneLook look, Vector3 top)
    {
        const int Boxes = 4;
        for (var k = 0; k < Boxes; k++)
        {
            var middle = top - new Vector3(0f, 0.2f + k * 0.34f, 0f);
            var half = new Vector3(0f, 0f, 0.26f - k * 0.02f);
            var up = new Vector3(0f, 0.15f, 0f);
            var quad = new[] { s.At(middle - half + up), s.At(middle + half + up), s.At(middle + half - up), s.At(middle - half - up) };
            s.Fill(quad, new(0.05f, 0.055f, 0.07f, 1f));
            s.Line(quad[3], quad[2], SteelDim, 1f);
            if (look.SpeakerLights && look.Truss)
            {
                var level = 0.12f + 0.88f * look.Band(1f - k / (float)(Boxes - 1), k * 1.1f + top.Z);
                Vector2 a = Vector2.Lerp(quad[0], quad[1], 0.5f - 0.45f * level), b = Vector2.Lerp(quad[0], quad[1], 0.5f + 0.45f * level);
                var drop = (quad[3] - quad[0]) * 0.5f;
                s.Line(a + drop, b + drop, Lit(look.SpeakerColour, 0.95f), MathF.Max(1.5f, s.Px(middle, 0.05f)));
            }
            s.HitQuad("speakers", quad, 2f);
        }
    }

    /// <summary>A sub on the stage: its cabinet, its two woofers, rings round them when lit (wider with the bass).</summary>
    private static void Sub(Painter s, SceneLook look, Vector3 foot)
    {
        Box(s, foot + new Vector3(0f, 0.35f, 0f), 1.2f, 0.7f, Body, "speakers", SteelDim);
        var bass = look.Band(0f, foot.Z);
        foreach (var side in new[] { -0.28f, 0.28f })
        {
            var at = foot + new Vector3(-0.43f, 0.34f, side);
            var middle = s.At(at);
            if (look.SpeakerLights && look.Truss)
                s.Circle(middle, MathF.Max(2f, s.Px(at, 0.255f + 0.03f * bass)), Lit(look.SpeakerColour, 0.6f + 0.4f * bass));
            s.Circle(middle, MathF.Max(1.5f, s.Px(at, 0.22f)), new(0.03f, 0.03f, 0.04f, 1f));
            s.Circle(middle, MathF.Max(1f, s.Px(at, 0.07f)), Off);
        }
    }

    /// <summary>The waves in flight: flat rings thrown forward from the subs, rings round the hanging speakers widening, all fading.</summary>
    private static void DrawWaves(Painter s, SceneLook look)
    {
        if (!look.SpeakerWaves || !look.Truss)
            return;
        const int Steps = 24;
        foreach (var p in look.Waves)
        {
            var spread = 1f - (1f - p) * (1f - p);
            var colour = Lit(look.SpeakerColour, 1f) with { W = 0.85f * (1f - p) };
            void Ring(Vector3 centre, float radius, float tall)
            {
                for (var k = 0; k < Steps; k++)
                {
                    float a0 = MathF.Tau * k / Steps, a1 = MathF.Tau * (k + 1) / Steps;
                    Vector3 from = centre + new Vector3(0f, MathF.Sin(a0) * tall, MathF.Cos(a0) * radius), to = centre + new Vector3(0f, MathF.Sin(a1) * tall, MathF.Cos(a1) * radius);
                    s.Line(s.At(from), s.At(to), colour, MathF.Max(1f, 2.5f * (1f - p)));
                }
            }
            foreach (var sub in Subs)
                Ring(sub + new Vector3(-0.43f - 4f * spread, 0.34f, 0f), 0.6f + 0.4f * spread, 0.32f);
            foreach (var speaker in Speakers)
            {
                var radius = 0.55f + 1.6f * spread;
                Ring(speaker + new Vector3(-1.2f * spread, -0.9f, 0f), radius, radius);
            }
            if (WallMiddle(look) is { } wall)
                Ring(wall + new Vector3(-3.5f * spread, 1f, 0f), 1f + 2f * spread, 1f + 2f * spread);
        }
    }

    /// <summary>The standing stacks' faces' middle, where the wall's wave leaves (none while it's down).</summary>
    private static Vector3? WallMiddle(SceneLook look)
    {
        if (!look.WallUp)
            return null;
        var standing = look.WallStacks.Where(w => look.IsOn(w.Id)).ToList();
        return standing.Aggregate(Vector3.Zero, (sum, w) => sum + w.Face) / standing.Count;
    }

    /// <summary>A speaker's ring on the wall: lit by its band (the bass for the subs and the 15"), round its dark cone.</summary>
    private static float WallBand(SceneLook look, WallDriver driver, float phase)
        => look.Band(driver.Kind switch { "sub_18" => 0f, "woofer_15" => 0.12f, "mid_12" => 0.3f, "mid_10" => 0.4f, "mid_8" => 0.5f, "mid_6" => 0.62f, _ => 0.85f }, phase);

    /// <summary>
    /// The speaker wall as the floor sees it, while it's up: each stack's front with its speakers (their rings lit with the
    /// speakers' lights) and the middle one's LED panel; a stack switched off a dashed outline to click back on.
    /// </summary>
    private static void DrawWall(Painter s, SceneLook look)
    {
        if (!look.Wall || !look.Truss)
            return;
        foreach (var stack in look.WallStacks)
        {
            var across = Vector3.Cross(Vector3.UnitY, stack.Facing) * (stack.Width / 2f);
            var up = new Vector3(0f, stack.Height / 2f, 0f);
            var quad = new[] { s.At(stack.Face - across + up), s.At(stack.Face + across + up), s.At(stack.Face + across - up), s.At(stack.Face - across - up) };
            if (!look.IsOn(stack.Id))
            {
                var ghost = Off with { W = 0.55f };
                for (var i = 0; i < 4; i++)
                {
                    Vector2 a = quad[i], b = quad[(i + 1) % 4];
                    var dashes = Math.Max(2, (int)(Vector2.Distance(a, b) / 9f));
                    for (var k = 0; k < dashes; k += 2)
                        s.Line(Vector2.Lerp(a, b, k / (float)dashes), Vector2.Lerp(a, b, (k + 1) / (float)dashes), ghost, 1f);
                }
                s.Text(Centre(quad), "off", ghost);
                s.HitQuad(stack.Id, quad, 2f);
                continue;
            }
            s.Fill(quad, new(0.045f, 0.05f, 0.065f, 1f));
            for (var i = 0; i < 4; i++)
                s.Line(quad[i], quad[(i + 1) % 4], SteelDim, 1f);
            var lit = look.SpeakerLights;
            foreach (var driver in stack.Drivers)
            {
                var middle = s.At(driver.Middle);
                if (lit)
                {
                    var level = WallBand(look, driver, driver.Middle.Y * 2.3f + driver.Middle.Z);
                    s.Circle(middle, MathF.Max(1.5f, s.Px(driver.Middle, driver.Free)), Lit(look.SpeakerColour, 0.45f + 0.55f * level));
                }
                s.Circle(middle, MathF.Max(1f, s.Px(driver.Middle, driver.Radius)), new(0.03f, 0.03f, 0.04f, 1f));
                s.Circle(middle, MathF.Max(0.5f, s.Px(driver.Middle, driver.Radius * 0.3f)), Off);
            }
            if (lit)
                foreach (var horn in stack.Horns)
                    Horn(s, look, horn);
            if (stack.Panel is { } panel)
            {
                var side = panel.Across * (panel.Width / 2f);
                var tall = panel.Up * (panel.Height / 2f);
                var face = new[] { s.At(panel.Middle - side + tall), s.At(panel.Middle + side + tall), s.At(panel.Middle + side - tall), s.At(panel.Middle - side - tall) };
                s.Fill(face, new(0.05f, 0.04f, 0.1f, 1f));
                if (lit)
                {
                    const int Bars = 8;
                    for (var k = 0; k < Bars; k++)
                    {
                        var t = (k + 0.5f) / Bars;
                        var level = 0.08f + 0.85f * look.Band(t, k * 1.3f);
                        var foot = Vector2.Lerp(face[3], face[2], t);
                        var top = Vector2.Lerp(Vector2.Lerp(face[0], face[1], t), foot, 1f - level);
                        s.Line(foot, top, Lit(look.ShowColour, 0.9f), MathF.Max(1.5f, Vector2.Distance(face[3], face[2]) / Bars * 0.6f));
                    }
                }
            }
            s.HitQuad(stack.Id, quad, 2f);
        }
    }

    /// <summary>A horn's light: its throat's slot, and the light up its four corners, fading out to the mouth.</summary>
    private static void Horn(Painter s, SceneLook look, WallHorn horn)
    {
        const int Steps = 6;
        Vector3 Corner(float t, float sx, float sy)
        {
            var k = MathF.Pow(t, horn.FlarePower);
            var w = horn.ThroatWidth + (horn.Width - horn.ThroatWidth) * k;
            var h = horn.ThroatHeight + (horn.Height - horn.ThroatHeight) * k;
            return horn.Mouth - horn.Facing * (horn.Depth * (1f - t)) + horn.Across * (sx * w / 2f) + horn.Up * (sy * h / 2f);
        }
        var throat = new[] { s.At(Corner(0f, -1f, 1f)), s.At(Corner(0f, 1f, 1f)), s.At(Corner(0f, 1f, -1f)), s.At(Corner(0f, -1f, -1f)) };
        s.Fill(throat, Lit(look.HornColour, look.HornLevel));
        foreach (var (sx, sy) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
            for (var k = 0; k < Steps; k++)
            {
                float t0 = k / (float)Steps, t1 = (k + 1) / (float)Steps;
                var from = Corner(t0, sx, sy);
                var glow = 0.95f * (1f - (t0 + t1) / 2f) * look.HornLevel;
                s.Line(s.At(from), s.At(Corner(t1, sx, sy)), Lit(look.HornColour, glow), MathF.Max(1f, s.Px(from, 0.012f)));
            }
    }

    private static void Nozzles(Painter s, Vector3[] spots, string key, Vector4 colour)
    {
        foreach (var spot in spots)
        {
            var foot = s.At(spot);
            var top = s.At(spot + new Vector3(0f, 0.45f, 0f));
            var width = MathF.Max(3f, s.Px(spot, 0.32f));
            s.Line(foot, top, Body, width);
            s.Circle(top, MathF.Max(2f, width * 0.45f), colour);
            s.Hit(key, Vector2.Min(foot, top) - new Vector2(width), Vector2.Max(foot, top) + new Vector2(width));
        }
    }

    private static void DrawBeams(Painter s, SceneLook look)
    {
        var tan = MathF.Tan(look.ConeDegrees * MathF.PI / 360f);
        foreach (var head in look.Heads)
        {
            if (!look.IsOn(head.Id) || head.Brightness <= 0.02f)
                continue;
            var reach = MathF.Min(MathF.Max(head.Throw, 1f), 14f);
            var end = head.Lens + head.Way * reach;
            Vector2 a = s.At(head.Lens), b = s.At(end);
            var along = b - a;
            if (along.LengthSquared() < 1f)
                continue;
            var across = Vector2.Normalize(new Vector2(-along.Y, along.X));
            var wide = MathF.Max(2f, s.Px(end, reach * tan));
            var colour = Lit(head.Colour, 1f) with { W = 0.28f * Math.Clamp(head.Brightness, 0f, 1f) };
            s.Fill([a - across * 1.5f, a + across * 1.5f, b + across * wide, b - across * wide], colour);
        }
    }

    private static void DrawLasers(Painter s, SceneLook look)
    {
        var colour = Lit(look.LaserColour, 1f) with { W = 0.85f };
        foreach (var (id, at) in LaserSpots)
        {
            if (!look.IsOn(id) || !look.LaserEnds.TryGetValue(id, out var ends))
                continue;
            var from = s.At(at - new Vector3(0f, 0.25f, 0f));
            foreach (var end in ends)
                s.Line(from, s.At(end), colour, 1.2f);
        }
    }

    private static void Head(Painter s, SceneLook look, string id, Vector3 at)
    {
        // A yoke hanging from the chord and its lens: lit in its colour now, dark while off.
        var on = look.IsOn(id);
        var live = Find(look.Heads, h => h.Id == id);
        var lens = live.Id is null ? at - new Vector3(0f, 0.55f, 0f) : live.Lens;
        var r = MathF.Max(4f, s.Px(at, 0.3f));
        var top = s.At(at);
        var centre = s.At(lens);
        s.Line(top, centre, Body, r * 1.2f);
        s.Circle(centre, r, Body);
        var colour = !on ? Off
            : live.Id is null ? Lit(look.ShowColour, 0.8f)
            : Lit(live.Colour, 0.35f + 0.65f * Math.Clamp(live.Brightness, 0f, 1f));
        s.Circle(centre, r * 0.65f, colour);
        if (!on)
            s.Line(centre - new Vector2(r * 0.7f), centre + new Vector2(r * 0.7f), new(0.9f, 0.3f, 0.3f, 1f), 1.5f);
        s.Hit(id, Vector2.Min(top, centre) - new Vector2(r + 2f), Vector2.Max(top, centre) + new Vector2(r + 2f));
    }

    private static void LaserUnit(Painter s, SceneLook look, string id, Vector3 at)
    {
        var on = look.IsOn(id);
        var middle = at - new Vector3(0f, 0.2f, 0f);
        var w = MathF.Max(5f, s.Px(at, 0.5f));
        var h = MathF.Max(3.5f, s.Px(at, 0.3f));
        var c = s.At(middle);
        var quad = new[] { c + new Vector2(-w / 2f, -h / 2f), c + new Vector2(w / 2f, -h / 2f), c + new Vector2(w / 2f, h / 2f), c + new Vector2(-w / 2f, h / 2f) };
        s.Fill(quad, Body);
        s.Circle(c + new Vector2(0f, h * 0.15f), h * 0.32f, on ? Lit(look.LaserColour, 1f) : Off);
        if (!on)
            s.Line(quad[0], quad[2], new(0.9f, 0.3f, 0.3f, 1f), 1.5f);
        s.HitQuad(id, quad, 3f);
    }

    private static void MirrorBall(Painter s, SceneLook look)
    {
        // Drawn smaller than it stands (it hangs over the floor, near the eye, in front of the stage's middle).
        var centre = s.At(Ball);
        var r = Math.Clamp(s.Px(Ball, 0.6f) * 0.4f, 6f, 13f);
        s.Line(centre - new Vector2(0f, r * 2.2f), centre, SteelDim, 1f);
        s.Circle(centre, r, look.Ball ? new(0.75f, 0.78f, 0.85f, 1f) : new(0.3f, 0.31f, 0.35f, 1f));
        // Its facets, turning while it's on.
        for (var k = 0; k < 6; k++)
        {
            var angle = k * MathF.PI / 3f + (look.Ball ? look.Seconds * 0.8f : 0f);
            var spot = centre + new Vector2(MathF.Cos(angle) * r * 0.55f, MathF.Sin(angle) * r * 0.35f);
            s.Circle(spot, MathF.Max(1f, r * 0.13f), look.Ball ? new(1f, 1f, 1f, 1f) : new(0.4f, 0.41f, 0.45f, 1f));
        }
        s.Hit("ball", centre - new Vector2(r + 2f), centre + new Vector2(r + 2f));
    }

    private static Vector4 Lit(Vector3 colour, float strength)
    {
        var c = Vector3.Clamp(colour, Vector3.Zero, new Vector3(1f)) * strength;
        return new(c.X, c.Y, c.Z, 1f);
    }

    private static Vector2[] Inset(Vector2[] quad, float by)
    {
        var middle = Centre(quad);
        return Array.ConvertAll(quad, p => Vector2.Lerp(p, middle, by));
    }

    private static Vector2 Centre(Vector2[] points)
    {
        var sum = Vector2.Zero;
        foreach (var p in points)
            sum += p;
        return sum / points.Length;
    }

    private static T Find<T>(IReadOnlyList<T> list, Func<T, bool> match)
    {
        foreach (var item in list)
        {
            if (match(item))
                return item;
        }
        return default!;
    }

    /// <summary>The shapes and hit boxes, in the box's pixels: seen from the eye, or (top) from straight above, north up.</summary>
    private sealed class Painter(Vector2 size, bool top = false)
    {
        public readonly List<SceneShape> Shapes = [];
        public readonly List<SceneHit> Hits = [];
        public Vector2 Size => size;
        private readonly float fit = top
            ? MathF.Min(size.X / (Plan.X1 - Plan.X0), size.Y / (Plan.Z1 - Plan.Z0))
            : MathF.Min(size.X / (View.U1 - View.U0), size.Y / (View.V1 - View.V0));

        public Vector2 At(Vector3 p)
        {
            if (top)
                return size / 2f + new Vector2(p.X - (Plan.X0 + Plan.X1) / 2f, p.Z - (Plan.Z0 + Plan.Z1) / 2f) * fit;
            var (u, v) = Uv(p);
            var middle = new Vector2((View.U0 + View.U1) / 2f, (View.V0 + View.V1) / 2f);
            return size / 2f + (new Vector2(u, v) - middle) * fit;
        }

        /// <summary>A length (yalms) at a point, in pixels.</summary>
        public float Px(Vector3 p, float length) => top ? length * fit : length * fit / MathF.Max(0.5f, p.X - Eye.X);

        public void Fill(Vector2[] points, Vector4 colour) => Shapes.Add(new(ShapeKind.Fill, points, colour));
        public void Line(Vector2 a, Vector2 b, Vector4 colour, float width) => Shapes.Add(new(ShapeKind.Line, [a, b], colour, width));
        public void Circle(Vector2 centre, float radius, Vector4 colour) => Shapes.Add(new(ShapeKind.Circle, [centre], colour, radius));
        public void Frame(Vector2 min, Vector2 max, Vector4 colour) => Shapes.Add(new(ShapeKind.Frame, [min, max], colour, 1.5f));
        public void Text(Vector2 at, string text, Vector4 colour) => Shapes.Add(new(ShapeKind.Text, [at], colour, 1f, text));
        public void Hit(string key, Vector2 min, Vector2 max) => Hits.Add(new(key, min, max));

        public void HitQuad(string key, Vector2[] quad, float grow = 0f)
        {
            var min = new Vector2(float.MaxValue);
            var max = new Vector2(float.MinValue);
            foreach (var p in quad)
            {
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            Hits.Add(new(key, min - new Vector2(grow), max + new Vector2(grow)));
        }
    }
}
