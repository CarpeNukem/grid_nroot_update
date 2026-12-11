using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GridNrootUpdate.WorldProps;

namespace GridNrootUpdate.Stage;

/// <summary>An LED screen on the venue's stage: the middle of its casing's bottom edge, its turn (it faces +z turned by it) and its width.</summary>
internal readonly record struct ScreenSpot(string Id, Vector3 At, float Yaw, float Width);

/// <summary>A black bar holding a screen up: from one point to another, this thick, its sides turned by a yaw.</summary>
internal readonly record struct ScreenBar(Vector3 From, Vector3 To, float Thick, float Yaw);

/// <summary>
/// The stage's LED screens (the owner, 2026-12-10: a pixelated screen, 256 x 128 LEDs, "Behind DJ + two side screens",
/// "The DJ picks theirs", the Grid logo between sets). Solid models (tools/PropBuilder screens): a casing, and a face per
/// logo, all standing at every screen, only the picked logo's face shown. The middle screen and the side screens each
/// show their own (the owner, 2026-12-11): a logo, or a visualiser, lit on the dark face by the LED kit's cells (see
/// StageRig.Leds.cs), the logo coming back while no music is heard. What each shows travels in the shared show.
/// </summary>
internal sealed unsafe partial class StageRig
{
    // Bump with tools/PropBuilder/ScreenModel.cs's prefix (and with the glow: the game keeps a material by its path).
    private const string ScreenPrefix = "grid_screen2_";

    // How much the screens' faces glow. 2.5 at first (the LEDs cover part of the panel and the mips average them with
    // the gaps); a logo glared at that (the owner, 2026-12-11, a screenshot of RHAS on the back screen: "still too
    // bright?"), so 1: a face's brightest colours now just glow, short of the bloom.
    private const float ScreenGlow = 1f;

    /// <summary>The logos a screen shows, in ScreenModel.Logos' order: an id (what travels) and a name.</summary>
    public static readonly (string Id, string Name)[] ScreenLogos =
    [
        ("grid", "The Grid"),
        ("carpe", "Carpe Nukem"),
        ("blackberry", "Blackberry"),
        ("catato", "Catato"),
        ("drakode", "Drakode"),
        ("k_v", "K_V"),
        ("kagetsu", "Kagetsu"),
        ("rhas", "Rhas"),
        ("vanta", "Vanta"),
        ("shaala", "Shaala"),
        ("fiara", "Fiara"),
    ];

    /// <summary>The logo between sets.</summary>
    public const string GridLogo = "grid";

    private const int FrameModel = 0, BarModel = 1, DarkModel = 2, FirstLogoModel = 3;

    // The countdown's faces (ScreenModel.Counts: count_10 down to count_1) after the logos', and every face's count.
    private static int FirstCountModel => FirstLogoModel + ScreenLogos.Length;

    private static int ScreenModels => FirstCountModel + CountFrom;

    private static string[] CountIds => Enumerable.Range(1, CountFrom).Reverse().Select(n => $"count_{n}").ToArray();

    private readonly List<FurnitureSpot> screenSpots = [];
    private readonly Dictionary<string, PartPose[]> screenPoses = new();
    private readonly Dictionary<string, float> screenWidth = new();

    // Which screen each bar holds up (its arms or legs go with it), by their spots' ids.
    private readonly Dictionary<string, string> barScreen = new();
    private static readonly PartPose[] NoScreen = Enumerable.Repeat(PartPose.Hidden, ScreenModels).ToArray();
    private string midLogo = GridLogo, sideLogo = GridLogo;

    /// <summary>The LED screens on the venue's stage.</summary>
    public bool Screens { get; set; } = true;

    /// <summary>What the middle screen (behind the DJ) shows, and the side screens.</summary>
    public ScreenShow MidShow { get; set; } = ScreenShow.Logo;

    public ScreenShow SideShow { get; set; } = ScreenShow.Logo;

    // What the screens show on this deck: their logos at a low effects level.
    private ScreenShow MidShown => Effects >= StageEffects.Medium ? MidShow : ScreenShow.Logo;

    private ScreenShow SideShown => Effects >= StageEffects.Medium ? SideShow : ScreenShow.Logo;

    /// <summary>The middle screen's logo: one of <see cref="ScreenLogos"/>' ids (anything else is the Grid's).</summary>
    public string MidLogo
    {
        get => midLogo;
        set => midLogo = IsLogo(value) ? value : GridLogo;
    }

    /// <summary>The side screens' logo.</summary>
    public string SideLogo
    {
        get => sideLogo;
        set => sideLogo = IsLogo(value) ? value : GridLogo;
    }

    public static bool IsLogo(string id) => ScreenLogos.Any(l => l.Id == id);

    public static string LogoName(string id) => ScreenLogos.FirstOrDefault(l => l.Id == id).Name ?? "The Grid";

    /// <summary>Between sets: the Grid's logo on every screen.</summary>
    public void ScreensBetweenSets()
    {
        MidLogo = SideLogo = GridLogo;
        MidShow = SideShow = ScreenShow.Logo;
    }

    private WorldProp MakeScreenProp()
    {
        var faces = ScreenLogos.Select(l => l.Id).Concat(CountIds).ToArray();
        var models = new[] { "screen_frame", "screen_bar", "screen_dark" }.Concat(faces.Select(id => $"screen_{id}")).ToArray();
        var textures = new[] { "screen_frame_d", "screen_frame_s", "screen_s", "flat_n", "screen_dark_d" }.Concat(faces.Select(id => $"screen_{id}_d")).ToArray();
        var materials = new[] { new PropMaterial("frame", "screen_frame_d", "flat_n", "screen_frame_s"), new PropMaterial("dark", "screen_dark_d", "flat_n", "screen_s") }
            .Concat(faces.Select(id => new PropMaterial(id, $"screen_{id}_d", "flat_n", "screen_s")))
            .ToArray();
        var screen = Enumerable.Range(0, models.Length).Where(k => k != BarModel).ToArray();
        int[] bar = [BarModel];
        return new WorldProp(
            new PropSpec
            {
                Tag = "GridStageScreens",
                Folder = Folder,
                Prefix = ScreenPrefix,
                FurnitureIds = [],
                Models = models,
                Textures = textures,
                Materials = materials,
                Glow = ScreenGlow,
                Resource = Embedded,
                HideFurnishing = false,
                ShouldShow = () => Screens && place?.Moments is not null,
                Places = () => screenSpots,
                ModelsAt = spot => screenWidth.ContainsKey(spot.Id) ? screen : bar,
                Poses = ScreenPosesAt,
            },
            PluginService.PluginInterface,
            PluginService.Framework,
            PluginService.Condition,
            PluginService.ClientState,
            PluginService.Data,
            PluginService.Log);
    }

    /// <summary>The screens for a new place (none without its moments: the venue's stage only).</summary>
    private void LayOutScreens(StageMomentSpots? spots)
    {
        screenSpots.Clear();
        screenWidth.Clear();
        screenPoses.Clear();
        barScreen.Clear();
        if (spots is null)
            return;
        for (var i = 0; i < spots.Screens.Length; i++)
        {
            var screen = spots.Screens[i];
            var id = $"screen_{screen.Id}";
            screenSpots.Add(new FurnitureSpot(id, i + 1, screen.At, screen.Yaw));
            screenWidth[id] = screen.Width;
            screenPoses[id] = new PartPose[ScreenModels];
        }

        // Each bar: the 1 x 1 x 1 box stood at its start, its +y turned along it, stretched to its length.
        for (var i = 0; i < spots.ScreenBars.Length; i++)
        {
            var bar = spots.ScreenBars[i];
            var id = $"screen_bar_{i:00}";
            var along = bar.To - bar.From;
            var length = along.Length();
            var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, bar.Yaw);
            // The spot turns the bar by its yaw after the pose's turn: undo it round the turn along the bar.
            var turn = Quaternion.Concatenate(Quaternion.Concatenate(yaw, UpTo(along / length)), Quaternion.Inverse(yaw));
            var poses = Enumerable.Repeat(PartPose.Hidden, ScreenModels).ToArray();
            poses[BarModel] = new PartPose(Vector3.Zero, turn, true, new Vector3(bar.Thick, length, bar.Thick));
            screenSpots.Add(new FurnitureSpot(id, 100 + i, bar.From, bar.Yaw));
            screenPoses[id] = poses;
            // The screen it holds: the nearest, seen from above (the back screen's arms, a side screen's legs).
            var held = spots.Screens.MinBy(sc => new Vector2(sc.At.X - bar.From.X, sc.At.Z - bar.From.Z).LengthSquared());
            barScreen[id] = $"screen_{held.Id}";
        }
    }

    /// <summary>The turn taking +y to <paramref name="direction"/> (a unit vector).</summary>
    private static Quaternion UpTo(Vector3 direction)
    {
        var axis = Vector3.Cross(Vector3.UnitY, direction);
        var dot = Math.Clamp(Vector3.Dot(Vector3.UnitY, direction), -1f, 1f);
        if (axis.LengthSquared() < 1e-10f)
            return dot > 0f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(dot));
    }

    /// <summary>
    /// Whether a screen stands: switched on in STAGE's scene. One switched off is gone, its casing and its arms or legs
    /// with it (the owner, 2026-12-11: "no sense in a black screen without an image"). A countdown shows on the screens
    /// that stand; with every screen off, it brings the back screen for its ten seconds, so it's never unseen.
    /// </summary>
    private bool ScreenStands(string id)
        => ScreenUp(id) || (CountShown > 0 && id == "screen_back" && !ScreenUnits.Any(s => ScreenUp(s.Id)));

    /// <summary>A screen switched on, the back screen not while the speaker wall stands (the two never show together: the VFX project, 2026-12-11).</summary>
    private bool ScreenUp(string id) => IsOn(id) && !(id == "screen_back" && WallUp);

    /// <summary>
    /// A screen's casing and its face, W wide and W/2 tall (their depth as built): the picked logo's, or the dark one
    /// under a visualiser (its logo while no music is heard); the other faces hidden. A bar's pose is fixed. A screen
    /// switched off, and what holds it up, all hidden.
    /// </summary>
    private IReadOnlyList<PartPose> ScreenPosesAt(FurnitureSpot spot)
    {
        if (!screenPoses.TryGetValue(spot.Id, out var poses))
            return [];
        if (!screenWidth.TryGetValue(spot.Id, out var width))
            return barScreen.TryGetValue(spot.Id, out var held) && !ScreenStands(held) ? NoScreen : poses;
        if (!ScreenStands(spot.Id))
            return NoScreen;
        var size = new PartPose(Vector3.Zero, Quaternion.Identity, true, new Vector3(width, width, 1f));
        var middle = spot.Id == "screen_back";
        var logo = middle ? midLogo : sideLogo;
        // A countdown takes every screen that stands; otherwise the logo, or the dark face under a visualiser.
        var count = CountShown;
        var dark = count == 0 && (middle ? MidShown : SideShown) != ScreenShow.Logo && !ScreensResting;
        poses[FrameModel] = size;
        poses[BarModel] = PartPose.Hidden;
        poses[DarkModel] = dark ? size : PartPose.Hidden;
        for (var k = 0; k < ScreenLogos.Length; k++)
            poses[FirstLogoModel + k] = count == 0 && !dark && ScreenLogos[k].Id == logo ? size : PartPose.Hidden;
        for (var k = 0; k < CountFrom; k++)
            poses[FirstCountModel + k] = count == CountFrom - k ? size : PartPose.Hidden;
        return poses;
    }
}
