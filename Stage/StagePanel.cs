using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GridNrootUpdate.Stage;

/// <summary>A preset program: a name, and the show's settings as the shared show sends them (those it holds).</summary>
internal sealed record StagePreset(string Name, string Settings, string About);

/// <summary>
/// STAGE (/grid stage): what everyone gets in place of the debug window, which is the owner's alone (the owner,
/// 2026-12-10: "I don't want to give out that debug window to everyone. We'll make 'preset' programs."). A DJ or a
/// manager picks a preset, or their own saved on their deck, and sets the show by hand: the heads' and lasers' programs,
/// the colours of everything, what the stage's edge and screens show (the owner, 2026-12-11), the one-off moments and
/// the atmosphere; it all goes to every deck at the venue. Everyone picks what their deck listens to and its gain. The
/// deck listens by default whenever the stage's lights are up.
/// </summary>
internal sealed partial class StagePanel
{
    private static readonly string[] SourceNames = ["The game", "Whole PC"];

    // Each group's name in the window, in ColourGroup's order.
    private static readonly (ColourGroup Group, string Name, string About)[] Groups =
    [
        (ColourGroup.Lights, "Spotlights", "The moving heads' light, beams and lenses, and the truss's LED strips."),
        (ColourGroup.Lasers, "Lasers", "The lasers' beams."),
        (ColourGroup.Edge, "Stage edge", "The visualiser along the stage's front edge, its colours laid out from the logo outward (blocks: up the stack)."),
        (ColourGroup.Screens, "Screens", "The screens' visualisers, their colours laid out up the screen (spectrum), out from the middle row (waveform) or across (waveline). A logo keeps its own."),
        (ColourGroup.Fog, "Floor haze", "The haze over the main floor (White: the same as the stage's)."),
        (ColourGroup.Mirror, "Mirror ball", "The mirror ball's rays and spots: white as under a white pin spot, or tinted."),
        (ColourGroup.Pyro, "CO2, sparks, flames", "The one-off moments and the held sparks: their natural colours, or tinted."),
        (ColourGroup.Floor, "Dance floor", "The dance floor's tiles while they play a pattern (VISUALS): each lit tile takes one of the palette's colours."),
    ];

    private readonly StageControl stage;
    private readonly Func<float> uiScale;
    private readonly Func<bool> atVenue;
    private readonly MusicFrame frame = new();
    private bool open, focus;
    private string said = string.Empty, presetName = string.Empty;

    public StagePanel(StageControl stage, Func<float> uiScale, Func<bool> atVenue)
    {
        this.stage = stage;
        this.uiScale = uiScale;
        this.atVenue = atVenue;
    }

    public bool IsOpen => open;

    public void Open()
    {
        open = true;
        focus = true;
    }

    public void Draw()
    {
        if (!open)
            return;

        var scale = uiScale();
        using var fontScale = CyberdeckTheme.PushFontScale(scale);
        using var theme = CyberdeckTheme.Push(scale);
        ImGui.SetNextWindowSize(new Vector2(480, 620) * scale, ImGuiCond.FirstUseEver);
        if (focus)
        {
            ImGui.SetNextWindowFocus();
            focus = false;
        }

        if (!ImGui.Begin("STAGE###grid_stage", ref open))
        {
            ImGui.End();
            return;
        }

        // Setting the show is a driver's (a DJ's or a manager's), and the owner's to try unlinked.
        var drives = stage.Share.Drives || StageControl.IsOwner();
        if (ImGui.BeginTabBar("##stage_tabs"))
        {
            if (ImGui.BeginTabItem("SHOW"))
            {
                DrawShow(drives, scale);
                ImGui.EndTabItem();
            }
            if (drives && ImGui.BeginTabItem("SCENE"))
            {
                DrawScene(scale);
                ImGui.EndTabItem();
            }
            if (drives && ImGui.BeginTabItem("LIGHTS"))
            {
                DrawLights(scale);
                ImGui.EndTabItem();
            }
            if (drives && ImGui.BeginTabItem("COLOURS"))
            {
                DrawColours(scale);
                ImGui.EndTabItem();
            }
            if (drives && ImGui.BeginTabItem("VISUALS"))
            {
                DrawVisuals(scale);
                ImGui.EndTabItem();
            }
            if (drives && stage.Rig.HasMoments && ImGui.BeginTabItem("MOMENTS"))
            {
                DrawMoments(scale);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("MUSIC"))
            {
                DrawMusic(scale);
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }

        ImGui.Spacing();
        ImGui.Separator();
        var keep = stage.KeepWhenUiHidden;
        if (ImGui.Checkbox("Stay up when the game's UI is hidden", ref keep))
            stage.KeepWhenUiHidden = keep;

        if (StageControl.IsOwner())
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("DEBUG WINDOW"))
                stage.Window.Open();
        }

        ImGui.End();
    }

    private void DrawShow(bool drives, float scale)
    {
        var share = stage.Share;
        if (!share.Follow)
        {
            var follow = false;
            if (ImGui.Checkbox("Follow the venue's show", ref follow))
                share.Follow = follow;
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Off: your deck doesn't play the venue's lights.");
            return;
        }

        if (!atVenue())
        {
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "The stage is at the venue: its lights come up there when the DJ starts the show.");
            return;
        }

        var trouble = share is { Linked: false, LinkError: not null };
        ImGui.TextColored(trouble ? CyberdeckTheme.Palette.Amber : CyberdeckTheme.Palette.TextMuted, share.Status);
        if (share.Linked && share.ShowBy is { } by)
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, $"Lights set by {by}" + (share.ShowAt is { } at ? $" at {at.ToLocalTime():HH:mm}." : "."));
        if (share.Refusal is { } refusal)
            ImGui.TextColored(CyberdeckTheme.Palette.Error, refusal);

        if (!drives)
            return;

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "PRESETS");
        var playing = stage.Rig.OnStage ? stage.PresetPlaying() : null;
        foreach (var preset in stage.Presets)
        {
            if (ImGui.RadioButton(preset.Name, preset == playing))
                said = stage.UsePreset(preset);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(preset.About);
        }

        var mine = stage.MyPresets;
        if (mine.Count > 0)
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Yours, saved on this deck:");
        foreach (var preset in mine)
        {
            if (ImGui.RadioButton($"{preset.Name}###my_{preset.Name}", preset == playing))
                said = stage.UsePreset(preset);
            ImGui.SameLine();
            if (ImGui.SmallButton($"DELETE###del_{preset.Name}"))
                said = stage.DeletePreset(preset.Name);
        }

        if (stage.Rig.OnStage && playing is null)
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Playing a show of its own: save it to keep it.");

        ImGui.SetNextItemWidth(200 * scale);
        ImGui.InputTextWithHint("##preset_name", "Name for this show", ref presetName, StageControl.MostPresetName);
        ImGui.SameLine();
        if (ImGui.Button("SAVE AS PRESET"))
        {
            said = stage.SavePreset(presetName);
            presetName = string.Empty;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Keeps the programs, colours, edge and screens on this deck. The moments, fog and mirror ball stay yours to play live.");

        ImGui.Spacing();
        ImGui.BeginDisabled(!stage.Rig.OnStage);
        if (ImGui.Button("LIGHTS DOWN"))
        {
            // Between sets the screens show the Grid's logo again.
            stage.Rig.ScreensBetweenSets();
            stage.Rig.ChooseDown();
            said = "The lights are down at every deck.";
        }
        ImGui.EndDisabled();
        if (said.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, said);
        }
    }

    /// <summary>The moving heads' and the lasers' programs.</summary>
    private void DrawLights(float scale)
    {
        var rig = stage.Rig;
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "SPOTLIGHTS");
        ImGui.SetNextItemWidth(200 * scale);
        if (ImGui.BeginCombo("Program###heads", StageRig.ProgramName(rig.Program)))
        {
            foreach (var program in Enum.GetValues<RigProgram>())
            {
                if (ImGui.Selectable(StageRig.ProgramName(program), rig.Program == program))
                    rig.Program = program;
            }
            ImGui.EndCombo();
        }
        var auto = rig.AutoProgram;
        if (ImGui.Checkbox("Change program every 8 bars###autoHeads", ref auto))
            rig.AutoProgram = auto;
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "With no music they look down at the stage; a change shows for 5 seconds first.");

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "LASERS");
        ImGui.SetNextItemWidth(200 * scale);
        if (ImGui.BeginCombo("Program###lasers", LaserName(rig.LaserLook)))
        {
            foreach (var program in Enum.GetValues<LaserProgram>())
            {
                if (ImGui.Selectable(LaserName(program), rig.LaserLook == program))
                    rig.LaserLook = program;
            }
            ImGui.EndCombo();
        }
        var autoLasers = rig.AutoLasers;
        if (ImGui.Checkbox("Change with the spotlights###autoLasers", ref autoLasers))
            rig.AutoLasers = autoLasers;

        var beams = rig.LaserBeams;
        ImGui.SetNextItemWidth(200 * scale);
        if (ImGui.SliderInt("Beams per laser", ref beams, 1, StageRig.MostLaserBeams))
            rig.LaserBeams = beams;
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Both move on the beat. With no music the lasers go out; a change shows for 5 seconds first.");

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Switch each spotlight, laser and screen on or off in SCENE.");

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "TEMPO");
        var half = stage.Visualiser.HalfTime;
        if (ImGui.Checkbox("Half time###halfTime", ref half))
            stage.Visualiser.HalfTime = half;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Everything on the beat goes half as fast: flashes, the heads' and lasers' moves, colour changes, the screens' colours and the dance floor.");
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Every other beat: for fast music, or a calmer show.");
        var energy = rig.FollowEnergy;
        if (ImGui.Checkbox("Follow the music's energy###followEnergy", ref energy))
            rig.FollowEnergy = energy;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(EnergyHint);
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Spotlights and lasers dim and slow down in breakdowns, full in the drops.");
    }


    private const string EnergyHint = "The spotlights and lasers follow how full the music is against its own last minute:\nin a breakdown they dim to about a third, move at half speed and lift less on the beat;\nin a drop, full. Turned up or down, the music reads the same.";

    private static string LaserName(LaserProgram program) => program switch
    {
        LaserProgram.Off => "Off",
        LaserProgram.Fan => "Fan",
        LaserProgram.Scan => "Scan",
        LaserProgram.Tunnel => "Tunnel",
        LaserProgram.Wave => "Wave",
        _ => "Sheet",
    };

    /// <summary>The show's palette, the DJ's own colours, and each group's colours.</summary>
    private void DrawColours(float scale)
    {
        var scheme = stage.Visualiser.Scheme;
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "SHOW COLOURS");
        if (PaletteCombo("Palette###palette", scheme.Show, scheme, null, scale) is { } show)
            scheme.Show = show;
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Everything set to Show colours moves through these with the music.");

        ImGui.TextUnformatted("Your colours:");
        for (var i = 0; i < scheme.CustomColours.Length; i++)
        {
            ImGui.SameLine();
            var colour = scheme.CustomColours[i];
            if (ImGui.ColorEdit3($"###mine{i}", ref colour, ImGuiColorEditFlags.NoInputs))
                scheme.CustomColours[i] = colour;
        }

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "EACH PART");
        foreach (var (group, name, about) in Groups)
        {
            if (PaletteCombo($"{name}###colours_{group}", scheme.Choice(group), scheme, group, scale) is { } choice)
                scheme.Choose(group, choice);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(about);
        }
    }

    /// <summary>A palette picker with each palette's colours beside its name; the one picked, or null.</summary>
    private static string? PaletteCombo(string label, string current, StageColours scheme, ColourGroup? group, float scale)
    {
        string? picked = null;
        Swatches(current == StagePalettes.Show || current == StagePalettes.Natural ? null : scheme.Palette(current), scale);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(180 * scale);
        if (!ImGui.BeginCombo(label, StageColours.Name(current)))
            return null;

        if (group is { } g)
        {
            if (ImGui.Selectable(StageColours.Name(StagePalettes.Show), current == StagePalettes.Show))
                picked = StagePalettes.Show;
            if (g == ColourGroup.Pyro && ImGui.Selectable(StageColours.Name(StagePalettes.Natural), current == StagePalettes.Natural))
                picked = StagePalettes.Natural;
        }
        foreach (var id in StagePalettes.All.Select(p => p.Id).Append(StagePalettes.Custom))
        {
            Swatches(scheme.Palette(id), scale);
            ImGui.SameLine();
            if (ImGui.Selectable($"{StageColours.Name(id)}###{label}_{id}", current == id))
                picked = id;
        }
        ImGui.EndCombo();
        return picked;
    }

    /// <summary>A palette's colours as small squares (blank space for none, so the pickers line up).</summary>
    private static void Swatches(Vector3[]? colours, float scale)
    {
        var size = new Vector2(10, 14) * scale;
        ImGui.BeginGroup();
        for (var i = 0; i < 7; i++)
        {
            if (i > 0)
                ImGui.SameLine(0f, 1f);
            if (colours is not null && i < colours.Length)
                ImGui.ColorButton($"##swatch{i}", new Vector4(colours[i], 1f), ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop | ImGuiColorEditFlags.NoBorder, size);
            else
                ImGui.Dummy(size);
        }
        ImGui.EndGroup();
    }

    /// <summary>What the stage's edge and the screens show.</summary>
    private void DrawVisuals(float scale)
    {
        var rig = stage.Rig;
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "STAGE EDGE");
        var edge = rig.EdgeSpectrum;
        if (ImGui.Checkbox("On###edge", ref edge))
            rig.EdgeSpectrum = edge;
        ImGui.SameLine();
        ImGui.SetNextItemWidth(160 * scale);
        if (ImGui.BeginCombo("Style###edgeStyle", StageRig.EdgeName(rig.EdgeLook)))
        {
            foreach (var style in Enum.GetValues<EdgeStyle>())
            {
                if (ImGui.Selectable(StageRig.EdgeName(style), rig.EdgeLook == style))
                    rig.EdgeLook = style;
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        var peaks = rig.EdgePeaks;
        if (ImGui.Checkbox("Peaks###edgePeaks", ref peaks))
            rig.EdgePeaks = peaks;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Bars and blocks hold each band's peak a moment.");

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "SPEAKERS");
        var speakerLights = rig.SpeakerLights;
        if (ImGui.Checkbox("Lights###speakerLights", ref speakerLights))
            rig.SpeakerLights = speakerLights;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Rings round the subs' woofers that swell with the bass, and a meter on each hanging speaker's\ncabinets: the highs at the top, the bass at the bottom. In the stage edge's colours.");
        ImGui.SameLine();
        var waves = rig.SpeakerWaves;
        if (ImGui.Checkbox("Sound waves###speakerWaves", ref waves))
            rig.SpeakerWaves = waves;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("On every beat a ring of light leaves each speaker towards the floor, widening and fading.\nAt the Medium effects level and up.");
        ImGui.SameLine();
        var wall = rig.SpeakerWall;
        if (ImGui.Checkbox("Speaker wall###speakerWall", ref wall))
            rig.SpeakerWall = wall;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Five stacks of speakers behind the DJ, lit by the spotlights, with rings round their speakers, light\nglowing up their horns from the throats (flaring on beats 2 and 4) and the spectrum on the middle one's\nLED panel. The back screen comes down while the wall stands. Switch each stack in SCENE.");

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "SCREENS");
        ImGui.SameLine();
        var screens = rig.Screens;
        if (ImGui.Checkbox("On###screens", ref screens))
            rig.Screens = screens;

        var midShow = rig.MidShow;
        var midLogo = rig.MidLogo;
        if (ScreenPicker("Middle", ref midShow, ref midLogo, scale))
        {
            rig.MidShow = midShow;
            rig.MidLogo = midLogo;
        }
        var sideShow = rig.SideShow;
        var sideLogo = rig.SideLogo;
        if (ScreenPicker("Sides", ref sideShow, ref sideLogo, scale))
        {
            rig.SideShow = sideShow;
            rig.SideLogo = sideLogo;
        }
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "A visualiser shows the logo while no music is heard; a change plays for 5 seconds to a stand-in beat first. LIGHTS DOWN puts the Grid's back.");

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "DANCE FLOOR");
        var floor = stage.Floor;
        ImGui.SetNextItemWidth(200 * scale);
        if (ImGui.BeginCombo("Tiles###floor", FloorTiles.Name(floor.Pattern)))
        {
            foreach (var pattern in Enum.GetValues<FloorPattern>())
            {
                if (ImGui.Selectable(FloorTiles.Name(pattern), floor.Pattern == pattern))
                    floor.Pattern = pattern;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(FloorTiles.About(pattern));
            }
            ImGui.EndCombo();
        }
        if (floor.TilesTrouble is { } trouble)
            ImGui.TextColored(CyberdeckTheme.Palette.Amber, trouble);
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "The tiles change on the beat (every other beat over 180 BPM), slowly with no music.");
    }

    private static bool ScreenPicker(string name, ref ScreenShow show, ref string logo, float scale)
    {
        var changed = false;
        ImGui.TextUnformatted($"{name}:");
        ImGui.SameLine(80 * scale);
        ImGui.SetNextItemWidth(150 * scale);
        if (ImGui.BeginCombo($"###{name}_show", StageRig.ShowName(show)))
        {
            foreach (var each in Enum.GetValues<ScreenShow>())
            {
                if (ImGui.Selectable(StageRig.ShowName(each), show == each))
                {
                    show = each;
                    changed = true;
                }
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(150 * scale);
        if (ImGui.BeginCombo($"Logo###{name}_logo", StageRig.LogoName(logo)))
        {
            foreach (var (id, logoName) in StageRig.ScreenLogos)
            {
                if (ImGui.Selectable(logoName, id == logo))
                {
                    logo = id;
                    changed = true;
                }
            }
            ImGui.EndCombo();
        }
        return changed;
    }

    /// <summary>A DJ's one-off moments, fired at every deck, and the atmosphere: fog, the mirror ball, sparks held.</summary>
    private void DrawMoments(float scale)
    {
        var rig = stage.Rig;
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "MOMENTS");
        var first = true;
        foreach (var shot in Enum.GetValues<StageShot>().Where(s => !StageRig.IsAdminShot(s)))
        {
            if (!first)
                ImGui.SameLine();
            first = false;
            var wait = rig.CooldownLeft(shot);
            var name = StageRig.ShotName(shot).ToUpperInvariant();
            ImGui.BeginDisabled(wait > 0f);
            if (ImGui.Button(wait > 0f ? $"{name} ({MathF.Ceiling(wait):0})###shot{shot}" : $"{name}###shot{shot}"))
                said = rig.Fire(shot);
            ImGui.EndDisabled();
        }

        var held = rig.SparksHeld;
        if (ImGui.Checkbox("Hold the sparks", ref held))
            rig.SparksHeld = held;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The fountains throw until you let go: a build-up. Let go on the drop, with CO2 or flames, so the cut doesn't show.");
        if (said.Length > 0)
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, said);

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "ATMOSPHERE");
        var fog = rig.Fog;
        if (ImGui.Checkbox("Floor haze###fog", ref fog))
            rig.Fog = fog;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The stage's haze, spread over the dance floor: the beams and lasers show in it.");
        ImGui.SameLine();
        var fogStrength = rig.FogStrength;
        ImGui.SetNextItemWidth(140 * scale);
        if (ImGui.SliderFloat("Strength###fogStrength", ref fogStrength, 0f, 1.5f, "%.2f"))
            rig.FogStrength = fogStrength;

        var ball = rig.MirrorBall;
        if (ImGui.Checkbox("Mirror ball", ref ball))
            rig.MirrorBall = ball;
        ImGui.SameLine();
        var turn = rig.MirrorTurnSeconds;
        ImGui.SetNextItemWidth(140 * scale);
        if (ImGui.SliderFloat("Seconds a turn", ref turn, 4f, 120f, "%.0f"))
            rig.MirrorTurnSeconds = turn;
        var mirror = rig.MirrorStrength;
        ImGui.SetNextItemWidth(140 * scale);
        if (ImGui.SliderFloat("Spots' brightness", ref mirror, 0f, 1.5f, "%.2f"))
            rig.MirrorStrength = mirror;
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Their colours are in COLOURS.");
    }

    private void DrawMusic(float scale)
    {
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "MUSIC");
        ImGui.SameLine();
        var listen = stage.ListenToMusic;
        if (ImGui.Checkbox("Listen while the lights are up", ref listen))
            stage.ListenToMusic = listen;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The lights follow the music your deck hears. It only reads the sound, on your PC: nothing is recorded or sent.");

        ImGui.TextUnformatted("Listen to:");
        for (var i = 0; i < SourceNames.Length; i++)
        {
            ImGui.SameLine();
            var source = (MusicSource)i;
            if (ImGui.RadioButton(SourceNames[i], stage.Source == source) && stage.Source != source)
                stage.SelectSource(source);
        }

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted,
            stage.Source == MusicSource.Game ? "The game: its own sound only." : "Whole PC: everything you hear, such as a music player or a stream.");

        stage.Analyser.Read(frame);
        if (stage.Capture is { Failed: true } failed)
        {
            ImGui.TextColored(CyberdeckTheme.Palette.Error, failed.State);
        }
        else if (!stage.Listening)
        {
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted,
                !stage.ListenToMusic ? "Not listening: the lights keep their own slow pace." : "Listens once the stage's lights are up.");
        }
        else if (frame.Hearing)
        {
            var clock = stage.Visualiser.Clock;
            ImGui.TextColored(CyberdeckTheme.Palette.Cyan, clock.Running && clock.Bpm > 0f ? $"Hearing music, {clock.Bpm:0} BPM." : "Hearing music.");
        }
        else if (frame.LevelDb > -100f)
        {
            ImGui.TextColored(CyberdeckTheme.Palette.Magenta, "Quiet: if music is playing, press FIT GAIN TO THIS MUSIC (or turn the music up).");
        }
        else
        {
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Nothing heard yet.");
        }

        var gain = stage.GainDb;
        ImGui.SetNextItemWidth(160 * scale);
        if (ImGui.SliderFloat("Gain (dB)", ref gain, -GainFit.MostGainDb, GainFit.MostGainDb, "%.0f"))
            stage.GainDb = gain;
        if (ImGui.IsItemDeactivatedAfterEdit())
            stage.SaveMusicSettings();
        ImGui.SameLine();
        ImGui.BeginDisabled(!stage.Listening || stage.Fit.Running);
        if (ImGui.Button("FIT GAIN TO THIS MUSIC"))
            stage.StartFit();
        ImGui.EndDisabled();
        if (stage.Fit.Status.Length > 0)
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, stage.Fit.Status);
    }
}
