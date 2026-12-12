using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace GridNrootUpdate.Stage;

/// <summary>
/// This frame's light from the music, the same for everything on the stage: its colour and brightness (0 to 1 of
/// full), whether a beat fell this frame, and the beats counted so far, whole and between, for moving on the music.
/// </summary>
internal readonly record struct StageMoment(Vector3 Colour, float Brightness, bool Beat, double Beats);

/// <summary>
/// The stage's pieces, owned together: what listens to the music, what reads it, what turns it into light, the test
/// light, the moving-head rig, the STAGE window everyone gets and the Stage Control debug window, the owner's alone.
/// In every build since 2.1.0 (the song test stays in Debug). Made at the venue, or on a stage command. It
/// listens to the music by itself while the lights are up (unless the player turned that off), and stops when they go
/// down and when the deck unloads.
/// </summary>
internal sealed class StageControl : IDisposable
{
    /// <summary>Whose the debug window is (the owner, 2026-12-10: everyone else gets the STAGE window's presets).</summary>
    public const string Owner = "Carpe Nukem@Raiden";

    // With no beat to follow, things on the stage move at this tempo.
    private const float RestingBpm = 110f;

    /// <summary>
    /// The gain a deck starts at until its player chooses one (the owner, 2026-12-11: "base gain should be more"; it was
    /// 0, and guests rarely open STAGE to raise it).
    /// </summary>
    public const float BaseGainDb = 12f;

    // How far a beat pulls the count to its whole number, so moves land on the beat without jumping.
    private const double BeatPull = 0.6;

    // Each part's time a frame, for the PERFORMANCE section (FrameCost).
    private static readonly int CostControl = FrameCost.Slot("Stage: control, listening"), CostShare = FrameCost.Slot("Stage: shared show"),
        CostFloor = FrameCost.Slot("Stage: dance floor"), CostMusic = FrameCost.Slot("Stage: music, beat clock");

    private readonly PluginConfig config;
    private readonly StageShowHost host;
    private readonly MusicFrame fitFrame = new();

    // Listening by itself: whether the capture running is the one it started (only that one stops with the lights), and
    // whether it has tried while the lights are up (a failed try waits for them to come up again, not every frame).
    private bool listeningByItself, triedWhileUp;
    private DateTime steppedFor;
    private StageMoment moment = new(StageVisualiser.Colours[0], 1f, false, 0d);
    private bool keepWhenUiHidden;

    public StageControl(Func<float> uiScale, Func<bool> atVenue, IArcadeLink link, Func<string?> character, PluginConfig config)
    {
        this.config = config;
        // The music source and gain this deck had last (the owner, 2026-12-10: a friend set her gain after every reload).
        Source = Enum.IsDefined((MusicSource)config.StageMusicSource) ? (MusicSource)config.StageMusicSource : MusicSource.Game;
        // A gain other than 0 from before StageGainChosen was kept is a chosen one.
        if (!config.StageGainChosen && config.StageGainDb != 0f && float.IsFinite(config.StageGainDb))
            config.StageGainChosen = true;
        Analyser.GainDb = config.StageGainChosen && float.IsFinite(config.StageGainDb)
            ? Math.Clamp(config.StageGainDb, -GainFit.MostGainDb, GainFit.MostGainDb)
            : BaseGainDb;
        Visualiser = new StageVisualiser(Analyser);
        Light = new StageLight(Visualiser, Now);
        // With the effects off this deck is out of the show: as if away from the venue (the rig down, the floor the
        // venue's, the show not followed), and back in it when they're on again.
        Func<bool> showHere = () => atVenue() && Effects != StageEffects.Off;
        Rig = new StageRig(Visualiser, Now, showHere);
        Floor = new DanceFloor(showHere, Visualiser, () => Rig.Previewing);
        Snow = new Snowfall(showHere, () => Effects);
        host = new StageShowHost(this);
        // The presets, as the shared show sends them: the rig's defaults, and a few calm looks made from them (the owner,
        // 2026-12-11: "let's do some nice presets maybe? nothing crazy"). Each changes only what it names.
        var defaults = StageShowHost.LookOnly(host.CaptureSettings(hung: true));
        Presets =
        [
            new StagePreset("Default look", defaults,
                "The rig's defaults: Indirect Lighting's glow on the beams, lasers fanning, the stage edge's spectrum."),
            Look(defaults, "Chill lounge", "Ocean blues and greens in half time: heads drifting slowly, a soft pulse, a waveform on the edge. For warm-ups and talk.",
                ("palette", "ocean"), ("program", RigProgram.Fan), ("autoProgram", false), ("speed", 0.5f),
                ("lasers", LaserProgram.Wave), ("autoLasers", false), ("laserBeams", 4), ("laserStrength", 0.45f),
                ("colour", LightReaction.ColourEveryBar), ("depth", 0.4f), ("flashLength", 0.2f), ("fade", 0.4f),
                ("beatDip", 0.15f), ("brightness", 8f), ("beamStrength", 1.1f), ("edgeStyle", EdgeStyle.Waveform), ("halfTime", true)),
            Look(defaults, "Sunset groove", "Pinks, oranges and violet; heads circling, lasers rippling, a new colour every bar.",
                ("palette", "sunset"), ("program", RigProgram.Circles), ("autoProgram", false), ("speed", 0.75f),
                ("lasers", LaserProgram.Wave), ("autoLasers", false), ("laserBeams", 6), ("laserStrength", 0.65f),
                ("colour", LightReaction.ColourEveryBar), ("depth", 0.6f), ("flashLength", 0.15f), ("fade", 0.25f),
                ("brightness", 10f), ("beamStrength", 1.3f), ("edgeStyle", EdgeStyle.Bars)),
            Look(defaults, "Neon club", "Vaporwave pink and cyan, heads crossing over the crowd, lasers scanning, a boombox meter on the edge.",
                ("palette", "vapour"), ("program", RigProgram.Crossfire), ("autoProgram", false), ("speed", 1f),
                ("lasers", LaserProgram.Scan), ("autoLasers", false), ("laserBeams", 6), ("laserStrength", 0.8f),
                ("colour", LightReaction.BassPulse), ("depth", 0.75f), ("brightness", 11f), ("beamStrength", 1.5f),
                ("edgeStyle", EdgeStyle.Blocks)),
            Look(defaults, "Ice", "Cool blues and white; slow fans and a turning laser tunnel, the wave drawn on the edge.",
                ("palette", "ice"), ("program", RigProgram.Fan), ("autoProgram", false), ("speed", 0.75f),
                ("lasers", LaserProgram.Tunnel), ("autoLasers", false), ("laserBeams", 6), ("laserStrength", 0.6f),
                ("colour", LightReaction.ColourEveryBar), ("depth", 0.5f), ("flashLength", 0.15f), ("fade", 0.3f),
                ("brightness", 9f), ("beamStrength", 1.2f), ("edgeStyle", EdgeStyle.Waveline)),
            Look(defaults, "Peak hour", "The Grid's colours at full: the programs and lasers change by themselves every 8 bars, the heads chase the beat.",
                ("palette", StagePalettes.Grid), ("autoProgram", true), ("autoLasers", true), ("speed", 1.25f), ("flash", RigFlash.Chase),
                ("laserBeams", 8), ("laserStrength", 0.9f), ("colour", LightReaction.MusicColour), ("depth", 0.85f),
                ("brightness", 12f), ("beamStrength", 1.6f), ("edgeStyle", EdgeStyle.Bars)),
        ];
        Share = new StageShare(
            host,
            link,
            showHere,
            character,
            config.StageFollowsVenue,
            follow =>
            {
                config.StageFollowsVenue = follow;
                config.Save();
            },
            crew =>
            {
                // Kept, so a manager's guest log knows the crew with the relay down.
                if (crew.SequenceEqual(config.CrewCharacterNames, StringComparer.Ordinal))
                    return;
                config.CrewCharacterNames = [.. crew];
                config.Save();
            },
            message => PluginService.Log.Information($"[stage link] {message}"));
        // The sweep sets the level for a while only: never saved, the player's own put back after.
        Performance = new StagePerformance(
            () => Effects,
            chosen => config.StageEffects = (int)chosen,
            () => Rig.Counts() + Light.Counts(),
            () => (Rig.IsUp, Rig.OnStage),
            onStage => onStage ? Rig.HangOnStage() : Rig.HangOverPlayer(),
            config.Save);
        Window = new StageControlWindow(this, uiScale, atVenue);
        Panel = new StagePanel(this, uiScale, atVenue);
        Admin = new StageAdminWindow(this, uiScale);
#if DEBUG
        // The owner's DJ view stays up with the game's UI hidden; a guest's STAGE window hides with the rest (Release).
        KeepWhenUiHidden = true;
        // A test for the owner's machine, never a guest's: it looks at every file Penumbra loads for anyone.
        Songs = new SongProbe(Analyser, () => Listening);
#endif
        PluginService.Framework.Update += OnUpdate;
    }

    /// <summary>The link to the venue's stage hall: the show every deck at the venue plays.</summary>
    public StageShare Share { get; }

    /// <summary>Frame rate, the deck's time a frame part by part, what the stage has standing, and the effects sweep.</summary>
    public StagePerformance Performance { get; }

    /// <summary>
    /// Whether the Stage Control window stays up while the game's UI is hidden (hidden by the player, or in group pose),
    /// so the show can be run with a clear view (the owner: "add a toggle to keep stage control on when UI is off",
    /// 2026-12-10). The rest of the deck still hides with the game's UI; the lights run either way.
    /// </summary>
    public bool KeepWhenUiHidden
    {
        get => keepWhenUiHidden;
        set
        {
            keepWhenUiHidden = value;
            // The game hides every window of a plugin with its UI unless the plugin asks; Plugin.DrawUi then draws
            // only this one while the UI is hidden.
            var ui = PluginService.PluginInterface.UiBuilder;
            ui.DisableUserUiHide = value;
            ui.DisableGposeUiHide = value;
        }
    }

    /// <summary>Whether the game's UI is hidden now: by the player, or in group pose.</summary>
    public static bool GameUiHidden => PluginService.GameGui.GameUiHidden || PluginService.ClientState.IsGPosing;

    public MusicAnalyser Analyser { get; } = new();

    /// <summary>A logging-only test of whether Penumbra shows this deck when a song starts for a character (Debug builds only).</summary>
    public SongProbe? Songs { get; }
    public StageVisualiser Visualiser { get; }
    public StageLight Light { get; }
    public StageRig Rig { get; }

    /// <summary>The venue's dance floor: its tiles' patterns on the beat, and the glow test (/grid debug stage-floor).</summary>
    public DanceFloor Floor { get; }

    /// <summary>The snow over the club, switched in ADMIN: the shared show's, rig or no rig.</summary>
    public Snowfall Snow { get; }
    public StageControlWindow Window { get; }

    /// <summary>The STAGE window: presets for a DJ or a manager, the music settings for everyone.</summary>
    public StagePanel Panel { get; }

    /// <summary>ADMIN (/grid admin): the owner's own moments, the fireworks and the snow.</summary>
    public StageAdminWindow Admin { get; }

    /// <summary>The deck's own preset programs a DJ or a manager picks from: looks, which leave the screens alone.</summary>
    public IReadOnlyList<StagePreset> Presets { get; }

    /// <summary>
    /// The presets saved on this deck (the owner, 2026-12-11: "save it into preset locally"): everything a DJ sets in
    /// STAGE but the moments and the atmosphere (the fog, the mirror ball, sparks held), which stay theirs to play.
    /// </summary>
    public IReadOnlyList<StagePreset> MyPresets
        => config.StagePresets.Select(saved => new StagePreset(saved.Name, saved.Settings, "Saved on this deck.")).ToList();

    public const int MostPresetName = 32, MostMyPresets = 40;

    /// <summary>Saves what the show plays now as a preset of this deck's, under a name (one of the same name is replaced).</summary>
    public string SavePreset(string name)
    {
        name = name.Trim();
        if (name.Length == 0)
            return "Give the preset a name first.";
        if (name.Length > MostPresetName)
            name = name[..MostPresetName];
        var settings = StageShowHost.ForPreset(host.CaptureSettings(hung: true));
        var at = config.StagePresets.FindIndex(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (at < 0 && config.StagePresets.Count >= MostMyPresets)
            return $"This deck keeps {MostMyPresets} presets at most: delete one first.";
        var saved = new SavedStagePreset { Name = name, Settings = settings };
        if (at >= 0)
            config.StagePresets[at] = saved;
        else
            config.StagePresets.Add(saved);
        config.Save();
        playingFor = null;
        return at >= 0 ? $"Saved over {name}." : $"Saved {name}.";
    }

    public string DeletePreset(string name)
    {
        var removed = config.StagePresets.RemoveAll(p => p.Name == name);
        if (removed == 0)
            return "No such preset.";
        config.Save();
        playingFor = null;
        return $"Deleted {name}.";
    }

    /// <summary>Whether the character logged in is the owner, whose the debug window is.</summary>
    public static bool IsOwner()
        => string.Equals(NetworkGuestScanner.LocalIdentity(), Owner, StringComparison.OrdinalIgnoreCase);

    /// <summary>Plays a preset: its settings, and the rig on the stage. A DJ's or a manager's goes to every deck.</summary>
    public string UsePreset(StagePreset preset)
    {
        using (var settings = JsonDocument.Parse(preset.Settings))
            host.ApplySettings(settings.RootElement, arriving: true);
        return Rig.OnStage ? $"Playing {preset.Name}." : Rig.ChooseStage();
    }

    /// <summary>The preset the show is playing now, if it is one exactly (its own settings: what it doesn't hold doesn't count).</summary>
    public StagePreset? PresetPlaying()
    {
        var now = host.CaptureSettings(hung: true);
        if (now == playingFor)
            return playing;
        playingFor = now;
        var show = JsonNode.Parse(now)!.AsObject();
        playing = Presets.Concat(MyPresets).FirstOrDefault(preset => Holds(preset.Settings, show));
        return playing;
    }

    private string? playingFor;
    private StagePreset? playing;

    // Whether the show plays a preset's settings. With the programs changing by themselves every 8 bars, which one is up
    // doesn't count.
    private static bool Holds(string settings, JsonObject show)
    {
        var preset = JsonNode.Parse(settings)!.AsObject();
        var heads = On(preset, "autoProgram");
        var lasers = On(preset, "autoLasers");
        foreach (var (name, value) in preset)
        {
            if ((heads && name == "program") || (lasers && name == "lasers"))
                continue;
            if (!JsonNode.DeepEquals(value, show[name]))
                return false;
        }
        return true;
    }

    private static bool On(JsonObject show, string name)
        => show[name] is JsonValue value && value.TryGetValue<bool>(out var on) && on;

    /// <summary>
    /// A preset made from the rig's defaults with a few settings changed, written as the show writes them (numbers
    /// rounded as it rounds them), so the show playing it reads back as that preset. A setting the show doesn't have is
    /// left out, and logged.
    /// </summary>
    private static StagePreset Look(string defaults, string name, string about, params (string Setting, object Value)[] changes)
    {
        var show = JsonNode.Parse(defaults)!.AsObject();
        foreach (var (setting, value) in changes)
        {
            if (!show.ContainsKey(setting))
            {
                PluginService.Log.Warning($"[stage] The {name} preset sets {setting}, which the show doesn't carry.");
                continue;
            }
            show[setting] = value switch
            {
                Enum choice => JsonValue.Create(choice.ToString()),
                string text => JsonValue.Create(text),
                bool on => JsonValue.Create(on),
                int count => JsonValue.Create(count),
                float number => JsonValue.Create(Math.Round((double)number, 3)),
                _ => show[setting]?.DeepClone(),
            };
        }
        return new StagePreset(name, show.ToJsonString(), about);
    }

    /// <summary>Whether the deck listens to the music by itself while the lights are up (kept for next time).</summary>
    public bool ListenToMusic
    {
        get => config.StageListen;
        set
        {
            config.StageListen = value;
            config.Save();
            triedWhileUp = false;
            if (!value && listeningByItself)
                StopListening();
        }
    }

    /// <summary>How much of the show this deck draws: its own, from the deck's home screen (see <see cref="StageEffects"/>).</summary>
    public StageEffects Effects => StageEffectsRow.Of(config);

    /// <summary>Whether anything follows the music now (the visualiser and its beat clock only run then).</summary>
    public bool LightsUp => Light.IsUp || Rig.IsUp;

    /// <summary>What it listens to, or would on LISTEN.</summary>
    public MusicSource Source { get; private set; } = MusicSource.Game;

    public MusicCapture? Capture { get; private set; }

    public bool Listening => Capture is { Failed: false };

    /// <summary>FIT GAIN TO THIS MUSIC: what it's doing, or did last.</summary>
    public GainFit Fit { get; } = new();

    /// <summary>The gain, in dB: set while a slider moves, kept by <see cref="SaveMusicSettings"/> once it lets go.</summary>
    public float GainDb
    {
        get => Analyser.GainDb;
        set
        {
            Analyser.GainDb = Math.Clamp(value, -GainFit.MostGainDb, GainFit.MostGainDb);
            config.StageGainDb = Analyser.GainDb;
            config.StageGainChosen = true;
        }
    }

    /// <summary>Keeps this deck's music source and gain (once its player has chosen one) for next time.</summary>
    public void SaveMusicSettings()
    {
        config.StageMusicSource = (int)Source;
        if (config.StageGainChosen)
            config.StageGainDb = Analyser.GainDb;
        config.Save();
    }

    /// <summary>Listens to the music playing now and sets the gain that suits it (see <see cref="GainFit"/>).</summary>
    public void StartFit()
    {
        if (Listening)
            Fit.Start();
        else
            Fit.Cancel("Press LISTEN first, with the music playing.");
    }

    /// <summary>
    /// This frame's moment. The visualiser is stepped by the first thing to ask each frame, and only then, so the test
    /// light and the rig flash together and the beat clock runs at the game's own pace.
    /// </summary>
    public StageMoment Now()
    {
        var frame = PluginService.Framework.LastUpdateUTC;
        if (frame == steppedFor)
            return moment;
        var dt = steppedFor == default ? 0f : Math.Clamp((float)(frame - steppedFor).TotalSeconds, 0f, 0.25f);
        steppedFor = frame;

        using var cost = FrameCost.Measure(CostMusic);
        var (colour, brightness) = Visualiser.Next(dt);
        // In half time the count runs at half the tempo, so whatever moves on it moves half as fast.
        var bpm = (Visualiser.Clock.Running && Visualiser.Clock.Bpm > 0f ? Visualiser.Clock.Bpm : RestingBpm) / (Visualiser.HalfTime ? 2f : 1f);
        var beats = moment.Beats + dt * bpm / 60.0;
        if (Visualiser.Beat)
            beats += (Math.Round(beats) - beats) * BeatPull;
        moment = new StageMoment(colour, brightness, Visualiser.Beat, beats);
        return moment;
    }

    /// <summary>Listens to <paramref name="source"/>, until <see cref="StopListening"/>: the lights going down don't stop it.</summary>
    public void Listen(MusicSource source)
    {
        StopListening();
        if (Source != source)
        {
            Source = source;
            SaveMusicSettings();
        }
        Analyser.Clear();
        Visualiser.Reset();
        Capture = new MusicCapture(source, Analyser.Push, message => PluginService.Log.Information($"[stage music] {message}"));
        Capture.Start();
    }

    /// <summary>Picks what to listen to: switched over at once while listening, used on the next LISTEN otherwise.</summary>
    public void SelectSource(MusicSource source)
    {
        if (Capture is not null)
        {
            var byItself = listeningByItself;
            Listen(source);
            listeningByItself = byItself;
        }
        else if (Source != source)
        {
            Source = source;
            SaveMusicSettings();
        }
    }

    public void StopListening()
    {
        Capture?.Dispose();
        Capture = null;
        listeningByItself = false;
        if (Fit.Running)
            Fit.Cancel("Stopped listening before the fit was done.");
    }

    public void Draw()
    {
        // Whatever the windows change in the look shows at once, music or not: with none, the rig plays to a stand-in
        // beat for a few seconds (StageRig.Preview). The moments and the atmosphere show by themselves, so don't count;
        // a spotlight or laser switched on or off does (no preset holds those, so the look leaves them out).
        var before = Panel.IsOpen || Window.IsOpen ? LookNow() : null;
        var lightsBefore = Rig.LightsOff;
        Panel.Draw();
        Window.Draw();
        Admin.Draw();
        if ((before is not null && LookNow() != before) || Rig.LightsOff != lightsBefore)
            Rig.Preview();
    }

    private string LookNow() => StageShowHost.ForPreset(host.CaptureSettings(Rig.OnStage));

    /// <summary>
    /// Listens by itself while the lights are up, so nobody has to press LISTEN (the owner, 2026-12-10: "listen should be
    /// on by default"), and stops what it started when they go down.
    /// </summary>
    private void ListenWhileLightsUp()
    {
        if (!config.StageListen || !LightsUp)
        {
            triedWhileUp = false;
            if (listeningByItself)
                StopListening();
            return;
        }

        if (Capture is not null || triedWhileUp)
            return;
        triedWhileUp = true;
        Listen(Source);
        listeningByItself = true;
    }

    private void OnUpdate(IFramework framework)
    {
        // First, so a sweep's next level reaches the rig this frame.
        try
        {
            Performance.Sample((float)framework.UpdateDelta.TotalSeconds,
                PluginService.Condition[ConditionFlag.BetweenAreas] || PluginService.Condition[ConditionFlag.BetweenAreas51]);
        }
        catch (Exception exception)
        {
            PluginService.Log.Debug(exception, "[stage perf] A step failed.");
        }

        using var cost = FrameCost.Measure(CostControl);
        var effects = Effects;
        Rig.Effects = effects;
        if (effects == StageEffects.Off && Rig.IsUp)
            Rig.TakeDown();

        try
        {
            using (FrameCost.Measure(CostShare))
                Share.Tick();
        }
        catch (Exception exception)
        {
            PluginService.Log.Debug(exception, "[stage link] A step failed.");
        }

        try
        {
            // The music's step first, on its own: whoever asks for Now() first this frame pays for it.
            var moment = LightsUp ? Now() : (StageMoment?)null;
            using (FrameCost.Measure(CostFloor))
                Floor.Update(moment);
        }
        catch (Exception exception)
        {
            PluginService.Log.Debug(exception, "[stage floor] A step failed.");
        }

        try
        {
            Snow.Update();
        }
        catch (Exception exception)
        {
            PluginService.Log.Debug(exception, "[stage snow] A step failed.");
        }

        try
        {
            ListenWhileLightsUp();
        }
        catch (Exception exception)
        {
            PluginService.Log.Debug(exception, "[stage music] Could not start listening.");
        }

        if (Fit.Running)
        {
            Analyser.Read(fitFrame);
            if (Fit.Step(fitFrame.LevelDb, (float)Math.Clamp(framework.UpdateDelta.TotalSeconds, 0.0, 0.25)) is { } gain)
            {
                GainDb = gain;
                SaveMusicSettings();
            }
        }
    }

    public void Dispose()
    {
        PluginService.Framework.Update -= OnUpdate;
        // A sweep cut short puts the player's level back, so a reload mid-sweep never keeps a test level.
        Performance.CancelSweep("the deck unloaded", hangAgain: false);
        Songs?.Dispose();
        Share.Dispose();
        KeepWhenUiHidden = false;
        StopListening();
        Floor.Dispose();
        Snow.Dispose();
        Rig.Dispose();
        Light.Dispose();
    }
}
