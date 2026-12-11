using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GridNrootUpdate.WorldProps;

namespace GridNrootUpdate.Stage;

/// <summary>A one-off moment a DJ fires: every deck at the venue plays it once.</summary>
internal enum StageShot
{
    Co2,
    Sparks,

    /// <summary>Flame jets on the stage (in place of the confetti, the owner, 2026-12-11).</summary>
    Flames,

    /// <summary>A volley of the game's festival fireworks over the stage: the owner's, from the admin window (2026-12-11).</summary>
    Fireworks,

    /// <summary>The screens count down from 10, then the fireworks: the owner's, from the admin window.</summary>
    Countdown,
}

/// <summary>A wall the mirror ball's spots slide along: its upstream end (0.03 off it, on the floor), the way they slide, its length, the spots' height scale and the pieces' turn to face the room.</summary>
internal readonly record struct MirrorWall(Vector3 Start, Vector3 Along, float Length, float HeightScale, float Yaw, float Reach);

/// <summary>
/// Where the venue's moments and atmosphere stand: the VFX project's stage_moments.json (house frame of territory 1376,
/// the same as the truss). Its effects: once, CO2 jets, cold sparks and flame jets on the stage top; looping, sparks
/// held, low fog on the main floor, and the mirror ball's rays, floor spots and wall spots.
/// </summary>
internal sealed class StageMomentSpots
{
    public required Vector3[] Co2 { get; init; }
    public required Vector3[] Sparks { get; init; }
    public required Vector3[] Flames { get; init; }
    public required Vector3 FogAt { get; init; }
    public required Vector3 FogScale { get; init; }

    /// <summary>The mirror ball's centre, and the height its floor spots lie at.</summary>
    public required Vector3 Ball { get; init; }

    public required float SpotsY { get; init; }
    public required MirrorWall[] Walls { get; init; }

    /// <summary>The LED screens: behind the DJ, and one each side angled to the crowd.</summary>
    public required ScreenSpot[] Screens { get; init; }

    /// <summary>Where the fireworks go up from, in the order a volley takes them: just over the walls behind the stage.</summary>
    public required Vector3[] Fireworks { get; init; }

    /// <summary>What holds them: the back screen's arms from the back span, the side screens' legs and feet.</summary>
    public required ScreenBar[] ScreenBars { get; init; }

    public static readonly StageMomentSpots Venue = new()
    {
        Co2 = [new(5.10f, 25.87f, -1.80f), new(5.15f, 25.87f, 0.45f), new(5.15f, 25.87f, 3.55f), new(5.10f, 25.87f, 5.80f)],
        Sparks = [new(5.62f, 25.87f, 0.95f), new(5.62f, 25.87f, 3.05f), new(6.80f, 25.87f, -2.81f), new(6.80f, 25.87f, 6.83f)],
        // The wings' front corners, outside the truss box, 0.37 in from the edge: the full column clears the side spans
        // by 0.63, the side screens by 0.65 and the side lasers by 0.86 (the VFX project's F1 and F2; its F3 and F4, the
        // wings' back, would make a front-to-back chase but stand behind the side screens from the floor).
        Flames = [new(7.30f, 25.87f, -4.00f), new(7.30f, 25.87f, 8.00f)],
        // A first guess, to be tuned in game: in the open sky (the VFX project: nothing over the main floor, the walls'
        // tops at 26.73) just behind the stage (its east face x 14.45, the truss's top near 30.4), within the hex walls
        // north to south (z -13.7 to 17.7). Each goes up from just over the walls (the middle ones a little higher,
        // where the back screen hides the sky up to about 32 from the floor) and bursts FireworkRise x the size over
        // it: 17.5 at the size first set, so about 44 to 50. Centre first, out to the sides, the last the highest.
        Fireworks =
        [
            new(20f, 29f, 2f), new(18f, 27f, -8f), new(18f, 27f, 12f), new(22f, 30f, -3f),
            new(22f, 30f, 7f), new(17f, 27f, -11f), new(17f, 27f, 15f), new(24f, 32f, 2f),
        ],
        FogAt = new(-5.88f, 21.90f, 2.0f),
        FogScale = new(12.96f, 1f, 32f),
        // Over the middle of the main floor (the fog's middle), 5 over the glass.
        Ball = new(-5.88f, 26.9f, 2.0f),
        SpotsY = 21.907f,
        // The hex walls' room faces. The ball turns about +y from +z towards +x, so its spots run +z along the west wall,
        // +x along the south and -x along the north: each starts at the wall's upstream end, and a piece sliding past the
        // other end goes into the corner behind the next wall.
        Walls =
        [
            new(new(-12.262f, 21.887f, 2.76f), Vector3.UnitZ, 15.02f, 1f, MathF.PI / 2, 6.382f),
            new(new(-12.39f, 21.887f, 17.742f), Vector3.UnitX, 34.0f, 1f, MathF.PI, 15.742f),
            new(new(21.64f, 21.887f, -13.742f), -Vector3.UnitX, 36.23f, 0.85f, 0f, 15.742f),
        ],
        // The VFX project's stage_screens.json, checked against the heads' full swings, the towers, spans, PAs, subs and
        // lasers, and seen from 90 spots on the floor. The back screen hangs under the back span's front bottom chord (x
        // 12.975, its underside 29.87), 0.14 in front of MH5's and MH6's full swing, so they and LZ2 hang behind it (the
        // owner, 2026-12-11: "why wouldn't we move backscreen bit forward"; it was behind them at x 14.30, hung east of
        // the span's outer top chord). The floor sees 57 % of its face (50 % before). The side screens stand on the
        // wings, each turned to the floor's front middle (0, 2), east of its side laser and under its side span with
        // 0.26 to spare.
        Screens =
        [
            new("back", new(12.975f, 27.04f, 2.0f), -1.5708f, 5.6f),
            new("north", new(9.50f, 27.60f, -2.75f), -1.1071f, 4.0f),
            new("south", new(9.50f, 27.60f, 6.75f), -2.0344f, 4.0f),
        ],
        ScreenBars =
        [
            // The back screen's clamps: from the casing's top edge round the chord to its top.
            .. new[] { -0.4f, 4.4f }.Select(z => new ScreenBar(new(12.975f, 29.84f, z), new(12.975f, 29.925f, z), 0.06f, 0f)),
            // The side screens' legs, 1.2 either side of each one's middle, up to its bottom edge, each on a foot.
            .. new[] { (new Vector3(8.963f, 25.875f, -3.823f), -1.1071f), (new Vector3(10.037f, 25.875f, -1.677f), -1.1071f),
                       (new Vector3(10.037f, 25.875f, 5.677f), -2.0344f), (new Vector3(8.963f, 25.875f, 7.823f), -2.0344f) }
                .SelectMany(leg => new ScreenBar[]
                {
                    new(leg.Item1, leg.Item1 with { Y = 27.60f }, 0.06f, leg.Item2),
                    new(leg.Item1, leg.Item1 with { Y = 25.905f }, 0.32f, leg.Item2),
                }),
        ],
    };
}

/// <summary>
/// The stage's moments and atmosphere (the owner, 2026-12-10, picked the one-off moments and the atmosphere): the VFX
/// project's CO2 jets, cold sparks and flame jets (the confetti went, 2026-12-11), fired once by a DJ; sparks held for a
/// build-up, low fog, and the mirror ball (a solid model, tools/PropBuilder mirrorball) with its rays and spots, each in
/// its colours (<see cref="ColourGroup"/>: the moments natural, the mirror ball white, the fog the show's, by default). On the venue's
/// stage only. A shot is a count in the shared show: the DJ's deck fires at once, and every other deck fires when it
/// sees the count rise, never on arriving.
/// </summary>
internal sealed unsafe partial class StageRig
{
    private const string Co2Effect = "vfx/gridstage/stage_co2.avfx", SparksEffect = "vfx/gridstage/stage_sparks.avfx",
        SparksLoopEffect = "vfx/gridstage/stage_sparks_loop.avfx", FlameEffect = "vfx/gridstage/stage_flame.avfx",
        // The palettes' own: the same sparks and flame in white, to take a colour cleanly (natural ones are gold and fire).
        SparksWhiteEffect = "vfx/gridstage/stage_sparks_white.avfx", SparksLoopWhiteEffect = "vfx/gridstage/stage_sparks_loop_white.avfx",
        FlameWhiteEffect = "vfx/gridstage/stage_flame_white.avfx",
        MirrorRaysEffect = "vfx/gridstage/stage_mirror_rays.avfx", MirrorDotsEffect = "vfx/gridstage/stage_mirror_dots.avfx",
        MirrorWallEffect = "vfx/gridstage/stage_mirror_wall.avfx";

    private static readonly Vector3[] WhiteLight = [Vector3.One];

    // The mirror ball's model (tools/PropBuilder/MirrorBallModel.cs): bump with its prefix.
    private const string BallPrefix = "grid_mball1_";

    // How long each one-off plays before it's taken out (the VFX project's notes), and the least time between a DJ's
    // shots of one kind. The spots' floor disc reaches FloorSpotsReach; a wall piece is WallPiece long.
    private const float Co2Seconds = 5.5f, SparksSeconds = 5.5f, FlameSeconds = 5f, FloorSpotsReach = 16f, WallPiece = 4f;
    private static readonly Dictionary<StageShot, float> Cooldown = new()
    {
        [StageShot.Co2] = 6f, [StageShot.Sparks] = 6f, [StageShot.Flames] = 6f,
        [StageShot.Fireworks] = 10f, [StageShot.Countdown] = 20f,
    };

    // The fireworks: the game's own festival firework (bgcommon/world/common/vfx_for_bg/eff/w_hanabi01_o), scaled by
    // FireworkSize, stood at the volley's points, each rising FireworkRise x its size to its burst; a volley is
    // VolleyRockets of them VolleyGap apart (bursts are flashes: never more than 3 a second), each taken out after
    // FireworkSeconds. The deck's copy (tools/FireworkSound) differs in its clip box, 0.5 round its foot in the game's
    // file, here 160 round (0, 90, 0), so the burst high over its foot isn't culled when the foot is out of sight; no
    // smoke on its climb; and a climb of 50, not 150, the burst as big as ever (stood 150 x its size under its burst, a
    // big one's climb was all under the walls: "it should also start with launching, not immediately explosions").
    // Its rocket climbs for BurstAfter seconds (frame 99 of 30 a second) and its last sparks are gone by frame 319.
    // Its name carries a hash of what it holds (the game keeps a file by its path): the deck takes every served effect
    // whose name starts with FireworkPrefix. The sound is the deck's own (StageSounds): a volley's, from its first
    // launch, every rocket's whoosh and its bang where it bursts; the countdown's pips.
    private const string FireworkPrefix = "vfx/gridstage/stage_firework_";

    private string[] FireworkEffects
        => effectFiles.Paths.Where(p => p.StartsWith(FireworkPrefix, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
    private const float FireworkRise = 50f, FireworkSeconds = 11f, VolleyGap = 0.5f, BurstAfter = 3.3f;
    private const int VolleyRockets = 8;
    public const float LeastFireworkSize = 0.1f, MostFireworkSize = 1f;

    /// <summary>The countdown counts from this, a number a second, then the fireworks.</summary>
    public const int CountFrom = 10;

    // The rockets to go up: when, from where, and whether the volley's sound starts with it (its first).
    private readonly List<(DateTime At, Vector3 From, bool Sounds)> volley = [];
    private readonly StageSounds sounds = new();
    private int rocketsFired;
    private DateTime? countdownAt;
    private bool countdownLaunched;

    private readonly List<(Spawned Effect, DateTime Gone)> shots = [];
    private readonly Dictionary<StageShot, int> shotCount = Enum.GetValues<StageShot>().ToDictionary(s => s, _ => 0);
    private readonly Dictionary<StageShot, DateTime> lastFired = new();
    private readonly List<Spawned> heldSparks = [], mirrorWalls = [];
    private readonly List<Spawned> floorHaze = [];
    private readonly Spawned mirrorRays = new(), mirrorDots = new();
    private readonly List<FurnitureSpot> ballSpots = [];
    private readonly PartPose[] ballPose = [PartPose.AtFurnishing];
    private float mirrorTurn;
    private float[] wallSlide = [];
    private Vector3 fogColour;
    private DateTime momentsAt;
    private bool shotToSend;

    // The fog's colour follows its palette's over FogEase seconds, so a colour change on the beat never flashes the floor.
    private const float FogEase = 0.8f;

    /// <summary>
    /// Haze over the main floor, in its colours, this strong (0 to 1.5): the stage's own haze, spread over the floor (the
    /// owner, 2026-12-11: "instead of that fog use also stage haze on dancefloor"). It was the VFX project's low fog,
    /// three flat rolling layers. Still "fog" in the shared show and Stage Control's switches.
    /// </summary>
    public bool Fog { get; set; }

    // The stage haze covers x ±3.6, z ±5.2 at scale 1 (the VFX handoff), its puffs 0.5 to 2.1 over the floor; the floor
    // takes copies of it side by side, each stretched a little to fill its share, every other one turned round so
    // neighbours don't match.
    private const float HazeSpanX = 7.2f, HazeSpanZ = 10.4f;

    public float FogStrength { get; set; } = 0.6f;

    /// <summary>The mirror ball over the main floor, turning, with its spots on the floor and the walls.</summary>
    public bool MirrorBall { get; set; }

    /// <summary>Seconds a turn of the mirror ball takes.</summary>
    public float MirrorTurnSeconds { get; set; } = 24f;

    /// <summary>How bright the mirror ball's rays and spots are (0 to 1.5; white by default, as under a white pin spot).</summary>
    public float MirrorStrength { get; set; } = 0.8f;

    /// <summary>Cold sparks held: the fountains throw until let go (a build-up, ended on the drop).</summary>
    public bool SparksHeld { get; set; }

    /// <summary>How big the fireworks are, of the game's festival ones (0.1 to 1): their rise and their bursts alike.</summary>
    public float FireworkSize { get; set; } = 0.35f;

    /// <summary>The number the screens show in a countdown (10 to 1), or 0 when none runs.</summary>
    public int CountShown
        => countdownAt is { } at && (DateTime.UtcNow - at).TotalSeconds is var s and >= 0 and < CountFrom ? CountFrom - (int)s : 0;

    /// <summary>The owner's admin moments, kept out of STAGE: the fireworks and the countdown.</summary>
    public static bool IsAdminShot(StageShot shot) => shot is StageShot.Fireworks or StageShot.Countdown;

    /// <summary>Whether the moments can play where the rig is (the venue's stage).</summary>
    public bool HasMoments => place?.Moments is not null;

    /// <summary>The shots fired so far, as the shared show counts them.</summary>
    public int ShotCount(StageShot shot) => shotCount[shot];

    /// <summary>Seconds until a DJ may fire this again (0: now).</summary>
    public float CooldownLeft(StageShot shot)
        => lastFired.TryGetValue(shot, out var at) ? MathF.Max(0f, Cooldown[shot] - (float)(DateTime.UtcNow - at).TotalSeconds) : 0f;

    /// <summary>A DJ fires a shot: here at once, and at every deck through the shared show's count.</summary>
    public string Fire(StageShot shot)
    {
        if (place?.Moments is null)
            return "the moments are the venue's stage's: hang the rig on the stage first.";
        var wait = CooldownLeft(shot);
        if (wait > 0f)
            return $"{ShotName(shot)} again in {wait:0} s.";
        if (effectFiles.Ensure() && (IsAdminShot(shot) ? FireworkEffects.Length == 0 : !effectFiles.Has(Look(shot, PyroColour()).Path)))
            return $"{ShotName(shot)} isn't in this deck yet.";
        shotCount[shot]++;
        shotToSend = true;
        Play(shot);
        return $"{ShotName(shot)}!";
    }

    /// <summary>Whether a shot was fired here since the shared show last asked: it goes out without settling.</summary>
    public bool TakeShotToSend()
    {
        var fired = shotToSend;
        shotToSend = false;
        return fired;
    }

    /// <summary>The shared show's count of a shot: played once if it rose, unless the deck is just arriving.</summary>
    public void HearShots(StageShot shot, int count, bool play)
    {
        if (count <= shotCount[shot])
            return;
        shotCount[shot] = count;
        if (play && place?.Moments is not null)
            Play(shot);
    }

    public static string ShotName(StageShot shot) => shot switch
    {
        StageShot.Co2 => "CO2",
        StageShot.Sparks => "Sparks",
        StageShot.Fireworks => "Fireworks",
        StageShot.Countdown => "Countdown",
        _ => "Flames",
    };


    /// <summary>The moments' palette colour now, or null when they keep their natural colours.</summary>
    private Vector3? PyroColour()
        => visualiser.Scheme.For(ColourGroup.Pyro) is { } palette ? visualiser.ColourOf(palette) : null;

    /// <summary>
    /// What a moment plays and in what colour (the VFX project's notes): natural, the gold sparks and the fire as they
    /// are; in a palette, their white twins in its colour, and the CO2's white smoke lit by it (lightened, so it reads as
    /// vapour in coloured light, not dye).
    /// </summary>
    private static (string Path, Vector4 Colour) Look(StageShot shot, Vector3? colour) => (shot, colour) switch
    {
        (StageShot.Co2, { } c) => (Co2Effect, new Vector4(new Vector3(0.4f) + 0.6f * c, 1f)),
        (StageShot.Co2, null) => (Co2Effect, Vector4.One),
        (StageShot.Sparks, { } c) => (SparksWhiteEffect, new Vector4(Additive(c, 1f), 1f)),
        (StageShot.Sparks, null) => (SparksEffect, Vector4.One),
        (_, { } c) => (FlameWhiteEffect, new Vector4(c, 1f)),
        _ => (FlameEffect, Vector4.One),
    };

    /// <summary>
    /// An additive effect's colour at a strength: saturated colours show dimmer than white (pure blue about a third as
    /// bright, red half, the VFX project measured), so the darker ones get up to half again, never past 1.5 a channel.
    /// </summary>
    private static Vector3 Additive(Vector3 colour, float strength)
    {
        var luma = 0.2126f * colour.X + 0.7152f * colour.Y + 0.0722f * colour.Z;
        var lift = Math.Clamp(0.5f / MathF.Max(luma, 0.01f), 1f, 1.5f);
        return Vector3.Min(new Vector3(1.5f), colour * (strength * lift));
    }

    private void Play(StageShot shot)
    {
        lastFired[shot] = DateTime.UtcNow;
        var spots = place?.Moments;
        if (spots is null)
            return;
        switch (shot)
        {
            case StageShot.Fireworks:
                StartVolley(spots);
                return;
            case StageShot.Countdown:
                countdownAt = DateTime.UtcNow;
                countdownLaunched = false;
                sounds.Play(StageSounds.Countdown);
                return;
        }
        if (!effectFiles.Ensure())
            return;
        var (path, tint) = Look(shot, PyroColour());
        var (points, seconds) = shot switch
        {
            StageShot.Co2 => (spots.Co2, Co2Seconds),
            StageShot.Sparks => (spots.Sparks, SparksSeconds),
            _ => (spots.Flames, FlameSeconds),
        };
        if (!effectFiles.Has(path))
            return;
        var gone = DateTime.UtcNow.AddSeconds(seconds);
        foreach (var at in points)
        {
            var effect = new Spawned();
            if (!effect.Ensure(path))
                continue;
            effect.Place(at, Quaternion.Identity, Vector3.One, tint);
            shots.Add((effect, gone));
        }
    }

    /// <summary>A volley's rockets, VolleyGap apart, through the points in turn; after the one going up, if there is one.</summary>
    private void StartVolley(StageMomentSpots spots)
    {
        if (spots.Fireworks.Length == 0)
            return;
        var start = volley.Count > 0 ? volley[^1].At.AddSeconds(VolleyGap) : DateTime.UtcNow;
        for (var i = 0; i < VolleyRockets; i++)
            volley.Add((start.AddSeconds(i * VolleyGap), spots.Fireworks[i % spots.Fireworks.Length], i == 0));
    }

    /// <summary>The deck's own sounds: closes those that have finished. Every frame.</summary>
    private void UpdateSounds() => sounds.Update();

    private void DisposeSounds() => sounds.Dispose();

    /// <summary>Once a frame: a countdown's volley goes up so its first burst comes on zero; rockets due go up.</summary>
    private void UpdateFireworks(StageMomentSpots? spots, DateTime now)
    {
        if (spots is null)
        {
            volley.Clear();
            countdownAt = null;
            return;
        }
        if (countdownAt is { } at)
        {
            var counted = (now - at).TotalSeconds;
            if (!countdownLaunched && counted >= CountFrom - BurstAfter)
            {
                countdownLaunched = true;
                StartVolley(spots);
            }
            if (counted >= CountFrom)
                countdownAt = null;
        }
        if (volley.Count == 0 || volley[0].At > now || !effectFiles.Ensure())
            return;
        var fireworks = FireworkEffects;
        if (fireworks.Length == 0)
            return;
        var size = Math.Clamp(FireworkSize, LeastFireworkSize, MostFireworkSize);
        while (volley.Count > 0 && volley[0].At <= now)
        {
            var (_, from, startsSound) = volley[0];
            volley.RemoveAt(0);
            if (startsSound)
                sounds.Play(StageSounds.Volley);
            var rocket = new Spawned();
            if (!rocket.Ensure(fireworks[rocketsFired++ % fireworks.Length]))
                continue;
            rocket.Place(from, Quaternion.Identity, new Vector3(size), Vector4.One);
            shots.Add((rocket, now.AddSeconds(FireworkSeconds)));
        }
    }

    private WorldProp MakeBallProp()
        => new(
            new PropSpec
            {
                Tag = "GridStageMirrorBall",
                Folder = Folder,
                Prefix = BallPrefix,
                FurnitureIds = [],
                Models = ["mball"],
                Textures = ["mball_d", "mball_s", "flat_n"],
                Materials = [new PropMaterial("mball", "mball_d", "flat_n", "mball_s")],
                Resource = Embedded,
                HideFurnishing = false,
                ShouldShow = () => MirrorBall && place?.Moments is not null,
                Places = () => ballSpots,
                ModelsAt = _ => [0],
                Poses = _ =>
                {
                    ballPose[0] = new PartPose(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitY, mirrorTurn));
                    return ballPose;
                },
            },
            PluginService.PluginInterface,
            PluginService.Framework,
            PluginService.Condition,
            PluginService.ClientState,
            PluginService.Data,
            PluginService.Log);

    /// <summary>The ball's spot for a new place (none without moments).</summary>
    private void LayOutMoments(StageMomentSpots? spots)
    {
        ballSpots.Clear();
        if (spots is not null)
            ballSpots.Add(new FurnitureSpot("mirror_ball", 1, spots.Ball, 0f));
    }

    /// <summary>Once a frame: shots that have played out go, and the looping atmosphere follows its settings.</summary>
    private void UpdateMoments(bool served)
    {
        var now = DateTime.UtcNow;
        var dt = momentsAt == default ? 0f : Math.Clamp((float)(now - momentsAt).TotalSeconds, 0f, 0.25f);
        momentsAt = now;
        for (var i = shots.Count - 1; i >= 0; i--)
        {
            if (now < shots[i].Gone)
                continue;
            shots[i].Effect.Remove();
            shots.RemoveAt(i);
        }

        var spots = place?.Moments;
        var ok = spots is not null && served;
        UpdateFireworks(spots, now);

        // Held sparks: a fountain at each spark point while held.
        var pyro = PyroColour();
        var loop = pyro is null ? SparksLoopEffect : SparksLoopWhiteEffect;
        if (ok && SparksHeld && effectFiles.Has(loop))
        {
            while (heldSparks.Count < spots!.Sparks.Length)
                heldSparks.Add(new Spawned());
            var tint = pyro is { } c ? new Vector4(Additive(c, 1f), 1f) : Vector4.One;
            for (var i = 0; i < heldSparks.Count; i++)
            {
                // Made again from the other file when the colours go natural or come back.
                if (heldSparks[i].Ensure(loop))
                    heldSparks[i].Place(spots.Sparks[i], Quaternion.Identity, Vector3.One, tint);
            }
        }
        else
        {
            foreach (var spark in heldSparks)
                spark.Remove();
        }

        // Haze over the floor: additive, its colour its palette's (eased) times the strength (0 is none).
        var fogWanted = visualiser.ColourOf(visualiser.Scheme.For(ColourGroup.Fog) ?? visualiser.Scheme.ShowColours);
        fogColour = fogColour == default ? fogWanted : fogColour + (fogWanted - fogColour) * MathF.Min(1f, dt / FogEase);
        if (ok && Fog && Effects >= StageEffects.Medium && FogStrength > 0.001f && effectFiles.Has(HazeEffect))
            PlaceFloorHaze(spots!, new Vector4(Additive(fogColour, Math.Clamp(FogStrength, 0f, 1.5f)), 1f));
        else
            RemoveFloorHaze();

        // The mirror ball: it turns, and its rays and floor spots with it; the wall spots slide along the walls as fast
        // as the ball's turn carries them at the wall's distance, a piece wrapping round to the start as it passes the end.
        if (!ok || !MirrorBall)
        {
            mirrorRays.Remove();
            mirrorDots.Remove();
            foreach (var piece in mirrorWalls)
                piece.Remove();
            return;
        }

        var spin = MathF.Tau / Math.Clamp(MirrorTurnSeconds, 4f, 120f);
        mirrorTurn = (mirrorTurn + spin * dt) % MathF.Tau;
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, mirrorTurn);
        var mirrorColour = visualiser.ColourOf(visualiser.Scheme.For(ColourGroup.Mirror) ?? WhiteLight);
        var mirrorLight = new Vector4(Additive(mirrorColour, Math.Clamp(MirrorStrength, 0f, 1.5f)), 1f);
        if (effectFiles.Has(MirrorRaysEffect) && mirrorRays.Ensure(MirrorRaysEffect))
            mirrorRays.Place(spots!.Ball, turn, Vector3.One, mirrorLight);
        if (effectFiles.Has(MirrorDotsEffect) && mirrorDots.Ensure(MirrorDotsEffect))
            mirrorDots.Place(new Vector3(spots!.Ball.X, spots.SpotsY, spots.Ball.Z), turn, new Vector3(FloorSpotsReach), mirrorLight);

        if (!effectFiles.Has(MirrorWallEffect))
            return;
        // Each wall's run starts a piece before the wall and ends past it, its ends behind the next walls: the pattern
        // repeats every piece, so sliding back a whole piece as the slide passes one never shows.
        if (wallSlide.Length != spots!.Walls.Length)
            wallSlide = new float[spots.Walls.Length];
        var piece0 = 0;
        for (var w = 0; w < spots.Walls.Length; w++)
        {
            var wall = spots.Walls[w];
            wallSlide[w] = (wallSlide[w] + spin * wall.Reach * dt) % WallPiece;
            var pieces = (int)MathF.Ceiling(wall.Length / WallPiece) + 1;
            var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, wall.Yaw);
            for (var k = 0; k < pieces; k++, piece0++)
            {
                while (mirrorWalls.Count <= piece0)
                    mirrorWalls.Add(new Spawned());
                var along = (k - 1) * WallPiece + wallSlide[w] + WallPiece / 2;
                if (mirrorWalls[piece0].Ensure(MirrorWallEffect))
                    mirrorWalls[piece0].Place(wall.Start + wall.Along * along, facing, new Vector3(1f, wall.HeightScale, 1f), mirrorLight);
            }
        }
    }

    /// <summary>Every moment and the atmosphere down (the counts stay, so arriving later never replays a shot).</summary>
    private void RemoveMoments()
    {
        foreach (var (effect, _) in shots)
            effect.Remove();
        shots.Clear();
        volley.Clear();
        countdownAt = null;
        foreach (var spark in heldSparks)
            spark.Remove();
        RemoveFloorHaze();
        mirrorRays.Remove();
        mirrorDots.Remove();
        foreach (var piece in mirrorWalls)
            piece.Remove();
    }

    /// <summary>The stage haze over the main floor: copies side by side over where the fog lay.</summary>
    private void PlaceFloorHaze(StageMomentSpots at, Vector4 colour)
    {
        var across = Math.Max(1, (int)MathF.Round(at.FogScale.X / HazeSpanX));
        var along = Math.Max(1, (int)MathF.Round(at.FogScale.Z / HazeSpanZ));
        var size = new Vector3(at.FogScale.X / across / HazeSpanX, 1f, at.FogScale.Z / along / HazeSpanZ);
        var count = across * along;
        while (floorHaze.Count < count)
            floorHaze.Add(new Spawned());
        for (var n = 0; n < floorHaze.Count; n++)
        {
            var piece = floorHaze[n];
            if (n >= count)
            {
                piece.Remove();
                continue;
            }
            var (i, k) = (n % across, n / across);
            var middle = at.FogAt + new Vector3(((i + 0.5f) / across - 0.5f) * at.FogScale.X, 0f, ((k + 0.5f) / along - 0.5f) * at.FogScale.Z);
            var turn = (i + k) % 2 == 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
            if (piece.Ensure(HazeEffect))
                piece.Place(middle, turn, size, colour);
        }
    }

    private void RemoveFloorHaze()
    {
        foreach (var piece in floorHaze)
            piece.Remove();
    }
}
