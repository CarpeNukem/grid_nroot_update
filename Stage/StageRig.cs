using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using GridNrootUpdate.WorldProps;
using GameTransform = FFXIVClientStructs.FFXIV.Client.Graphics.Transform;
using HousingManager = FFXIVClientStructs.FFXIV.Client.Game.HousingManager;
using RenderLight = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Light;
using SceneLight = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Light;
using VfxObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.VfxObject;

namespace GridNrootUpdate.Stage;

/// <summary>What shows of each moving head's beam in the air (the light itself only shows where it lands).</summary>
internal enum RigBeam
{
    None,

    /// <summary>The VFX project's stage beam: haze drifting out along it, stretched to where it lands.</summary>
    StageBeam,

    /// <summary>The housing Indirect Lighting's glow, turned onto the beam: the game's own file, a short glow.</summary>
    HousingGlow,

    /// <summary>The VFX project's probe beam (its own smoke texture), stretched to where it lands.</summary>
    Probe,

    /// <summary>The probe beam on a texture from the game.</summary>
    ProbeGameTexture,
}

/// <summary>How the moving heads lift with the music.</summary>
internal enum RigFlash
{
    /// <summary>All of them together, on the test light's beat.</summary>
    Together,

    /// <summary>The lift steps from head to head, one a beat; the rest hold the dip.</summary>
    Chase,
}

/// <summary>
/// The DJ truss's light show (the owner, 2026-12-09: "I want truss to host some movable spotlights, lasers, speakers,
/// full DJ stage stuff"). The VFX project designs the truss and speakers and makes the light's effects; the truss ships
/// with the deck as world objects like the heads (the owner, 2026-12-10: "I want it to be shipped with deck"), so deck
/// users see the whole rig and guests without the deck see none of it.
///
/// Here: the moving heads, each a base, a yoke that pans and a head that tilts (tools/PropBuilder movinghead, standing
/// as BgObjects through <see cref="WorldProp"/>), a real game spotlight from its lens, its beam in the air and a glow
/// on its lens; the lasers, fans of thin beams from the truss; and a haze over the stage. Every frame
/// <see cref="RigShow"/> says where everything points, on the beat, and <see cref="StageControl.Now"/> gives the colour
/// and the flash they share with the test light. The effects are the VFX project's (VFX/build/stage_rig/handoff, served
/// by <see cref="StageEffectFiles"/>): white, so tinted here every frame; along +z, so stretched here to their throw.
///
/// The truss itself is the VFX project's design (its TrussModel, built by tools/PropBuilder truss into
/// WorldProps/Assets/Stage, 2026-12-10): a box of 50 cm truss on four towers over the stage, its bottom chords 4 yalms
/// up (the owner chose the box, and the stage cross for the DJ), LED strips on every span, four line arrays on
/// outriggers, two subs on the stage, and four laser bodies. <see cref="TrussLayout"/> reads where it stands each piece
/// and where the heads and lasers hang. Its LED strips swap colour models with the music, as the heads' lenses do.
///
/// Two places to hang it, for now: over the player (a try-out anywhere in a house, the box's middle over them), and the
/// venue's DJ stage.
///
/// Only this player sees it, and everything comes down on a loading screen, on leaving the zone, on
/// <see cref="TakeDown"/> and on Dispose. Framework thread only.
/// </summary>
internal sealed unsafe partial class StageRig : IDisposable
{
    // Must match tools/PropBuilder/MovingHeadModel.cs (Folder, Prefix and the joints): the models name their material
    // by these paths. Bump the prefix with every new look, there and here, or the game keeps the old files.
    private const string Folder = "bgcommon/hou/indoor/general/0453";
    private const string Prefix = "grid_mh3_";
    private static readonly Vector3 YokeAt = new(0f, -0.27f, 0f), HeadAt = new(0f, -0.27f - 0.38f, 0f);
    private const float LensZ = 0.205f;
    private const int Hues = 12;

    // The models, in this order: base, yoke, head, the dark lens, the white one, then one per hue.
    private const int BaseModel = 0, YokeModel = 1, HeadModel = 2, DarkLens = 3, WhiteLens = 4, FirstHueLens = 5;
    private const int ModelCount = FirstHueLens + Hues;

    // Below this brightness (of full) the lens shows dark: between flashes it goes out.
    private const float LensLit = 0.35f;

    // The housing glow (StageLight's): authored 49° up and forward, its head at EffectHead. Turned by EffectOntoBeam it
    // runs along a light's +z; moved so its head sits at the lens.
    private const string GlowEffect = "bgcommon/hou/common/vfx_hou_ind1/eff/igene_0453_y.avfx";
    private static readonly Vector3 EffectHead = new(0f, 0.659f, 0.081f);
    private static readonly Quaternion EffectOntoBeam = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f - 0.8588f);

    // The VFX project's effects (tools/stage_rig.py there), on the paths its hand-off lists:
    //   stage_beam   along +z from its origin, 1 yalm long and 1 across its end at scale 1 (x / y scale: the end's width)
    //   stage_laser  along +z, 1 yalm at scale 1, its own width (scale z only); the last 30 % fades out
    //   stage_lens   a lens facing +z, its face 0.3 across, a glow 0.9 across
    //   stage_haze   a low haze over a stage-sized area
    // and the probe (VFX/build/stage_rig/probe): built as stage_beam, and its twin on a texture from the game.
    private const string StageBeamEffect = "vfx/gridstage/stage_beam.avfx", LaserEffect = "vfx/gridstage/stage_laser.avfx";
    private const string LensEffect = "vfx/gridstage/stage_lens.avfx", HazeEffect = "vfx/gridstage/stage_haze.avfx";
    private const string ProbeBeam = "vfx/gridstage/probe_beam.avfx", ProbeBeamGameTexture = "vfx/gridstage/probe_beam_vtex.avfx";
    private const float LaserShown = 0.7f, LensScale = 0.8f, LaserReach = 30f, OverYouReach = 6f;

    // A laser behind a screen that stands turns out of the box and lands this far out (the back screen's LZ2, east over
    // the stage's back wall: the VFX project, 2026-12-11, its beam met the casing's back).
    private const float AwayReach = 20f;

    // Change the program every this many beats, when changing by itself.
    private const int BeatsPerProgram = 32;

    public const int MostLaserBeams = 8;

    // The venue's DJ stage (the large house at Mist W29 P2, an h2i3 interior, territory 1376; the house's own frame, yalms), measured by
    // the VFX project from the owner's 2026-12-08 layout: the stage's top and its octagon's box, the floor round it (the
    // dance pit, a little under the bar dais so beams never stop short of it), the DJ (the owner's stage cross, confirmed
    // 2026-12-10), and the crowd, in the pit to the west.
    private const float StageTop = 25.87f, VenueFloor = 21.87f;
    private static readonly Vector3 VenueDj = new(6.92f, StageTop, 2.01f);
    private static readonly Vector3 VenueCrowd = new(-4.0f, VenueFloor, 2.0f);
    private const float VenueCrowdRadius = 7f;

    // The truss (the VFX project's TrussModel: TrussLayout reads where it put everything). The try-out over the player
    // hangs it with the box's middle over them.
    private static readonly Vector3 BoxMiddle = new(9.6f, StageTop, 2.0f);

    // stage_haze's 11 puffs spread over x ±3.6, z ±5.2, 0.5 to 2.1 up from here: the stage's middle (the VFX project).
    private static readonly Vector3 VenueHaze = new(9.62f, StageTop, 2.01f);

    // At the venue every laser turns its housing to the crowd, its beams landing half the crowd's radius past its middle
    // on the side its span faces. A laser whose beams would then pass over the DJ (within DjClear sideways: the one
    // behind them) aims out over the crowd's heads instead: its beams never tilt down more than passes DjHeadroom over
    // the stage at the DJ (over a tall Roegadyn, ~2.3), resting UnderMost under that, room for the programs' swing
    // (the truss session's catch, 2026-12-10). Over the player, the lasers keep the truss's own facing, out of the box,
    // and land OverYouReach out.
    private const float DjClear = 1.5f, DjHeadroom = 2.7f, UnderMost = 6f * MathF.PI / 180f;

    // Every beam stops at the truss's towers and spans (RigPlace.Blockers); a laser's resting beam passes them at least
    // this far off (the VFX project's catch, 2026-12-10: the side lasers' beams ran through the front towers).
    private const float SolidClear = 0.2f;

    /// <summary>
    /// One effect the rig stands in the world: made from a file, placed and tinted every frame, taken out of the scene
    /// and the renderer before it is freed. A file the game makes nothing from is tried again every few seconds, and
    /// said once in the log.
    /// </summary>
    internal sealed class Spawned
    {
        private static readonly HashSet<string> Reported = [];

        /// <summary>How many stand in the scene now, every kind together (Stage Control's PERFORMANCE section).</summary>
        public static int Live { get; private set; }

        private VfxObject* made;
        private string file = string.Empty;
        private bool placed;
        private DateTime retryAt;

        public bool Up => made is not null;

        /// <summary>Made from this file (made again if it was another); false while the game makes none.</summary>
        public bool Ensure(string path)
        {
            if (made is not null && file == path)
                return true;
            Remove();
            if (DateTime.UtcNow < retryAt)
                return false;
            made = VfxObject.Create(path, "GridNrootUpdate.StageRig");
            if (made is null)
            {
                retryAt = DateTime.UtcNow.AddSeconds(5);
                if (Reported.Add(path))
                    PluginService.Log.Warning($"[stage rig] The game made no effect from {path}");
                return false;
            }
            Live++;
            // Stagehand clears this flag, which sometimes keeps an effect from showing.
            made->SomeFlags &= 0xF7;
            file = path;
            placed = false;
            return true;
        }

        public void Place(Vector3 at, Quaternion turn, Vector3 scale, Vector4 colour)
        {
            if (made is null)
                return;
            made->Position = at;
            made->Rotation = turn;
            made->Scale = scale;
            made->NotifyTransformChanged();
            made->Color = colour;
            if (placed)
                return;
            made->Update(0f);
            placed = true;
        }

        public void Remove()
        {
            if (made is null)
                return;
            var gone = made;
            made = null;
            Live--;
            file = string.Empty;
            gone->CleanupRender();
            gone->Dtor(1);
        }
    }

    private sealed class Fixture
    {
        public required string Id;
        public required Vector3 At;
        public required float Yaw;
        public required FurnitureSpot Spot;
        public readonly HeadMotion Motion = new();
        public readonly PartPose[] Poses = new PartPose[ModelCount];
        public readonly Spawned Beam = new(), Lens = new();
        public SceneLight* Light;
        public Vector3 LensAt, Colour;
        public Quaternion BeamTurn = Quaternion.Identity;
        public float Brightness, Throw;
    }

    private sealed class Laser
    {
        public required LaserMount Mount;

        /// <summary>The laser turned out of the box, as the truss turns it, for while it hangs behind a screen; and its body.</summary>
        public LaserMount? Away;
        public TrussStand? Stand;
        public readonly List<Spawned> Beams = [];

        /// <summary>Where its beams end now (STAGE's scene draws them).</summary>
        public readonly List<Vector3> Ends = [];
    }

    /// <summary>The heads as they show now, for STAGE's scene: none while the rig is down.</summary>
    public IReadOnlyList<SceneHead> SceneHeads()
        => fixtures.Select(f => new SceneHead(f.Id, f.LensAt, Vector3.Transform(Vector3.UnitZ, f.BeamTurn), f.Throw, f.Colour, f.Brightness)).ToList();

    /// <summary>Where each laser's beams end now, for STAGE's scene.</summary>
    public IReadOnlyDictionary<string, Vector3[]> SceneLaserEnds()
        => lasers.ToDictionary(l => l.Mount.Id, l => l.Ends.ToArray());

    /// <summary>The lasers' colour now.</summary>
    public Vector3 LaserColourNow => laserColour;

    /// <summary>The heads' colour now (each head's own is in <see cref="SceneHeads"/>).</summary>
    public Vector3 LightColourNow => lightColour;

    /// <summary>A piece of the truss standing: its spot, its models, and (an LED strip) its colours and their poses.</summary>
    private sealed class TrussStand
    {
        public required TrussPiece Piece;
        public required FurnitureSpot Spot;
        public required int[] Uses;

        /// <summary>An LED strip's poses, by model index (null for a piece that only stands).</summary>
        public PartPose[]? Poses;

        /// <summary>A laser's body turned out of the box, and whether it is now (behind a screen that stands).</summary>
        public PartPose[]? AwayPoses;
        public bool TurnedAway;

        /// <summary>A speaker's cone, standing as a piece of its own (StageRig.Rings.cs).</summary>
        public Cone? Cone;
        public int Dark = -1, White = -1;
        public readonly int[] Hue = Enumerable.Repeat(-1, Hues).ToArray();
        public int Lit = -2;
    }

    private static readonly PartPose[] Unknown = Enumerable.Range(0, ModelCount).Select(i => i == BaseModel ? PartPose.AtFurnishing : PartPose.Hidden).ToArray();

    private readonly StageVisualiser visualiser;
    private readonly Func<StageMoment> now;
    private readonly Func<bool> atVenue;
    private readonly WorldProp heads, ledProp, ballProp, screenProp;
    private readonly StageEffectFiles effectFiles = new();
    private readonly TrussLayout? layout;
    private readonly string layoutError = string.Empty;
    private readonly WorldProp? truss;
    private readonly string[] trussModels = [];
    private readonly Dictionary<string, int> trussModel = new();
    private readonly PartPose[] trussStill = [], trussHidden = [];
    private readonly Dictionary<string, TrussStand> trussBySpot = new();
    private List<FurnitureSpot> trussSpots = [];
    private readonly List<Fixture> fixtures = [];
    private readonly List<Laser> lasers = [];
    private readonly Spawned haze = new();
    private readonly Dictionary<string, Fixture> bySpot = new();
    private readonly List<(nint Effect, Vector4 Colour)> probes = [];
    private List<FurnitureSpot> spots = [];
    private RigPlace? place;
    private uint territory;
    private DateTime posedFor, reportAt;
    private StageMoment moment;
    private double showBeats, lastBeats = double.NaN;
    private int chase, programSlot = -1;

    // With no music for QuietBeforeRest seconds, the heads look down at the stage and the heads and lasers move at
    // RestingSpeed, the Speed slider's lowest (the owner, 2026-12-10: "when no music, lasers should switch to lowest
    // speed" and "spotlights with no music look down"). With music they move on the beats counted at the song's tempo,
    // so faster songs move them faster. The rate eases over RateEase seconds, so a song starting or ending never jerks.
    // And the lasers go out while it rests (the owner, 2026-12-11: "lasers should be off without music"); a change made
    // with no music still shows them for PreviewSeconds.
    private const float QuietBeforeRest = 3f, RestingSpeed = 0.25f, RateEase = 1.5f;
    private float quietFor = QuietBeforeRest, moveRate = RestingSpeed;
    private bool rigResting = true;

    // After a change made with no music, the rig plays as if it heard some for PreviewSeconds: the heads run their
    // program, the lasers move at speed, and the edge, screens and floor play to a stand-in beat (DemoMusic). The owner,
    // 2026-12-11: "yes 5s for everything", "including the spotlights".
    public const float PreviewSeconds = 5f;
    private float previewLeft;
    private double previewTime;

    // The heads' and lasers' brightness this frame, 0 to 1 of full; their colours this frame.
    private float lit = 1f, fullness = 1f;
    private Vector3 lightColour = StageVisualiser.Colours[0], laserColour = StageVisualiser.Colours[0];

    /// <summary>Plays the rig as if music were heard for <see cref="PreviewSeconds"/>, while none is (after a change in the windows).</summary>
    public void Preview()
    {
        if (previewLeft <= 0f)
            previewTime = 0.0;
        previewLeft = PreviewSeconds;
    }

    /// <summary>Whether the rig plays to the stand-in beat now: a change shown with no music.</summary>
    public bool Previewing => previewLeft > 0f && !visualiser.Hearing;

    public StageRig(StageVisualiser visualiser, Func<StageMoment> now, Func<bool> atVenue)
    {
        this.visualiser = visualiser;
        this.now = now;
        this.atVenue = atVenue;

        var models = new List<string> { "base", "yoke", "head", "lens_dark", "lens_white" };
        for (var hue = 0; hue < Hues; hue++)
            models.Add($"lens_h{hue:00}");

        heads = new WorldProp(
            new PropSpec
            {
                Tag = "GridStageRig",
                Folder = Folder,
                Prefix = Prefix,
                FurnitureIds = [],
                Models = [.. models],
                Textures = ["mh_d", "mh_s", "flat_n"],
                Materials = [new PropMaterial("mh", "mh_d", "flat_n", "mh_s")],
                Resource = Embedded,
                HideFurnishing = false,
                ShouldShow = () => place is not null,
                Places = () => spots,
                Poses = PosesAt,
            },
            PluginService.PluginInterface,
            PluginService.Framework,
            PluginService.Condition,
            PluginService.ClientState,
            PluginService.Data,
            PluginService.Log);

        try
        {
            layout = TrussLayout.Load(Embedded);
        }
        catch (Exception ex)
        {
            layoutError = ex.Message;
            PluginService.Log.Warning(ex, "[stage rig] The truss layout isn't readable");
        }
        if (layout is not null)
        {
            trussModels = layout.Models.Concat(layout.ConeModels).Distinct().ToArray();
            for (var i = 0; i < trussModels.Length; i++)
                trussModel[trussModels[i]] = i;
            trussStill = Enumerable.Repeat(PartPose.AtFurnishing, trussModels.Length).ToArray();
            trussHidden = Enumerable.Repeat(PartPose.Hidden, trussModels.Length).ToArray();
            WallStacks = layout.Walls.Select(w => w.Id).ToArray();
            truss = new WorldProp(
                new PropSpec
                {
                    Tag = "GridStageTruss",
                    Folder = layout.Folder,
                    Prefix = layout.Prefix,
                    FurnitureIds = [],
                    Models = trussModels,
                    Textures = ["truss_d", "truss_s", "flat_n", "wall_d", "wall_s"],
                    // The speaker wall's own (the VFX project, 2026-12-11): bg.shpk like the truss's, lit by the heads.
                    Materials = [new PropMaterial("truss", "truss_d", "flat_n", "truss_s"), new PropMaterial("wall", "wall_d", "flat_n", "wall_s")],
                    Resource = Embedded,
                    HideFurnishing = false,
                    ShouldShow = () => place is not null && ShowTruss,
                    Places = () => trussSpots,
                    ModelsAt = spot => trussBySpot.TryGetValue(spot.Id, out var stand) ? stand.Uses : [],
                    Poses = TrussPosesAt,
                },
                PluginService.PluginInterface,
                PluginService.Framework,
                PluginService.Condition,
                PluginService.ClientState,
                PluginService.Data,
                PluginService.Log);
        }

        ledProp = MakeLedProp();
        ballProp = MakeBallProp();
        screenProp = MakeScreenProp();

        PluginService.Framework.Update += OnUpdate;
    }

    /// <summary>The truss, its LED strips, speakers and laser bodies stand with the lights (off: the lights alone).</summary>
    public bool ShowTruss { get; set; } = true;

    public bool IsUp => place is not null;


    /// <summary>How much of the show this deck draws (<see cref="StageEffects"/>): the deck's own, set by Stage Control each frame.</summary>
    public StageEffects Effects { get; set; } = StageEffects.Full;

    /// <summary>Hung on the venue's stage (rather than over the player, or down): what the shared show says to every deck.</summary>
    public bool OnStage => place?.Name == OnTheStage;

    private const string OnTheStage = "on the stage";

    public RigProgram Program { get; set; } = RigProgram.Fan;

    /// <summary>Changes program by itself every <see cref="BeatsPerProgram"/> beats.</summary>
    public bool AutoProgram { get; set; } = true;

    /// <summary>The lasers change program by themselves too, with the heads (never to off).</summary>
    public bool AutoLasers { get; set; }

    /// <summary>
    /// The venue truss's spotlights and lasers, each switched on or off by a DJ (the owner, 2026-12-11: "option to turn
    /// part/all lasers/spotlights on/off"), by their ids in hang_points.json, and what STAGE calls them: left and right
    /// as the dance floor sees them (it faces east, so north is its left).
    /// </summary>
    public static readonly (string Id, string Name)[] Spotlights =
    [
        ("MH1", "Front 1"), ("MH2", "Front 2"), ("MH3", "Front 3"), ("MH4", "Front 4"),
        ("MH5", "Back 1"), ("MH6", "Back 2"), ("MH7", "Left side"), ("MH8", "Right side"),
    ];

    public static readonly (string Id, string Name)[] LaserUnits = [("LZ1", "Front"), ("LZ2", "Back"), ("LZ3", "Left side"), ("LZ4", "Right side")];

    /// <summary>The LED screens, each switched on or off in STAGE's scene, by their spots' ids (the screens' own switch is <see cref="Screens"/>).</summary>
    public static readonly (string Id, string Name)[] ScreenUnits = [("screen_back", "Back screen"), ("screen_north", "Left screen"), ("screen_south", "Right screen")];

    private readonly HashSet<string> lightsOff = new(StringComparer.Ordinal);

    /// <summary>Whether a spotlight or a laser is switched on (all are, unless a DJ switched one off).</summary>
    public bool IsOn(string id) => !lightsOff.Contains(id);

    public void SwitchOn(string id, bool on)
    {
        if (on)
            lightsOff.Remove(id);
        else if (Spotlights.Any(s => s.Id == id) || LaserUnits.Any(l => l.Id == id) || ScreenUnits.Any(s => s.Id == id) || WallStacks.Contains(id))
            lightsOff.Add(id);
    }

    // How far behind a screen's face a head may hang and still be behind it, and past its sides.
    private const float BehindScreenReach = 2.5f, BehindScreenSides = 0.5f;

    /// <summary>
    /// Whether a head (its pivot) or a laser (its window) hangs behind a screen that stands: within
    /// <see cref="BehindScreenReach"/> of the screen's back, across its width and height. Its beam would light the
    /// screen's back, so a head looks out from the stage's middle instead, as in <see cref="RigProgram.Burst"/>, and a
    /// laser turns out of the box (the owner, 2026-12-11: "when screens are toggled on,
    /// lights behind should be in star mode or something, looking outside, because they are lightning to screen backs").
    /// Straight down passes behind a screen, so that program stays.
    /// </summary>
    private bool BehindScreen(Vector3 at)
    {
        if (!Screens || place?.Moments is not { } spots)
            return false;
        foreach (var screen in spots.Screens)
        {
            if (!ScreenStands($"screen_{screen.Id}"))
                continue;
            var facing = new Vector3(MathF.Sin(screen.Yaw), 0f, MathF.Cos(screen.Yaw));
            var across = new Vector3(facing.Z, 0f, -facing.X);
            var from = at - screen.At;
            var behind = -Vector3.Dot(from, facing);
            if (behind > 0f && behind <= BehindScreenReach
                && MathF.Abs(Vector3.Dot(from, across)) <= screen.Width / 2f + BehindScreenSides
                && from.Y >= -BehindScreenSides && from.Y <= screen.Width / 2f + BehindScreenSides)
                return true;
        }
        return false;
    }

    /// <summary>The lights and screens switched off, as the shared show carries them: their ids, space between (the wall's stacks are <see cref="WallOff"/>).</summary>
    public string LightsOff
    {
        get => string.Join(' ', lightsOff.Where(id => !TrussLayout.IsWall(id)).Order(StringComparer.Ordinal));
        set
        {
            lightsOff.RemoveWhere(id => !TrussLayout.IsWall(id));
            foreach (var id in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (!TrussLayout.IsWall(id))
                    SwitchOn(id, false);
        }
    }

    /// <summary>How fast the programs move, against the beat (1: as written).</summary>
    public float Speed { get; set; } = 1f;

    public RigFlash Flash { get; set; } = RigFlash.Together;

    /// <summary>
    /// How far the heads and lasers dim between beats, 0 to 1 of full. They stay lit and lift on each beat, rather than
    /// blink as the LED strips and the test light do (the owner: "why they always blink?", 2026-12-10).
    /// </summary>
    public float BeatDip { get; set; } = 0.3f;

    /// <summary>
    /// The heads and lasers follow how full the music is (the owner, 2026-12-11: yes to "dimmer and calmer in quiet
    /// parts, full in the drops"): in a breakdown they dim to <see cref="QuietLight"/> of full, move at
    /// <see cref="QuietMoves"/> of their speed and lift less on the beat; in a drop, full. Eased over a few seconds.
    /// </summary>
    public bool FollowEnergy { get; set; } = true;

    // Fullness: the music's energy from EmptyAt (none) to FullAt (all), as the arcade's tracks measured: about 0.97
    // through their full parts, 0.3 to 0.75 in their breakdowns.
    private const float EmptyAt = 0.3f, FullAt = 0.9f, QuietLight = 0.35f, QuietMoves = 0.5f, QuietDip = 0.4f, FullnessEase = 1.5f;

    // The beams' default look is the owner's (2026-12-10, a Stage Control screenshot: "first, beams default look"):
    // Indirect Lighting's glow, lens glow, truss, real lights with shadows, brightness 15, 12 degrees, strength 2; brightness
    // 11 and strength 1.5 since (the owner, 2026-12-11: "somewhat too bright?").
    public RigBeam Beam { get; set; } = RigBeam.HousingGlow;

    /// <summary>The VFX project's glow on each lens, in the light's colour.</summary>
    public bool LensGlow { get; set; } = true;

    /// <summary>Whether each head has a real game light (they cost the most to draw).</summary>
    public bool RealLights { get; set; } = true;

    public bool Shadows { get; set; } = true;

    /// <summary>Each light's brightness at full, before the music takes any away.</summary>
    public float Brightness { get; set; } = 11f;

    /// <summary>The beam's cone, in degrees: the light's, and the beam effect's width (30 by default: the owner, 2026-12-11).</summary>
    public float ConeDegrees { get; set; } = 30f;

    /// <summary>How strongly the beam effects draw, 0 to 2.</summary>
    public float BeamStrength { get; set; } = 1.5f;

    public LaserProgram LaserLook { get; set; } = LaserProgram.Fan;

    /// <summary>Beams from each laser, 1 to <see cref="MostLaserBeams"/>.</summary>
    public int LaserBeams { get; set; } = 6;

    public float LaserStrength { get; set; } = 1f;

    /// <summary>The VFX project's low haze over the stage.</summary>
    public bool Haze { get; set; }

    public float HazeStrength { get; set; } = 0.6f;

    public string EffectFilesState => effectFiles.State;

    /// <summary>
    /// "" or "here": hung over the player; "stage": on the venue's stage; "probe": the VFX project's probe beams in front
    /// of the player; "off": taken down; "status".
    /// </summary>
    public string Command(string argument)
        => argument switch
        {
            "" or "here" => HangOverPlayer(),
            "stage" => ChooseStage(),
            "probe" => ProbeTest(),
            "off" => ChooseDown(),
            "status" => Status(),
            _ => "use /grid debug stage-rig [here | stage | probe | off | status], or /grid debug stage for the window.",
        };

    /// <summary>A try-out: the stage's truss and lights stood with the box's middle where the player stands, aiming round them.</summary>
    public string HangOverPlayer()
    {
        if (layout is null)
            return $"the truss's layout isn't in the deck: {layoutError}";
        var player = PluginService.Objects.LocalPlayer;
        if (player is null)
            return "no character to hang it over.";
        var floor = player.Position;
        var shift = floor - BoxMiddle;
        var housings = new Dictionary<string, float>();
        var laserList = new List<LaserMount>();
        foreach (var hp in layout.Lasers.Where(l => l.Present))
        {
            var (housing, mount) = TrussLayout.LaserOutward(hp, shift, floor.Y, OverYouReach);
            housings[hp.Id] = housing;
            laserList.Add(mount);
        }
        Hang(new RigPlace
        {
            Name = "over you",
            Mounts = layout.Heads.Where(h => h.Present).Select(h => (h.Id, h.At + shift, h.Yaw)).ToArray(),
            Lasers = laserList.ToArray(),
            Dj = floor,
            Crowd = floor,
            CrowdRadius = 6f,
            FloorY = floor.Y,
            HazeAt = floor,
            Blockers = layout.SolidsAt(shift),
        }, shift, housings);
        return Status();
    }

    /// <summary>
    /// The player's own choice since the stage link last looked: the rig hung on the stage (true) or taken down (false).
    /// Only these go to the other decks. The rig also comes down by itself, on a loading screen (into the house from the
    /// yard, between its floors, away) or after an error, and that stays on this deck: on 2026-12-11 a DJ walking in from
    /// the yard took the lights down at every deck mid-set.
    /// </summary>
    private bool? stageChoice;

    /// <summary>Hung on the venue's stage by the player (Stage Control, a preset, the command): every deck's, when they drive.</summary>
    public string ChooseStage()
    {
        var said = HangOnStage();
        if (OnStage)
            stageChoice = true;
        return said;
    }

    /// <summary>Taken down by the player (Stage Control's buttons, the command): every deck's, when they drive.</summary>
    public string ChooseDown()
    {
        stageChoice = false;
        return TakeDown();
    }

    /// <summary>The player's choice since the last look, once; null when they made none.</summary>
    public bool? TakeStageChoice()
    {
        var choice = stageChoice;
        stageChoice = null;
        return choice;
    }

    /// <summary>On the venue's DJ stage, as the VFX project designed the truss: inside the house, not on a loading screen.</summary>
    public unsafe string HangOnStage()
    {
        if (layout is null)
            return $"the truss's layout isn't in the deck: {layoutError}";
        if (!atVenue())
            return "the truss is the venue's: go to the venue first, or hang it over you.";
        // The stage's places are the house's own: in the yard they'd stand somewhere in the ward, and the loading screen
        // into the house would take them down again at once.
        if (PluginService.Condition[ConditionFlag.BetweenAreas] || PluginService.Condition[ConditionFlag.BetweenAreas51])
            return "the game is between areas: it hangs once you're in.";
        var house = HousingManager.Instance();
        if (house is null || house->IndoorTerritory is null)
            return "the stage is inside the venue's house: go in first.";
        var housings = new Dictionary<string, float>();
        var laserList = new List<LaserMount>();
        var away = new Dictionary<string, (float Housing, LaserMount Mount)>();
        foreach (var hp in layout.Lasers.Where(l => l.Present))
        {
            var (housing, mount) = TrussLayout.LaserAtCrowd(hp, VenueCrowd, VenueCrowdRadius, VenueDj, DjClear, DjHeadroom, UnderMost, layout.Solids, SolidClear);
            housings[hp.Id] = housing;
            laserList.Add(mount);
            away[hp.Id] = TrussLayout.LaserOutward(hp, Vector3.Zero, VenueFloor, AwayReach);
        }
        Hang(new RigPlace
        {
            Name = OnTheStage,
            Mounts = layout.Heads.Where(h => h.Present).Select(h => (h.Id, h.At, h.Yaw)).ToArray(),
            Lasers = laserList.ToArray(),
            Dj = VenueDj,
            Crowd = VenueCrowd,
            CrowdRadius = VenueCrowdRadius,
            StageMin = new Vector3(4.79f, StageTop, -4.82f),
            StageMax = new Vector3(14.44f, StageTop, 8.84f),
            FloorY = VenueFloor,
            HazeAt = VenueHaze,
            Blockers = layout.Solids,
            Walls = layout.Walls.Select(w => (w.Id, w.Box)).ToArray(),
            Stands = WallStands,
            Edge = EdgeLayout.Venue,
            Moments = StageMomentSpots.Venue,
        }, Vector3.Zero, housings, away);
        return Status();
    }


    /// <summary>
    /// Hangs the lights where <paramref name="where"/> says, and stands the truss's pieces moved by
    /// <paramref name="shift"/> from the venue, each laser body turned as <paramref name="housings"/> says.
    /// </summary>
    private void Hang(RigPlace where, Vector3 shift, IReadOnlyDictionary<string, float> housings,
        IReadOnlyDictionary<string, (float Housing, LaserMount Mount)>? away = null)
    {
        RemoveObjects();
        fixtures.Clear();
        lasers.Clear();
        bySpot.Clear();
        place = where;
        territory = PluginService.ClientState.TerritoryType;
        for (var i = 0; i < where.Mounts.Length; i++)
        {
            var (id, at, yaw) = where.Mounts[i];
            var spot = new FurnitureSpot(FurnitureSpots.IdOf(at), i + 1, at, yaw);
            var fixture = new Fixture { Id = id, At = at, Yaw = yaw, Spot = spot };
            Array.Copy(Unknown, fixture.Poses, ModelCount);
            fixtures.Add(fixture);
            bySpot[spot.Id] = fixture;
        }
        foreach (var mount in where.Lasers)
            lasers.Add(new Laser { Mount = mount });
        spots = fixtures.Select(f => f.Spot).ToList();
        StandTruss(shift, housings);
        // A laser that may hang behind a screen: its turn out of the box, beams and body (its body turned about its clamp).
        foreach (var laser in lasers)
        {
            if (away is null || !away.TryGetValue(laser.Mount.Id, out var outward)
                || !trussBySpot.TryGetValue("truss_" + laser.Mount.Id, out var stand))
                continue;
            laser.Away = outward.Mount;
            laser.Stand = stand;
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, outward.Housing - stand.Spot.Rotation);
            stand.AwayPoses = (PartPose[])trussStill.Clone();
            foreach (var model in stand.Uses)
                stand.AwayPoses[model] = new PartPose(Vector3.Zero, turn);
        }
        LayOutEdge(where.Edge);
        LayOutMoments(where.Moments);
        LayOutScreens(where.Moments);
        reportAt = DateTime.UtcNow.AddSeconds(4);
        posedFor = default;
        lastBeats = double.NaN;
        PluginService.Log.Information($"[stage rig] Hung {fixtures.Count} moving heads, {lasers.Count} lasers and {trussBySpot.Count} truss pieces {where.Name}: " +
                                      string.Join(", ", fixtures.Select(f => $"{f.Id} {f.At:0.00}").Concat(lasers.Select(l => $"{l.Mount.Id} {l.Mount.At:0.00}"))));
    }

    /// <summary>Every piece of the truss at its spot; an LED strip with all its colours, the dark one showing.</summary>
    private void StandTruss(Vector3 shift, IReadOnlyDictionary<string, float> housings)
    {
        trussBySpot.Clear();
        if (layout is null)
        {
            trussSpots = [];
            return;
        }
        var number = 0;
        foreach (var piece in layout.Pieces)
        {
            var names = piece.Variants.Length > 0 ? piece.Variants : [piece.Model];
            if (!names.All(trussModel.ContainsKey))
                continue;
            var yaw = housings.TryGetValue(piece.Id, out var turned) ? turned : piece.Yaw;
            var stand = new TrussStand
            {
                Piece = piece,
                Spot = new FurnitureSpot("truss_" + piece.Id, ++number, piece.At + shift, yaw),
                Uses = names.Select(n => trussModel[n]).ToArray(),
            };
            if (piece.Variants.Length > 0)
            {
                stand.Poses = (PartPose[])trussStill.Clone();
                foreach (var name in piece.Variants)
                {
                    var model = trussModel[name];
                    stand.Poses[model] = PartPose.Hidden;
                    if (name.EndsWith("_dark", StringComparison.Ordinal))
                        stand.Dark = model;
                    else if (name.EndsWith("_white", StringComparison.Ordinal))
                        stand.White = model;
                    else if (name.Length > 4 && name[^4] == '_' && name[^3] == 'h' && int.TryParse(name[^2..], out var hue) && hue is >= 0 and < Hues)
                        stand.Hue[hue] = model;
                }
                if (stand.Dark >= 0)
                    stand.Poses[stand.Dark] = PartPose.AtFurnishing;
            }
            trussBySpot[stand.Spot.Id] = stand;
        }
        StandCones();
        trussSpots = trussBySpot.Values.Select(s => s.Spot).ToList();
    }

    private IReadOnlyList<PartPose> TrussPosesAt(FurnitureSpot spot)
    {
        Refresh();
        if (!trussBySpot.TryGetValue(spot.Id, out var stand))
            return trussStill;
        if (stand.Cone is { } cone)
            return ConePoses(stand, cone);
        if (TrussLayout.IsWall(stand.Piece.Id))
            return WallStands(stand.Piece.Id) ? trussStill : trussHidden;
        return stand.TurnedAway && stand.AwayPoses is not null ? stand.AwayPoses : stand.Poses ?? trussStill;
    }

    /// <summary>Everything down, the probe beams too.</summary>
    public string TakeDown()
    {
        var was = place is not null || probes.Count > 0;
        RemoveProbes();
        RemoveObjects();
        place = null;
        fixtures.Clear();
        lasers.Clear();
        bySpot.Clear();
        spots = [];
        trussBySpot.Clear();
        trussSpots = [];
        LayOutEdge(null);
        LayOutMoments(null);
        LayOutScreens(null);
        effectFiles.Remove();
        return was ? "taken down." : "none was up.";
    }

    public string Status()
    {
        var probing = probes.Count > 0 ? $" {probes.Count} probe beams up." : "";
        if (place is null)
            return "not hung. /grid debug stage-rig hangs it over you; stage-rig stage, on the venue's stage." + probing;
        var lights = fixtures.Count(f => f.Light is not null);
        var beams = fixtures.Count(f => f.Beam.Up);
        var lenses = fixtures.Count(f => f.Lens.Up);
        var laserBeams = lasers.Sum(l => l.Beams.Count(b => b.Up));
        return $"{fixtures.Count} moving heads {place.Name}, {ProgramName(Program)}{(AutoProgram ? " (changing every 8 bars)" : "")}: " +
               $"{lights} lights{(Shadows ? " with shadows" : "")}, {beams} beams ({Beam}), {lenses} lens glows. " +
               $"{lasers.Count} lasers ({LaserLook}), {laserBeams} beams. Haze {(haze.Up ? "on" : "off")}. " +
               $"Truss: {(ShowTruss ? $"{trussBySpot.Count} pieces" : "hidden")}. Edge spectrum: {(EdgeSpectrum ? EdgeStatus : "off")}. " +
               $"{visualiser.Describe()}." + probing;
    }

    /// <summary>The models' side, a line per head, for the window.</summary>
    public string ModelStatus() => heads.Status() + "\n" + (truss?.Status() ?? $"truss: not in the deck ({layoutError})") + "\n" + ledProp.Status() + "\n" + ballProp.Status() + "\n" + screenProp.Status();

    public static string ProgramName(RigProgram program) => program switch
    {
        RigProgram.Down => "straight down",
        RigProgram.Fan => "fan over the crowd",
        RigProgram.Circles => "circles on the floor",
        RigProgram.Crossfire => "crossing sweeps",
        RigProgram.Jump => "a new spot every beat",
        RigProgram.OnTheDj => "all on the DJ",
        RigProgram.Burst => "a star out from the middle",
        _ => "ballyhoo",
    };

    /// <summary>
    /// The VFX project's probe beam at the three sizes it asked to see (2026-12-10), level, starting 2 yalms in front of
    /// the player and pointing the way they face, 5 yalms apart, each its own colour: scale 1 (a 1-yalm stub), 4 x 4 x 12
    /// (12 long, 4 across its end) and 0.5 x 0.5 x 30 (does the beam follow a stretch along it alone?). The lower row is
    /// its own smoke texture (probe_beam), the upper row the game's (probe_beam_vtex): one row drawing and not the other
    /// says the hand-off's texture isn't being served. Pressed again, they move to where the player is now.
    /// </summary>
    public string ProbeTest()
    {
        RemoveProbes();
        var player = PluginService.Objects.LocalPlayer;
        if (player is null)
            return "no character to put them in front of.";
        if (!effectFiles.Ensure())
            return $"the probe isn't served: {effectFiles.State}";
        territory = PluginService.ClientState.TerritoryType;

        var yaw = player.Rotation;
        var forward = new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
        var right = new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        Vector3[] scales = [Vector3.One, new(4f, 4f, 12f), new(0.5f, 0.5f, 30f)];
        var made = new List<string>();
        foreach (var (path, height) in new[] { (ProbeBeam, 1.2f), (ProbeBeamGameTexture, 3.2f) })
        {
            for (var i = 0; i < scales.Length; i++)
            {
                var effect = VfxObject.Create(path, "GridNrootUpdate.StageRigProbe");
                if (effect is null)
                {
                    made.Add($"{Path.GetFileName(path)} x{scales[i].Z:0}: the game made none");
                    continue;
                }
                effect->SomeFlags &= 0xF7;
                effect->Position = player.Position + forward * 2f + right * ((i - 1) * 5f) + new Vector3(0f, height, 0f);
                effect->Rotation = turn;
                effect->Scale = scales[i];
                effect->NotifyTransformChanged();
                var colour = new Vector4(StageVisualiser.Colours[i], 1f);
                effect->Color = colour;
                effect->Update(0f);
                probes.Add(((nint)effect, colour));
                made.Add($"{Path.GetFileName(path)} at scale {scales[i].X:0.#} x {scales[i].Y:0.#} x {scales[i].Z:0.#}");
            }
        }
        PluginService.Log.Information($"[stage rig] Probe beams: {string.Join("; ", made)}");
        return $"{probes.Count} probe beams in front of you, pointing the way you face: lower row probe_beam (its own texture), upper row " +
               "probe_beam_vtex (the game's); left to right scale 1 (cyan), 4 x 4 x 12 (magenta), 0.5 x 0.5 x 30 (violet). " +
               "/grid debug stage-rig off takes them down.";
    }

    private void RemoveProbes()
    {
        foreach (var (pointer, _) in probes)
        {
            var effect = (VfxObject*)pointer;
            effect->CleanupRender();
            effect->Dtor(1);
        }
        probes.Clear();
    }

    private IReadOnlyList<PartPose> PosesAt(FurnitureSpot spot)
    {
        Refresh();
        return bySpot.TryGetValue(spot.Id, out var fixture) ? fixture.Poses : Unknown;
    }

    /// <summary>
    /// Once a frame, whoever asks first (this rig's update, or the models' poses): the show moves on, every head turns
    /// towards its aim, and its parts, light and beam are worked out from where it now points.
    /// </summary>
    private void Refresh()
    {
        var frame = PluginService.Framework.LastUpdateUTC;
        if (frame == posedFor)
            return;
        var dt = posedFor == default ? 0f : Math.Clamp((float)(frame - posedFor).TotalSeconds, 0f, 0.25f);
        posedFor = frame;
        if (place is null || fixtures.Count == 0)
            return;

        moment = now();
        CountWaveBeat();

        // The heads and lasers: lit, lifting on the beat. The visualiser's flash, from its floor up to full, becomes a
        // lift from 1 - BeatDip up to full, at the same moments; at rest (no music) both are full.
        // How full the music is, eased; full at rest, while a change is shown, or when not followed.
        var full = FollowEnergy && visualiser.Hearing ? Math.Clamp((visualiser.Energy - EmptyAt) / (FullAt - EmptyAt), 0f, 1f) : 1f;
        fullness += (full - fullness) * MathF.Min(1f, dt / FullnessEase);

        var floor = visualiser.Floor;
        var lift = floor >= 1f ? 1f : Math.Clamp((moment.Brightness - floor) / (1f - floor), 0f, 1f);
        var dip = Math.Clamp(BeatDip, 0f, 1f) * (QuietDip + (1f - QuietDip) * fullness);
        var light = QuietLight + (1f - QuietLight) * fullness;
        lit = light * (1f - dip * (1f - lift));

        var previewing = previewLeft > 0f;
        previewLeft = MathF.Max(0f, previewLeft - dt);
        previewTime += dt;
        if (visualiser.Hearing)
            quietFor = 0f;
        else if (previewing)
            quietFor = previewLeft > 0f ? 0f : QuietBeforeRest;
        else
            quietFor = MathF.Min(quietFor + dt, QuietBeforeRest);
        var resting = quietFor >= QuietBeforeRest;
        rigResting = resting;
        moveRate += ((resting ? RestingSpeed : Speed * (QuietMoves + (1f - QuietMoves) * fullness)) - moveRate) * MathF.Min(1f, dt / RateEase);
        if (!double.IsNaN(lastBeats))
            showBeats += Math.Max(0.0, moment.Beats - lastBeats) * moveRate;
        lastBeats = moment.Beats;
        if (moment.Beat)
            chase = (chase + 1) % fixtures.Count;

        // Each program for BeatsPerProgram beats, in turn; held while resting, when the heads look down anyway.
        var slot = (int)Math.Floor(moment.Beats / BeatsPerProgram);
        if (!resting && programSlot >= 0 && slot != programSlot)
        {
            if (AutoProgram)
                Program = (RigProgram)(((int)Program + 1) % Enum.GetValues<RigProgram>().Length);
            if (AutoLasers && LaserLook != LaserProgram.Off)
                LaserLook = (LaserProgram)((int)LaserLook % (Enum.GetValues<LaserProgram>().Length - 1) + 1);
        }
        programSlot = slot;

        // The heads' colour: their palette's (the show's by default), moving with the music as the show's does.
        var scheme = visualiser.Scheme;
        lightColour = visualiser.ColourOf(scheme.For(ColourGroup.Lights) ?? scheme.ShowColours);
        laserColour = visualiser.ColourOf(scheme.For(ColourGroup.Lasers) ?? scheme.ShowColours);

        // The truss's LED strips: the heads' colour, dark between flashes.
        var led = moment.Brightness >= LensLit ? LensFor(lightColour) : DarkLens;
        foreach (var stand in trussBySpot.Values)
        {
            if (stand.Poses is null || stand.Lit == led)
                continue;
            stand.Lit = led;
            var show = led switch
            {
                DarkLens => stand.Dark,
                WhiteLens => stand.White,
                _ => stand.Hue[led - FirstHueLens],
            };
            if (show < 0)
                show = stand.Dark;
            foreach (var model in stand.Uses)
                stand.Poses[model] = model == show ? PartPose.AtFurnishing : PartPose.Hidden;
        }

        for (var i = 0; i < fixtures.Count; i++)
        {
            var f = fixtures[i];
            var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, f.Yaw);
            var pivot = f.At + Vector3.Transform(HeadAt, yaw);
            // One switched off rests looking down at the stage, dark; one behind a screen that stands looks out.
            var on = IsOn(f.Id);
            var program = resting || !on ? RigProgram.Down
                : Program != RigProgram.Down && BehindScreen(pivot) ? RigProgram.Burst
                : Program;
            var aim = RigShow.Aim(program, place, i, fixtures.Count, showBeats) - pivot;
            f.Motion.Step(Vector3.Transform(aim, Quaternion.Inverse(yaw)), dt);

            var pan = Quaternion.CreateFromAxisAngle(Vector3.UnitY, f.Motion.Pan);
            var headTurn = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitX, f.Motion.Tilt), pan));
            f.BeamTurn = Quaternion.Normalize(Quaternion.Concatenate(headTurn, yaw));
            var beam = Vector3.Transform(Vector3.UnitZ, f.BeamTurn);
            f.LensAt = pivot + beam * (LensZ + 0.01f);
            f.Throw = place.Throw(f.LensAt, beam);

            f.Colour = lightColour;
            f.Brightness = !on ? 0f
                : Flash == RigFlash.Chase && !visualiser.Resting && i != chase
                    ? MathF.Min(lit, light * (1f - dip))
                    : lit;

            f.Poses[BaseModel] = PartPose.AtFurnishing;
            f.Poses[YokeModel] = new PartPose(YokeAt, pan);
            f.Poses[HeadModel] = new PartPose(HeadAt, headTurn);
            var lens = f.Brightness >= LensLit ? LensFor(f.Colour) : DarkLens;
            for (var model = DarkLens; model < ModelCount; model++)
                f.Poses[model] = model == lens ? new PartPose(HeadAt, headTurn) : PartPose.Hidden;
        }
    }

    /// <summary>The lit lens nearest a colour: white when it is pale, else the nearest of the twelve hues.</summary>
    private static int LensFor(Vector3 colour)
    {
        var most = MathF.Max(colour.X, MathF.Max(colour.Y, colour.Z));
        var least = MathF.Min(colour.X, MathF.Min(colour.Y, colour.Z));
        if (most <= 1e-4f || (most - least) / most < 0.3f)
            return WhiteLens;
        float hue;
        var range = most - least;
        if (most == colour.X)
            hue = (colour.Y - colour.Z) / range;
        else if (most == colour.Y)
            hue = 2f + (colour.Z - colour.X) / range;
        else
            hue = 4f + (colour.X - colour.Y) / range;
        var degrees = (hue * 60f + 360f) % 360f;
        return FirstHueLens + (int)MathF.Round(degrees / (360f / Hues)) % Hues;
    }

    // Each part's time a frame, for Stage Control's PERFORMANCE section (FrameCost): the rig's own aiming and sounds are
    // the rest, outside these.
    private static readonly int CostRig = FrameCost.Slot("Rig: aiming, sounds"), CostLights = FrameCost.Slot("Rig: real lights"),
        CostBeams = FrameCost.Slot("Rig: beams, lens glows"), CostLasers = FrameCost.Slot("Rig: lasers"),
        CostMoments = FrameCost.Slot("Rig: haze, moments"), CostLeds = FrameCost.Slot("Rig: LEDs, screens"),
        CostSpeakers = FrameCost.Slot("Rig: speakers, rings");

    /// <summary>What the rig has in the scene now, for Stage Control's PERFORMANCE section.</summary>
    public RigCounts Counts()
    {
        int lights = 0, shadowed = 0;
        foreach (var f in fixtures)
        {
            if (f.Light is null)
                continue;
            lights++;
            if ((f.Light->RenderLight->LightFlags & LightFlags.DynamicShadows) != 0)
                shadowed++;
        }
        var models = heads.StandingObjects + (truss?.StandingObjects ?? 0) + ledProp.StandingObjects + ballProp.StandingObjects + screenProp.StandingObjects;
        return new RigCounts(lights, shadowed, Spawned.Live + probes.Count, models);
    }

    private void OnUpdate(IFramework _)
    {
        using var cost = FrameCost.Measure(CostRig);
        // A sound plays on after the rig comes down (it's never long): closed once it's done.
        UpdateSounds();
        if (place is null && probes.Count == 0)
            return;
        try
        {
            // A loading screen or another zone: down now, while the scene still holds it.
            if (PluginService.Condition[ConditionFlag.BetweenAreas] || PluginService.Condition[ConditionFlag.BetweenAreas51] ||
                PluginService.ClientState.TerritoryType != territory)
            {
                TakeDown();
                return;
            }
            // Penumbra restarted: the effects' files are served again, and the effects made again from them.
            if (effectFiles.TakeRestart())
            {
                RemoveEffects();
                RemoveProbes();
            }
            foreach (var (pointer, colour) in probes)
                ((VfxObject*)pointer)->Color = colour;
            if (place is null)
                return;

            // A few seconds after hanging, what stands: every model's objects, whether they loaded from the deck's files.
            if (reportAt != default && DateTime.UtcNow >= reportAt)
            {
                reportAt = default;
                PluginService.Log.Information($"[stage rig] Standing {place.Name} after 4 s: {Status()}\n{ModelStatus()}");
            }

            Refresh();
            var served = effectFiles.Ensure();
            using (FrameCost.Measure(CostLights))
            {
                foreach (var f in fixtures)
                    UpdateLight(f);
            }
            using (FrameCost.Measure(CostBeams))
            {
                foreach (var f in fixtures)
                {
                    UpdateBeam(f, served);
                    UpdateLens(f, served);
                }
            }
            using (FrameCost.Measure(CostLasers))
                UpdateLasers(served);
            using (FrameCost.Measure(CostMoments))
            {
                UpdateHaze(served);
                UpdateMoments(served);
            }
            using (FrameCost.Measure(CostLeds))
                UpdateLeds();
            using (FrameCost.Measure(CostSpeakers))
            {
                UpdateWaves(served);
                UpdateRings(served);
                UpdateHorns(served);
            }
        }
        catch (Exception ex)
        {
            PluginService.Log.Warning(ex, "[stage rig] Update failed; taking it down.");
            TakeDown();
        }
    }

    private void UpdateLight(Fixture f)
    {
        if (!RealLights || Effects < StageEffects.Medium || !IsOn(f.Id))
        {
            RemoveLight(f);
            return;
        }
        if (f.Light is null)
        {
            f.Light = SceneLight.Create(LightShape.SpotLight, $"GridNrootUpdate.StageRig.{f.Id}", null);
            if (f.Light is null)
                return;
            var setup = f.Light->RenderLight;
            setup->Transform = (GameTransform*)&f.Light->Position;
            setup->LightShape = LightShape.SpotLight;
            setup->MaxRange = RenderLight.UnlimitedMaxRange;
            setup->FalloffType = LightFalloffType.Quadratic;
            setup->FalloffFactor = 1f;
            setup->FlatLightSkewAngleDegrees = default;
            setup->CharacterShadowRange = 50f;
            setup->ShadowPlaneNear = 0.5f;
            setup->ShadowPlaneFar = 40f;
        }

        var light = f.Light;
        light->Position = f.LensAt;
        light->Rotation = f.BeamTurn;
        light->Scale = Vector3.One;
        light->NotifyTransformChanged();
        light->UpdateTransforms(false);

        var render = light->RenderLight;
        render->LightFlags = LightFlags.SpecularHighlights |
                             (Shadows && Effects == StageEffects.Full ? LightFlags.DynamicShadows | LightFlags.CharacterShadows | LightFlags.ObjectShadows : 0);
        render->SpotLightAngleDegrees = ConeDegrees;
        render->AngularFalloffDegrees = MathF.Max(2f, ConeDegrees * 0.4f);
        render->Range = MathF.Max(8f, f.Throw + 4f);
        render->Color = f.Colour;
        render->Intensity = Brightness * f.Brightness;
        light->UpdateMaterials();
    }

    private void UpdateBeam(Fixture f, bool served)
    {
        var path = Beam switch
        {
            RigBeam.StageBeam => StageBeamEffect,
            RigBeam.HousingGlow => GlowEffect,
            RigBeam.Probe => ProbeBeam,
            RigBeam.ProbeGameTexture => ProbeBeamGameTexture,
            _ => null,
        };
        // The VFX project's files only once Penumbra serves them: never ask the game for a file that isn't there.
        if (path is null || !IsOn(f.Id) || (Beam != RigBeam.HousingGlow && !(served && effectFiles.Has(path))))
        {
            f.Beam.Remove();
            return;
        }
        if (!f.Beam.Ensure(path))
            return;

        var colour = new Vector4(f.Colour * (f.Brightness * BeamStrength), 1f);
        if (Beam == RigBeam.HousingGlow)
        {
            var turn = Quaternion.Normalize(Quaternion.Concatenate(EffectOntoBeam, f.BeamTurn));
            f.Beam.Place(f.LensAt - Vector3.Transform(EffectHead, turn), turn, Vector3.One, colour);
            return;
        }
        // As long as the throw, as wide as the cone where it lands.
        var width = MathF.Max(0.05f, 2f * f.Throw * MathF.Tan(ConeDegrees * MathF.PI / 360f));
        f.Beam.Place(f.LensAt, f.BeamTurn, new Vector3(width, width, MathF.Max(0.1f, f.Throw)), colour);
    }

    private void UpdateLens(Fixture f, bool served)
    {
        if (!LensGlow || !served || !effectFiles.Has(LensEffect) || !IsOn(f.Id))
        {
            f.Lens.Remove();
            return;
        }
        if (!f.Lens.Ensure(LensEffect))
            return;
        // LensAt is 0.01 in front of the lens face, where the VFX project asks for it.
        f.Lens.Place(f.LensAt, f.BeamTurn, new Vector3(LensScale), new Vector4(f.Colour * f.Brightness, 1f));
    }

    /// <summary>
    /// Each laser's fan of beams, as <see cref="RigShow.Laser"/> points them: from its aperture, turned from its facing,
    /// each beam as long as its throw (the last of the effect, which fades out, past where it lands), lit with the heads,
    /// in the lasers' colours.
    /// </summary>
    private void UpdateLasers(bool served)
    {
        var wanted = LaserLook != LaserProgram.Off && !rigResting && served && effectFiles.Has(LaserEffect) ? Math.Clamp(LaserBeams, 1, MostLaserBeams) : 0;
        // stage_laser's core is already 2.6 bright (its Col): tinted at 1 or less, as the VFX project asks.
        var colour = new Vector4(Vector3.Min(Vector3.One, laserColour * (lit * LaserStrength)), 1f);
        for (var li = 0; li < lasers.Count; li++)
        {
            var laser = lasers[li];
            laser.Ends.Clear();
            var count = IsOn(laser.Mount.Id) ? wanted : 0;
            while (laser.Beams.Count > count)
            {
                laser.Beams[^1].Remove();
                laser.Beams.RemoveAt(laser.Beams.Count - 1);
            }
            while (laser.Beams.Count < count)
                laser.Beams.Add(new Spawned());

            // Behind a screen that stands, its beams would light the screen's back: turned out of the box, body and all.
            var turnedAway = laser.Away is not null && BehindScreen(laser.Mount.At);
            if (laser.Stand is { } stand)
                stand.TurnedAway = turnedAway;
            var mount = turnedAway ? laser.Away!.Value : laser.Mount;
            var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, mount.Yaw);
            for (var k = 0; k < laser.Beams.Count; k++)
            {
                if (!laser.Beams[k].Ensure(LaserEffect))
                    continue;
                // The program's beam, kept off the DJ: never swept across them (pan), never through their head (tilt).
                var (pan, tilt) = RigShow.Laser(LaserLook, li, k, laser.Beams.Count, mount.Tilt, showBeats);
                pan = mount.Pan(pan);
                tilt = MathF.Min(tilt, mount.MostTilt);
                var turn = Quaternion.Normalize(Quaternion.Concatenate(
                    Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitX, tilt), Quaternion.CreateFromAxisAngle(Vector3.UnitY, pan)),
                    facing));
                // Stopped by the stage, the floor or the truss itself.
                var reach = place!.Throw(mount.At, Vector3.Transform(Vector3.UnitZ, turn), LaserReach);
                laser.Ends.Add(mount.At + Vector3.Transform(Vector3.UnitZ, turn) * reach);
                laser.Beams[k].Place(mount.At, turn, new Vector3(1f, 1f, MathF.Max(0.5f, reach / LaserShown)), colour);
            }
        }
    }

    private void UpdateHaze(bool served)
    {
        if (!Haze || Effects < StageEffects.Medium || !served || !effectFiles.Has(HazeEffect))
        {
            haze.Remove();
            return;
        }
        if (haze.Ensure(HazeEffect))
            haze.Place(place!.HazeAt, Quaternion.Identity, Vector3.One, new Vector4(new Vector3(HazeStrength), 1f));
    }

    private static void RemoveLight(Fixture f)
    {
        if (f.Light is null)
            return;
        var made = f.Light;
        f.Light = null;
        made->CleanupRender();
        made->Dtor(1);
    }

    /// <summary>Every effect down (the lights stay).</summary>
    private void RemoveEffects()
    {
        foreach (var f in fixtures)
        {
            f.Beam.Remove();
            f.Lens.Remove();
        }
        foreach (var laser in lasers)
        {
            foreach (var beam in laser.Beams)
                beam.Remove();
            laser.Beams.Clear();
        }
        haze.Remove();
        RemoveWaves();
        RemoveRings();
        RemoveHorns();
        RemoveMoments();
    }

    private void RemoveObjects()
    {
        RemoveEffects();
        foreach (var f in fixtures)
            RemoveLight(f);
    }

    /// <summary>One of the moving head's or the truss's files, embedded as stage/name (see the .csproj).</summary>
    private static byte[] Embedded(string name)
    {
        using var stream = typeof(StageRig).Assembly.GetManifestResourceStream("stage/" + name)
                           ?? throw new InvalidOperationException($"{name} isn't in the deck: build it with tools/PropBuilder (movinghead, truss) into WorldProps/Assets/Stage.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public void Dispose()
    {
        PluginService.Framework.Update -= OnUpdate;
        TakeDown();
        heads.Dispose();
        truss?.Dispose();
        ledProp.Dispose();
        ballProp.Dispose();
        screenProp.Dispose();
        effectFiles.Dispose();
        DisposeSounds();
    }
}
