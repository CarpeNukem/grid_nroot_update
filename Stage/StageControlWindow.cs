using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GridNrootUpdate.Stage;

/// <summary>
/// STAGE CONTROL, a debug window (/grid debug stage): the music as the deck hears it (spectrum, waveform, levels, beats
/// and tempo) and the test light that follows it.
/// </summary>
internal sealed partial class StageControlWindow
{
    private static readonly string[] SourceNames = ["The game", "Whole PC"];
    private static readonly (LightReaction Reaction, string Name)[] Reactions =
    [
        (LightReaction.ColourCycle, "Colour cycle, steady (no music)"),
        (LightReaction.BassPulse, "Colour cycle, flashing"),
        (LightReaction.MusicColour, "Colour from the music, flashing"),
        (LightReaction.ColourEveryBar, "New colour every bar, flashing"),
    ];
    private static readonly (FlashTrigger Trigger, string Name)[] Triggers =
    [
        (FlashTrigger.Beat, "The beat (steady, on time, keeps going through breaks)"),
        (FlashTrigger.Kick, "The kick (every kick drum as it's heard)"),
    ];

    private static readonly (RigFlash Flash, string Name)[] RigFlashes =
    [
        (RigFlash.Together, "All together"),
        (RigFlash.Chase, "Chase, a head a beat"),
    ];
    private static readonly (RigBeam Beam, string Name)[] RigBeams =
    [
        (RigBeam.None, "None (light only)"),
        (RigBeam.StageBeam, "VFX stage beam"),
        (RigBeam.HousingGlow, "Indirect Lighting's glow (game file)"),
        (RigBeam.Probe, "VFX probe beam"),
        (RigBeam.ProbeGameTexture, "VFX probe beam, game texture"),
    ];

    private readonly StageControl stage;
    private readonly Func<float> uiScale;
    private readonly Func<bool> atVenue;
    private readonly MusicFrame frame = new();
    private bool open, focus;

    public StageControlWindow(StageControl stage, Func<float> uiScale, Func<bool> atVenue)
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
        ImGui.SetNextWindowSize(new Vector2(640, 760) * scale, ImGuiCond.FirstUseEver);
        if (focus)
        {
            ImGui.SetNextWindowFocus();
            focus = false;
        }

        if (!ImGui.Begin("STAGE CONTROL // DEBUG###grid_stage_control", ref open))
        {
            ImGui.End();
            return;
        }

        var keep = stage.KeepWhenUiHidden;
        if (ImGui.Checkbox("Stay up when the game's UI is hidden", ref keep))
            stage.KeepWhenUiHidden = keep;
        ImGui.SameLine();
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "the rest of the deck still hides; the lights run either way");
        ImGui.Spacing();
        DrawShare();
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        DrawPerformance(scale);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        stage.Analyser.Read(frame);
        DrawMusic(scale);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        DrawLight(scale);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        DrawRig(scale);
        ImGui.End();
    }

    private void DrawRig(float scale)
    {
        var rig = stage.Rig;
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "MOVING HEADS");
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted,
            "The DJ truss: moving heads, lasers, LED strips and speakers (the VFX project's design, shipped in the deck). The lights follow the colour and flashes above. Only you see it.");

        using (CyberdeckTheme.PushAccentButton())
        {
            if (ImGui.Button("HANG OVER ME"))
                ReportRig(rig.HangOverPlayer());
            ImGui.SameLine();
            var here = atVenue();
            ImGui.BeginDisabled(!here);
            if (ImGui.Button("HANG ON THE STAGE"))
                ReportRig(rig.ChooseStage());
            ImGui.EndDisabled();
            if (!here && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("The stage's mounts are the venue's: at the venue only.");
        }
        ImGui.SameLine();
        if (ImGui.Button("TAKE DOWN##rig"))
            rig.ChooseDown();
        ImGui.SameLine();
        if (ImGui.Button("PROBE BEAMS"))
            ReportRig(rig.ProbeTest());
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The VFX project's test beam at three sizes, in front of you: lower row its own texture, upper row the game's.");

        ImGui.Spacing();
        ImGui.TextUnformatted("Program:");
        foreach (var program in Enum.GetValues<RigProgram>())
        {
            if (ImGui.RadioButton(StageRig.ProgramName(program), rig.Program == program))
                rig.Program = program;
        }
        var auto = rig.AutoProgram;
        if (ImGui.Checkbox("Change program every 8 bars", ref auto))
            rig.AutoProgram = auto;

        var speed = rig.Speed;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Movement speed", ref speed, 0.25f, 2f, "%.2fx"))
            rig.Speed = speed;
        ImGui.SameLine();
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "against the beat; the motors cap it");

        ImGui.Spacing();
        ImGui.TextUnformatted("On the beat:");
        foreach (var (flash, name) in RigFlashes)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton(name, rig.Flash == flash))
                rig.Flash = flash;
        }
        var beatDip = rig.BeatDip * 100f;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Heads and lasers dip between beats (%)", ref beatDip, 0f, 100f, "%.0f"))
            rig.BeatDip = beatDip / 100f;
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "They stay lit and lift on each beat; the LED strips and the test light blink with the flash above.");

        ImGui.TextUnformatted("Beam in the air:");
        foreach (var (beam, name) in RigBeams)
        {
            if (ImGui.RadioButton(name, rig.Beam == beam))
                rig.Beam = beam;
        }
        var lens = rig.LensGlow;
        if (ImGui.Checkbox("Lens glow (VFX)", ref lens))
            rig.LensGlow = lens;
        ImGui.SameLine();
        var showTruss = rig.ShowTruss;
        if (ImGui.Checkbox("Truss and speakers", ref showTruss))
            rig.ShowTruss = showTruss;

        var lights = rig.RealLights;
        if (ImGui.Checkbox("Real lights", ref lights))
            rig.RealLights = lights;
        ImGui.SameLine();
        var shadows = rig.Shadows;
        if (ImGui.Checkbox("Shadows##rig", ref shadows))
            rig.Shadows = shadows;
        ImGui.SameLine();
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "eight shadowed lights cost the most");

        var brightness = rig.Brightness;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Brightness##rig", ref brightness, 0.5f, 20f, "%.1f"))
            rig.Brightness = brightness;

        var cone = rig.ConeDegrees;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Beam width (degrees)", ref cone, 3f, 40f, "%.0f"))
            rig.ConeDegrees = cone;

        var strength = rig.BeamStrength;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Beam strength", ref strength, 0f, 2f, "%.2f"))
            rig.BeamStrength = strength;

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "LASERS");
        ImGui.SameLine();
        foreach (var look in Enum.GetValues<LaserProgram>())
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{look}##laser", rig.LaserLook == look))
                rig.LaserLook = look;
        }
        var laserBeams = rig.LaserBeams;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderInt("Beams per laser", ref laserBeams, 1, StageRig.MostLaserBeams))
            rig.LaserBeams = laserBeams;
        var laserStrength = rig.LaserStrength;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Laser strength", ref laserStrength, 0f, 1f, "%.2f"))
            rig.LaserStrength = laserStrength;

        var haze = rig.Haze;
        if (ImGui.Checkbox("Haze over the stage (VFX)", ref haze))
            rig.Haze = haze;
        ImGui.SameLine();
        var hazeStrength = rig.HazeStrength;
        ImGui.SetNextItemWidth(160 * scale);
        if (ImGui.SliderFloat("##haze", ref hazeStrength, 0f, 1.5f, "%.2f"))
            rig.HazeStrength = hazeStrength;

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "STAGE EDGE");
        var edge = rig.EdgeSpectrum;
        if (ImGui.Checkbox("Spectrum along the stage's front edge", ref edge))
            rig.EdgeSpectrum = edge;
        ImGui.SameLine();
        var peaks = rig.EdgePeaks;
        if (ImGui.Checkbox("Peak caps", ref peaks))
            rig.EdgePeaks = peaks;

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted,
            $"{StageRig.EdgeBarsPerSide} bars each side of the logo, bass by the logo, highs at the ends; on the venue's stage. Now: {rig.EdgeStatus}.");

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "SPEAKERS");
        var speakerLights = rig.SpeakerLights;
        if (ImGui.Checkbox("Rings on the subs, meters on the line arrays", ref speakerLights))
            rig.SpeakerLights = speakerLights;
        ImGui.SameLine();
        var waves = rig.SpeakerWaves;
        if (ImGui.Checkbox("Sound waves on the beat", ref waves))
            rig.SpeakerWaves = waves;
        var wall = rig.SpeakerWall;
        if (ImGui.Checkbox("Speaker wall behind the DJ (the back screen comes down for it)", ref wall))
            rig.SpeakerWall = wall;
        foreach (var (id, name) in StageRig.WallNames)
        {
            ImGui.SameLine();
            var stands = rig.IsOn(id);
            if (ImGui.Checkbox($"{id[4..]}###wallStack{id}", ref stands))
                rig.SwitchOn(id, stands);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(name);
        }

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, $"Light effects: {rig.EffectFilesState}");

        ImGui.Spacing();
        ImGui.TextWrapped(rig.Status());
        if (rig.IsUp && ImGui.TreeNode("Models##rig"))
        {
            ImGui.TextUnformatted(rig.ModelStatus());
            ImGui.TreePop();
        }
    }

    private static void ReportRig(string message)
        => PluginService.Chat.Print($"DEBUG: Stage rig: {message}", "TheGrid");

    private void DrawMusic(float scale)
    {
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "MUSIC");

        ImGui.TextUnformatted("Listen to:");
        for (var i = 0; i < SourceNames.Length; i++)
        {
            ImGui.SameLine();
            var source = (MusicSource)i;
            if (ImGui.RadioButton(SourceNames[i], stage.Source == source) && stage.Source != source)
                stage.SelectSource(source);
        }

        ImGui.SameLine();
        if (stage.Capture is null)
        {
            using (CyberdeckTheme.PushAccentButton())
            {
                if (ImGui.Button("LISTEN"))
                    stage.Listen(stage.Source);
            }
        }
        else if (ImGui.Button("STOP"))
        {
            stage.StopListening();
        }

        var state = stage.Capture?.State ?? "not listening. The game: its own sound only. Whole PC: everything you hear.";
        ImGui.TextColored(stage.Capture is { Failed: true } ? CyberdeckTheme.Palette.Error : CyberdeckTheme.Palette.TextMuted, state);

        var gain = stage.GainDb;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Gain (dB)", ref gain, -GainFit.MostGainDb, GainFit.MostGainDb, "%.0f"))
            stage.GainDb = gain;
        if (ImGui.IsItemDeactivatedAfterEdit())
            stage.SaveMusicSettings();
        ImGui.SameLine();
        ImGui.BeginDisabled(!stage.Listening || stage.Fit.Running);
        if (ImGui.Button("FIT GAIN TO THIS MUSIC"))
            stage.StartFit();
        ImGui.EndDisabled();
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted,
            stage.Fit.Status.Length > 0 ? stage.Fit.Status : "With music playing, FIT sets the gain for it. Gain and source are kept for next time.");
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, stage.Songs?.Status() ?? "Song test: in Debug builds only.");
        if (stage.Songs is not null && ImGui.IsItemHovered())
            ImGui.SetTooltip("A test: whether your Penumbra shows when a song starts for a character (as PlayerSync gives you a DJ's music).\nIt changes nothing on the stage; it writes \"[stage music test]\" lines to the log (/xllog).");

        ImGui.Spacing();
        DrawSpectrum(scale);
        ImGui.Spacing();
        DrawWave(scale);
        ImGui.Spacing();
        DrawMeters(scale);
    }

    private void DrawSpectrum(float scale)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 160 * scale);
        drawList.AddRectFilled(origin, origin + size, ImGui.GetColorU32(CyberdeckTheme.Palette.Panel), 3 * scale);

        // The bars follow the sound's own loudest, so even a near-silent room fills them. While the deck doesn't count it
        // as music (the lights and the stage edge resting) they're drawn faint and say so (the owner, 2026-12-10: "it's
        // quiet now but I see this").
        var music = frame.Hearing;
        var shade = music ? 1f : 0.28f;
        var slot = size.X / MusicFrame.BandCount;
        var gap = MathF.Max(1f, slot * 0.18f);
        var cap = MathF.Max(2f, 2.5f * scale);
        for (var band = 0; band < MusicFrame.BandCount; band++)
        {
            var tint = CyberdeckTheme.WithAlpha(Vector4.Lerp(CyberdeckTheme.Palette.Cyan, CyberdeckTheme.Palette.Magenta, band / (float)(MusicFrame.BandCount - 1)), shade);
            var left = origin.X + band * slot + gap / 2;
            var right = left + slot - gap;
            var bottom = origin.Y + size.Y;
            var top = bottom - frame.Bands[band] * (size.Y - cap * 2);
            if (top < bottom)
                drawList.AddRectFilled(new Vector2(left, top), new Vector2(right, bottom), ImGui.GetColorU32(tint));
            var peak = bottom - frame.Peaks[band] * (size.Y - cap * 2);
            drawList.AddRectFilled(new Vector2(left, peak - cap), new Vector2(right, peak), ImGui.GetColorU32(CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Text, shade)));
        }
        if (!music)
        {
            var note = frame.LevelDb <= -119f ? "silent" : "not music: the lights and the stage edge rest";
            var noteSize = ImGui.CalcTextSize(note);
            drawList.AddText(origin + new Vector2((size.X - noteSize.X) / 2, (size.Y - noteSize.Y) / 2), ImGui.GetColorU32(CyberdeckTheme.Palette.Text), note);
        }

        // Where 100 Hz, 1 kHz and 10 kHz fall on the log scale.
        foreach (var (hz, label) in new[] { (100f, "100"), (1000f, "1k"), (10000f, "10k") })
        {
            var x = origin.X + size.X * MathF.Log(hz / 30f) / MathF.Log(16000f / 30f);
            drawList.AddLine(new Vector2(x, origin.Y), new Vector2(x, origin.Y + size.Y), ImGui.GetColorU32(CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Border, 0.6f)));
            drawList.AddText(new Vector2(x + 3 * scale, origin.Y + 2 * scale), ImGui.GetColorU32(CyberdeckTheme.Palette.TextMuted), label);
        }

        ImGui.Dummy(size);
    }

    private void DrawWave(float scale)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 70 * scale);
        drawList.AddRectFilled(origin, origin + size, ImGui.GetColorU32(CyberdeckTheme.Palette.Panel), 3 * scale);
        var middle = origin.Y + size.Y / 2;
        drawList.AddLine(new Vector2(origin.X, middle), new Vector2(origin.X + size.X, middle), ImGui.GetColorU32(CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Border, 0.6f)));

        var colour = ImGui.GetColorU32(CyberdeckTheme.Palette.Magenta);
        var last = Vector2.Zero;
        for (var i = 0; i < MusicFrame.WaveLength; i++)
        {
            var point = new Vector2(
                origin.X + size.X * i / (MusicFrame.WaveLength - 1),
                middle - Math.Clamp(frame.Wave[i], -1f, 1f) * (size.Y / 2 - 2 * scale));
            if (i > 0)
                drawList.AddLine(last, point, colour, 1.5f * scale);
            last = point;
        }

        ImGui.Dummy(size);
    }

    private void DrawMeters(float scale)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var meter = new Vector2((width - 40 * scale) / 5 - 8 * scale, 14 * scale);
        Meter("LEVEL", frame.Level, CyberdeckTheme.Palette.Text, meter, scale);
        ImGui.SameLine();
        Meter("KICK", frame.Kick, CyberdeckTheme.Palette.Amber, meter, scale);
        ImGui.SameLine();
        Meter("BASS", frame.Bass, CyberdeckTheme.Palette.Magenta, meter, scale);
        ImGui.SameLine();
        Meter("MID", frame.Mid, StageColour(2), meter, scale);
        ImGui.SameLine();
        Meter("HIGH", frame.High, CyberdeckTheme.Palette.Cyan, meter, scale);

        // The beat: a dot that lights on each one and fades.
        ImGui.SameLine();
        var drawList = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos() + new Vector2(16 * scale, meter.Y + ImGui.GetTextLineHeightWithSpacing() / 2);
        var glow = MathF.Exp(-frame.SinceBeat / 0.15f);
        drawList.AddCircleFilled(at, 9 * scale, ImGui.GetColorU32(CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Magenta, 0.15f + 0.85f * glow)));
        ImGui.Dummy(new Vector2(32 * scale, meter.Y + ImGui.GetTextLineHeightWithSpacing()));

        var tempo = frame.Bpm > 0f
            ? $"{frame.Bpm:0} BPM ({frame.Confidence:P0} sure)"
            : frame.Hearing ? "finding the tempo..." : "no tempo: nothing heard";
        ImGui.TextUnformatted($"{tempo}   beats {frame.Beats}   level {(frame.LevelDb <= -119f ? "silent" : $"{frame.LevelDb:0} dBFS")}" +
                             (frame.SampleRate > 0 ? $"   {frame.SampleRate} Hz" : ""));

        // Sound coming in, too quiet to count as music (a friend's deck, 2026-12-10: her stream needed +12 dB). No amount
        // is suggested: a quiet room looks the same, and gain enough to pass it would have footsteps flashing the lights.
        var gain = stage.Analyser.GainDb;
        if (stage.Capture is { Failed: false } && !frame.Hearing && frame.LevelDb > -100f && frame.LevelDb + gain < MusicAnalyser.MusicLevelDb)
        {
            ImGui.TextColored(CyberdeckTheme.Palette.Magenta,
                "Quiet: if music is playing, press FIT GAIN TO THIS MUSIC (or turn the music up). With none playing, leave Gain as it is.");
        }
    }

    private static void Meter(string label, float value, Vector4 colour, Vector2 size, float scale)
    {
        ImGui.BeginGroup();
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, label);
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        drawList.AddRectFilled(origin, origin + size, ImGui.GetColorU32(CyberdeckTheme.Palette.Panel), 2 * scale);
        drawList.AddRectFilled(origin, origin + new Vector2(size.X * Math.Clamp(value, 0f, 1f), size.Y), ImGui.GetColorU32(colour), 2 * scale);
        ImGui.Dummy(size);
        ImGui.EndGroup();
    }

    private void DrawLight(float scale)
    {
        var light = stage.Light;
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "TEST LIGHT");
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Hangs over where you stand. Only you see it.");

        using (CyberdeckTheme.PushAccentButton())
        {
            if (ImGui.Button("SPOT OVER ME"))
                Report(light.Place(spot: true));
            ImGui.SameLine();
            if (ImGui.Button("ALL-ROUND OVER ME"))
                Report(light.Place(spot: false));
        }
        ImGui.SameLine();
        if (ImGui.Button("TAKE DOWN"))
            light.Remove();
        ImGui.SameLine();
        var shadows = light.Shadows;
        if (ImGui.Checkbox("Shadows", ref shadows))
            light.Shadows = shadows;
        ImGui.SameLine();
        var showEffect = light.ShowEffect;
        if (ImGui.Checkbox("Indirect Lighting's effect", ref showEffect))
            light.ShowEffect = showEffect;

        ImGui.Spacing();
        ImGui.TextUnformatted("Colour:");
        foreach (var (reaction, name) in Reactions)
        {
            if (ImGui.RadioButton(name, stage.Visualiser.Reaction == reaction))
                stage.Visualiser.Reaction = reaction;
        }

        ImGui.Spacing();
        ImGui.TextUnformatted("Flashes on:");
        foreach (var (trigger, name) in Triggers)
        {
            if (ImGui.RadioButton(name, stage.Visualiser.FlashOn == trigger))
                stage.Visualiser.FlashOn = trigger;
        }
        var half = stage.Visualiser.HalfTime;
        if (ImGui.Checkbox("Half time (every other beat: flashes, moves, colours, the floor)", ref half))
            stage.Visualiser.HalfTime = half;
        if (stage.Visualiser.FlashOn == FlashTrigger.Beat)
        {
            var clock = stage.Visualiser.Clock;
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, ClockState(clock, stage.LightsUp));
            var nudge = clock.NudgeSeconds * 1000f;
            ImGui.SetNextItemWidth(220 * scale);
            if (ImGui.SliderFloat("Beat timing (ms)", ref nudge, -150f, 150f, "%+.0f"))
                clock.NudgeSeconds = nudge / 1000f;
            ImGui.SameLine();
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "less: flash earlier; more: later");
        }

        ImGui.Spacing();
        var depth = stage.Visualiser.Depth * 100f;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Drop between flashes (%)", ref depth, 0f, StageVisualiser.MostDepth * 100f, "%.0f"))
            stage.Visualiser.Depth = depth / 100f;

        var flash = stage.Visualiser.FlashSeconds * 1000f;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Flash length (ms)", ref flash, StageVisualiser.LeastFlashSeconds * 1000f, StageVisualiser.MostFlashSeconds * 1000f, "%.0f"))
            stage.Visualiser.FlashSeconds = flash / 1000f;

        var fade = stage.Visualiser.FadeSeconds * 1000f;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Fade after a flash (ms)", ref fade, 0f, StageVisualiser.MostFadeSeconds * 1000f, "%.0f"))
            stage.Visualiser.FadeSeconds = fade / 1000f;
        ImGui.SameLine();
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "0: a hard blink; 250 and up: a swell");

        var brightness = light.Brightness;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Brightness", ref brightness, 0.5f, 12f, "%.1f"))
            light.Brightness = brightness;

        var cone = light.ConeDegrees;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderFloat("Cone (degrees)", ref cone, 10f, 90f, "%.0f"))
            light.ConeDegrees = cone;

        // What the light shows this frame.
        ImGui.Spacing();
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var swatch = new Vector2(48 * scale, 24 * scale);
        var shown = light.IsUp ? light.ShownColour * light.ShownBrightness : Vector3.Zero;
        drawList.AddRectFilled(origin, origin + swatch, ImGui.GetColorU32(new Vector4(shown, 1f)), 3 * scale);
        drawList.AddRect(origin, origin + swatch, ImGui.GetColorU32(CyberdeckTheme.Palette.Border), 3 * scale);
        ImGui.Dummy(swatch);
        ImGui.SameLine();
        ImGui.TextWrapped(light.Status());
    }

    private static string ClockState(BeatClock clock, bool lightUp)
    {
        if (!lightUp)
            return "Beat clock: runs while the test light or the moving heads are up.";
        if (clock.Running)
            return clock.Unheard <= 2
                ? $"Beat clock: keeping time at {clock.Bpm:0.0} BPM."
                : $"Beat clock: no drums, keeping time at {clock.Bpm:0.0} BPM ({clock.Unheard} of {BeatClock.CoastBeats} beats).";
        return clock.Bpm > 0f
            ? "Beat clock: waiting for a beat to start on (flashing on beats as heard)."
            : "Beat clock: waiting for the tempo (flashing on beats as heard).";
    }

    private static Vector4 StageColour(int index) => new(StageVisualiser.Colours[index], 1f);

    private static void Report(string message)
        => PluginService.Chat.Print($"DEBUG: Stage light: {message}", "TheGrid");
}
