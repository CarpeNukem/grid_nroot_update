using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GridNrootUpdate.Stage;

/// <summary>
/// SCENE from above (the owner, 2026-12-11: "maybe stage control can be from the top projection"): a plan of the stage
/// and the front of the floor, north up and east to the right as on the game's map, so the stage stands on the right
/// and the floor faces it from the left. Nothing hides anything from up here: every spotlight, laser, screen, speaker
/// and nozzle has its own spot to click. The light shows where it lands: each spotlight's pool on the floor, the lasers'
/// lines out over the crowd, the speakers' waves going out as arcs.
/// </summary>
internal static partial class StageScene
{
    // What the plan spans (yalms, house frame): from the mirror ball over the floor to the stage's back, the stage's
    // north wing to its south wing.
    private static readonly (float X0, float X1, float Z0, float Z1) Plan = (-8.6f, 15.3f, -5.7f, 9.7f);

    /// <summary>The plan's width over its height.</summary>
    public static float TopAspect => (Plan.X1 - Plan.X0) / (Plan.Z1 - Plan.Z0);

    // The hanging speakers' turns (placements.json: PA1..PA4, in Speakers' order) and the subs' (both face the floor).
    private static readonly float[] SpeakerYaws = [-2.356f, -0.785f, 2.356f, 0.785f];
    private const float SubYaw = -1.5708f;

    private static (List<SceneShape> Shapes, List<SceneHit> Hits) DrawTop(SceneLook look, Vector2 size)
    {
        var s = new Painter(size, top: true);
        s.Fill([Vector2.Zero, new(size.X, 0f), size, new(0f, size.Y)], Sky);
        PlanFloor(s, look);
        PlanDeck(s, look);
        PlanPools(s, look);
        PlanWall(s, look);
        foreach (var screen in ScreenSpots)
        {
            // The back screen is down while the speaker wall stands.
            if (screen.Id != "screen_back" || !look.WallUp)
                PlanScreen(s, look, screen);
        }

        // On the deck: the DJ, the subs, the moments' nozzles; the hazer at the back, the fog machines on the floor.
        var dj = s.At(Dj);
        s.Circle(dj, MathF.Max(5f, s.Px(Dj, 0.4f)), Body);
        s.Text(dj, "DJ", new(0.6f, 0.62f, 0.7f, 1f));
        foreach (var sub in Subs)
            PlanSub(s, look, sub);
        if (look.Moments)
        {
            PlanNozzles(s, Co2, "shot:Co2", new(0.85f, 0.9f, 1f, 1f));
            PlanNozzles(s, Sparks, "shot:Sparks", look.SparksHeld ? new(1f, 0.85f, 0.3f, 1f) : new(1f, 0.7f, 0.2f, 1f));
            PlanNozzles(s, Flames, "shot:Flames", new(1f, 0.35f, 0.1f, 1f));
            foreach (var machine in FogMachines)
                PlanBox(s, machine, 0.4f, 0.7f, SubYaw, look.Fog ? Lit(look.ShowColour, 0.35f) : Body, "fog");
        }
        PlanBox(s, Hazer, 0.6f, 0.6f, SubYaw, look.Haze ? Lit(look.ShowColour, 0.35f) : Body, "haze");

        // The truss over it all, its speakers, the speakers' waves, the lasers' lines, then the fixtures on top.
        PlanTruss(s, look);
        for (var i = 0; i < Speakers.Length; i++)
            PlanSpeaker(s, look, Speakers[i], SpeakerYaws[i]);
        PlanWaves(s, look);
        PlanLasers(s, look);
        foreach (var (id, at) in HeadSpots)
            PlanHead(s, look, id, at);
        foreach (var (id, at) in LaserSpots)
            PlanLaserUnit(s, look, id, at);
        if (look.Moments)
            PlanBall(s, look);

        // Which way is which.
        var north = new Vector2(14f, 14f);
        s.Line(north + new Vector2(0f, 9f), north - new Vector2(0f, 7f), SteelDim, 1.5f);
        s.Line(north - new Vector2(0f, 7f), north + new Vector2(-4f, -2f), SteelDim, 1.5f);
        s.Line(north - new Vector2(0f, 7f), north + new Vector2(4f, -2f), SteelDim, 1.5f);
        s.Text(north + new Vector2(0f, 18f), "N", SteelDim);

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

    private static void PlanFloor(Painter s, SceneLook look)
    {
        // The room's floor, then the dance floor's light tiles where they really are, as they are now (the owner,
        // 2026-12-11: "why there is no such floor effect but it's shown": this drew a made-up chequer of its own).
        s.Fill([s.At(new(4.749f, FloorY, Plan.Z0)), s.At(new(4.749f, FloorY, Plan.Z1)), s.At(new(Plan.X0, FloorY, Plan.Z1)), s.At(new(Plan.X0, FloorY, Plan.Z0))], FloorDark);
        foreach (var tile in look.Tiles)
            FloorTile(s, tile);
        s.Hit("floor", s.At(new Vector3(Plan.X0, FloorY, Plan.Z0)), s.At(new Vector3(4.749f, FloorY, Plan.Z1)));
        s.Text(s.At(new Vector3(-1.5f, FloorY, Plan.Z1 - 0.7f)), look.FloorNote.Length > 0 ? look.FloorNote : "DANCE FLOOR", new(0.42f, 0.45f, 0.55f, 1f));
        if (look.Fog)
            s.Fill([s.At(new(4.6f, FloorY, Plan.Z0)), s.At(new(4.6f, FloorY, Plan.Z1)), s.At(new(Plan.X0, FloorY, Plan.Z1)), s.At(new(Plan.X0, FloorY, Plan.Z0))],
                Lit(look.ShowColour, 0.5f) with { W = 0.16f });
    }

    private static void PlanDeck(Painter s, SceneLook look)
    {
        var top = Array.ConvertAll(Deck, d => s.At(new Vector3(d.X, DeckY, d.Y)));
        s.Fill(top, DeckTop);
        for (var i = 0; i < top.Length; i++)
            s.Line(top[i], top[(i + 1) % top.Length], SteelDim, 1f);

        // The edge's LEDs along the front, brighter where their band is louder; each piece answers for the edge.
        var lit = look.Edge;
        foreach (var run in EdgeRuns)
        {
            for (var i = 0; i + 1 < run.Length; i++)
            {
                var steps = (int)MathF.Ceiling(Vector3.Distance(run[i], run[i + 1]) / 0.35f);
                for (var k = 0; k < steps; k++)
                {
                    Vector3 a = Vector3.Lerp(run[i], run[i + 1], (k + 0.12f) / steps), b = Vector3.Lerp(run[i], run[i + 1], (k + 0.88f) / steps);
                    var level = lit ? 0.25f + 0.75f * look.Band(Math.Clamp(MathF.Abs(a.Z - 2f) / 8f, 0f, 1f), a.Z * 1.7f) : 0f;
                    Vector2 pa = s.At(a), pb = s.At(b);
                    s.Line(pa, pb, lit ? Lit(look.ShowColour, level) : Off, MathF.Max(2f, s.Px(a, 0.14f)));
                    s.Hit("edge", Vector2.Min(pa, pb) - new Vector2(4f), Vector2.Max(pa, pb) + new Vector2(4f));
                }
            }
        }
        var logo = s.At(new Vector3(4.15f, DeckY, 2f));
        s.Text(logo, "GRID", lit ? Magenta : Off);
        s.Hit("edge", logo - new Vector2(16f, 7f), logo + new Vector2(16f, 7f));
    }

    /// <summary>Where each spotlight lands: a wedge of its light from the head to a pool on the floor.</summary>
    private static void PlanPools(Painter s, SceneLook look)
    {
        var tan = MathF.Tan(look.ConeDegrees * MathF.PI / 360f);
        foreach (var head in look.Heads)
        {
            if (!look.IsOn(head.Id) || head.Brightness <= 0.02f)
                continue;
            var reach = Math.Clamp(head.Throw, 1f, 20f);
            var land = head.Lens + head.Way * reach;
            Vector2 a = s.At(head.Lens), b = s.At(land);
            var radius = MathF.Max(3f, s.Px(land, reach * tan));
            var glow = Lit(head.Colour, 1f);
            var strength = Math.Clamp(head.Brightness, 0f, 1f);
            var along = b - a;
            if (along.LengthSquared() > 1f)
            {
                var across = Vector2.Normalize(new Vector2(-along.Y, along.X)) * radius;
                s.Fill([a, b + across, b - across], glow with { W = 0.12f * strength });
            }
            s.Circle(b, radius, glow with { W = 0.35f * strength });
        }
    }

    private static void PlanScreen(Painter s, SceneLook look, (string Id, Vector3 Bottom, Vector3 Across, float Width) screen)
    {
        // The screen seen from above: a slim bar across its width, its face towards the floor.
        var half = screen.Across * (screen.Width / 2f);
        var facing = Vector3.Cross(screen.Across, Vector3.UnitY);
        if (Vector3.Dot(facing, new Vector3(-1f, 0f, 0f)) < 0f)
            facing = -facing;
        var depth = facing * 0.12f;
        var quad = new[] { s.At(screen.Bottom - half - depth), s.At(screen.Bottom + half - depth), s.At(screen.Bottom + half + depth), s.At(screen.Bottom - half + depth) };
        var on = look.Screens && look.IsOn(screen.Id);
        var middle = screen.Id == "screen_back";
        // No names on them up here (the side screens stand under the spans): hovering one says what it shows.
        if (!on)
        {
            var ghost = Off with { W = 0.55f };
            for (var i = 0; i < 4; i++)
            {
                Vector2 a = quad[i], b = quad[(i + 1) % 4];
                var dashes = Math.Max(2, (int)(Vector2.Distance(a, b) / 7f));
                for (var k = 0; k < dashes; k += 2)
                    s.Line(Vector2.Lerp(a, b, k / (float)dashes), Vector2.Lerp(a, b, (k + 1) / (float)dashes), ghost, 1f);
            }
            s.Text(Centre(quad), "off", ghost);
        }
        else
        {
            s.Fill(quad, Body);
            var show = look.Resting ? "Logo" : middle ? look.MidShow : look.SideShow;
            var face = show == "Logo" ? Magenta : Lit(look.ShowColour, 0.6f + 0.4f * look.Band(0.3f, screen.Bottom.Z));
            s.Line(quad[3], quad[2], face, MathF.Max(2f, s.Px(screen.Bottom, 0.1f)));
        }
        s.HitQuad(screen.Id, quad, 5f);
    }

    /// <summary>A box seen from above, <paramref name="deep"/> along the way it faces (its yaw: +z turned about +y) and <paramref name="wide"/> across.</summary>
    private static void PlanBox(Painter s, Vector3 middle, float deep, float wide, float yaw, Vector4 fill, string? key)
    {
        var right = Across(yaw) * (wide / 2f);
        var forward = new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw)) * (deep / 2f);
        var quad = new[] { s.At(middle - right - forward), s.At(middle + right - forward), s.At(middle + right + forward), s.At(middle - right + forward) };
        s.Fill(quad, fill);
        for (var i = 0; i < 4; i++)
            s.Line(quad[i], quad[(i + 1) % 4], Steel, 1f);
        if (key is not null)
            s.HitQuad(key, quad, 3f);
    }

    private static void PlanSub(Painter s, SceneLook look, Vector3 at)
    {
        // A sub: 1.2 across, 0.85 deep, its face to the floor; its rings show as a glow along that face.
        PlanBox(s, at, 0.85f, 1.2f, SubYaw, Body, "speakers");
        if (!(look.SpeakerLights && look.Truss))
            return;
        var bass = look.Band(0f, at.Z);
        var face = new Vector3(MathF.Sin(SubYaw), 0f, MathF.Cos(SubYaw)) * 0.47f;
        foreach (var side in new[] { -0.28f, 0.28f })
        {
            var ring = at + face + Across(SubYaw) * side;
            var half = Across(SubYaw) * (0.26f + 0.03f * bass);
            s.Line(s.At(ring - half), s.At(ring + half), Lit(look.SpeakerColour, 0.55f + 0.45f * bass), MathF.Max(2f, s.Px(ring, 0.06f + 0.05f * bass)));
        }
    }

    private static void PlanSpeaker(Painter s, SceneLook look, Vector3 pick, float yaw)
    {
        // A line array hangs from its pick: a cabinet a yalm across at the front, narrower at the back, and its meter.
        Vector3 right = Across(yaw), forward = new(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
        var quad = new[]
        {
            s.At(pick - right * 0.5f + forward * 0.24f), s.At(pick + right * 0.5f + forward * 0.24f),
            s.At(pick + right * 0.36f - forward * 0.24f), s.At(pick - right * 0.36f - forward * 0.24f),
        };
        s.Fill(quad, new(0.05f, 0.055f, 0.07f, 1f));
        for (var i = 0; i < 4; i++)
            s.Line(quad[i], quad[(i + 1) % 4], SteelDim, 1f);
        if (look.SpeakerLights && look.Truss)
        {
            var level = 0.15f + 0.85f * look.Band(0.5f, pick.Z + pick.X);
            var front = pick + forward * 0.3f;
            s.Line(s.At(front - right * (0.45f * level)), s.At(front + right * (0.45f * level)), Lit(look.SpeakerColour, 0.95f), MathF.Max(2f, s.Px(front, 0.08f)));
        }
        s.HitQuad("speakers", quad, 3f);
    }

    /// <summary>The waves in flight, as arcs going out from each speaker's face (the sound-wave sign, seen from above).</summary>
    private static void PlanWaves(Painter s, SceneLook look)
    {
        if (!look.SpeakerWaves || !look.Truss)
            return;
        foreach (var p in look.Waves)
        {
            var spread = 1f - (1f - p) * (1f - p);
            var colour = Lit(look.SpeakerColour, 1f) with { W = 0.9f * (1f - p) };
            var width = MathF.Max(1f, 3f * (1f - p));
            // A sub's ring, thrown forward: seen from above, a line across moving out.
            foreach (var sub in Subs)
            {
                var ahead = sub + new Vector3(MathF.Sin(SubYaw), 0f, MathF.Cos(SubYaw)) * (0.45f + 4f * spread);
                var half = Across(SubYaw) * (0.6f + 0.4f * spread);
                s.Line(s.At(ahead - half), s.At(ahead + half), colour, width);
            }
            for (var i = 0; i < Speakers.Length; i++)
            {
                var yaw = SpeakerYaws[i];
                Arc(s, Speakers[i] + new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw)) * 0.3f, yaw, 0.35f + 2.8f * spread, 40f, colour, width);
            }
            if (WallMiddle(look) is { } wall)
                Arc(s, wall + new Vector3(-0.1f - 3.5f * spread, 0f, 0f), -MathF.PI / 2f, 1f + 2f * spread, 50f, colour, width);
        }
    }

    /// <summary>The speaker wall from above, while it's up: each stack's box, its front lit with the bass; a stack switched off dashed.</summary>
    private static void PlanWall(Painter s, SceneLook look)
    {
        if (!look.Wall || !look.Truss)
            return;
        foreach (var stack in look.WallStacks)
        {
            var yaw = MathF.Atan2(stack.Facing.X, stack.Facing.Z);
            var deep = stack.Box.Half.Z * 2f - 0.04f;
            if (look.IsOn(stack.Id))
            {
                PlanBox(s, stack.Box.Centre, deep, stack.Width, yaw, Body, stack.Id);
                if (look.SpeakerLights)
                {
                    var half = Vector3.Cross(Vector3.UnitY, stack.Facing) * (stack.Width * 0.42f);
                    var bass = look.Band(0f, stack.Face.Z);
                    s.Line(s.At(stack.Face - half), s.At(stack.Face + half), Lit(look.SpeakerColour, 0.55f + 0.45f * bass), MathF.Max(2f, s.Px(stack.Face, 0.06f + 0.05f * bass)));
                }
                continue;
            }
            var right = Across(yaw) * (stack.Width / 2f);
            var forward = stack.Facing * (deep / 2f);
            var c = stack.Box.Centre;
            var quad = new[] { s.At(c - right - forward), s.At(c + right - forward), s.At(c + right + forward), s.At(c - right + forward) };
            var ghost = Off with { W = 0.55f };
            for (var i = 0; i < 4; i++)
            {
                Vector2 a = quad[i], b = quad[(i + 1) % 4];
                var dashes = Math.Max(2, (int)(Vector2.Distance(a, b) / 7f));
                for (var k = 0; k < dashes; k += 2)
                    s.Line(Vector2.Lerp(a, b, k / (float)dashes), Vector2.Lerp(a, b, (k + 1) / (float)dashes), ghost, 1f);
            }
            s.HitQuad(stack.Id, quad, 3f);
        }
    }

    private static void Arc(Painter s, Vector3 centre, float yaw, float radius, float halfDegrees, Vector4 colour, float width)
    {
        const int Steps = 10;
        var half = halfDegrees * MathF.PI / 180f;
        Vector3 Point(float a) => centre + new Vector3(MathF.Sin(yaw + a), 0f, MathF.Cos(yaw + a)) * radius;
        for (var k = 0; k < Steps; k++)
            s.Line(s.At(Point(-half + 2f * half * k / Steps)), s.At(Point(-half + 2f * half * (k + 1) / Steps)), colour, width);
    }

    private static void PlanTruss(Painter s, SceneLook look)
    {
        var colour = look.Truss ? Steel : SteelDim with { W = 0.5f };
        void Span(Vector3 from, Vector3 to)
        {
            var side = Vector3.Normalize(Vector3.Cross(to - from, Vector3.UnitY)) * ChordOff;
            Vector3 a = from + side, b = to + side, c = from - side, d = to - side;
            s.Line(s.At(a), s.At(b), colour, 1.2f);
            s.Line(s.At(c), s.At(d), colour, 1.2f);
            var steps = (int)(Vector3.Distance(from, to) / 0.5f);
            for (var k = 0; k < steps; k++)
            {
                var p = Vector3.Lerp(k % 2 == 0 ? a : c, k % 2 == 0 ? b : d, (float)k / steps);
                var q = Vector3.Lerp(k % 2 == 0 ? c : a, k % 2 == 0 ? d : b, (float)(k + 1) / steps);
                s.Line(s.At(p), s.At(q), colour with { W = colour.W * 0.5f }, 1f);
            }
        }
        Span(new(FrontX, TrussTop, NorthZ), new(FrontX, TrussTop, SouthZ));
        Span(new(BackX, TrussTop, NorthZ), new(BackX, TrussTop, SouthZ));
        Span(new(FrontX, TrussTop, NorthZ), new(BackX, TrussTop, NorthZ));
        Span(new(FrontX, TrussTop, SouthZ), new(BackX, TrussTop, SouthZ));
        foreach (var x in new[] { FrontX, BackX })
        {
            foreach (var z in new[] { NorthZ, SouthZ })
            {
                Vector2 a = s.At(new(x - 0.3f, TrussTop, z - 0.3f)), b = s.At(new(x + 0.3f, TrussTop, z + 0.3f));
                s.Fill([a, new(b.X, a.Y), b, new(a.X, b.Y)], Body);
                s.Line(a, new(b.X, a.Y), colour, 1f);
                s.Line(new(b.X, a.Y), b, colour, 1f);
                s.Line(b, new(a.X, b.Y), colour, 1f);
                s.Line(new(a.X, b.Y), a, colour, 1f);
            }
        }
    }

    private static void PlanLasers(Painter s, SceneLook look)
    {
        var colour = Lit(look.LaserColour, 1f) with { W = 0.75f };
        foreach (var (id, at) in LaserSpots)
        {
            if (!look.IsOn(id) || !look.LaserEnds.TryGetValue(id, out var ends))
                continue;
            var from = s.At(at);
            foreach (var end in ends)
                s.Line(from, s.At(end), colour, 1.2f);
        }
    }

    private static void PlanHead(Painter s, SceneLook look, string id, Vector3 at)
    {
        var on = look.IsOn(id);
        var live = Find(look.Heads, h => h.Id == id);
        var centre = s.At(at);
        var r = MathF.Max(5f, s.Px(at, 0.32f));
        s.Circle(centre, r, Body);
        var colour = !on ? Off
            : live.Id is null ? Lit(look.ShowColour, 0.8f)
            : Lit(live.Colour, 0.35f + 0.65f * Math.Clamp(live.Brightness, 0f, 1f));
        s.Circle(centre, r * 0.65f, colour);
        if (on && live.Id is not null)
        {
            // Which way it points now.
            var way = new Vector2(live.Way.X, live.Way.Z);
            if (way.LengthSquared() > 1e-4f)
                s.Line(centre, centre + Vector2.Normalize(way) * r * 1.6f, colour, 1.5f);
        }
        if (!on)
            s.Line(centre - new Vector2(r * 0.7f), centre + new Vector2(r * 0.7f), new(0.9f, 0.3f, 0.3f, 1f), 1.5f);
        s.Hit(id, centre - new Vector2(r + 2f), centre + new Vector2(r + 2f));
    }

    private static void PlanLaserUnit(Painter s, SceneLook look, string id, Vector3 at)
    {
        var on = look.IsOn(id);
        var c = s.At(at);
        var w = MathF.Max(8f, s.Px(at, 0.45f));
        var h = MathF.Max(6f, s.Px(at, 0.32f));
        var quad = new[] { c + new Vector2(-w / 2f, -h / 2f), c + new Vector2(w / 2f, -h / 2f), c + new Vector2(w / 2f, h / 2f), c + new Vector2(-w / 2f, h / 2f) };
        s.Fill(quad, Body);
        s.Circle(c, h * 0.3f, on ? Lit(look.LaserColour, 1f) : Off);
        if (!on)
            s.Line(quad[0], quad[2], new(0.9f, 0.3f, 0.3f, 1f), 1.5f);
        s.HitQuad(id, quad, 3f);
    }

    private static void PlanNozzles(Painter s, Vector3[] spots, string key, Vector4 colour)
    {
        foreach (var spot in spots)
        {
            var c = s.At(spot);
            var r = MathF.Max(3f, s.Px(spot, 0.17f));
            s.Circle(c, r + 1.5f, Body);
            s.Circle(c, r, colour);
            s.Hit(key, c - new Vector2(r + 3f), c + new Vector2(r + 3f));
        }
    }

    private static void PlanBall(Painter s, SceneLook look)
    {
        var centre = s.At(Ball);
        var r = MathF.Max(6f, s.Px(Ball, 0.6f));
        // Its spots turning round it on the floor while it's on.
        if (look.Ball)
        {
            for (var k = 0; k < 18; k++)
            {
                var angle = k * 2.4f + look.Seconds * 0.26f;
                var far = 1.6f + (k * 7 % 11) * 0.45f;
                var spot = s.At(Ball + new Vector3(MathF.Cos(angle) * far, 0f, MathF.Sin(angle) * far));
                s.Circle(spot, MathF.Max(1.5f, s.Px(Ball, 0.12f)), new(1f, 1f, 1f, 0.55f));
            }
        }
        s.Circle(centre, r, look.Ball ? new(0.75f, 0.78f, 0.85f, 1f) : new(0.3f, 0.31f, 0.35f, 1f));
        for (var k = 0; k < 6; k++)
        {
            var angle = k * MathF.PI / 3f + (look.Ball ? look.Seconds * 0.8f : 0f);
            s.Circle(centre + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r * 0.55f, MathF.Max(1f, r * 0.14f), look.Ball ? new(1f, 1f, 1f, 1f) : new(0.4f, 0.41f, 0.45f, 1f));
        }
        s.Hit("ball", centre - new Vector2(r + 2f), centre + new Vector2(r + 2f));
    }
}
