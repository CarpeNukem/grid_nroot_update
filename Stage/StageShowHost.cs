using System;
using System.Buffers;
using System.Text;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GridNrootUpdate.Stage;

/// <summary>
/// The Stage Control settings every deck at the venue shares (see <see cref="StageShare"/>), read from the stage and
/// set on it.
///
/// What travels is the look of the show: the programs and how they move, the beams, lasers, haze and stage edge, the
/// palettes and the shape of a flash, what the screens show, the fog and the mirror ball, the snow over the club, and
/// whether the rig stands on the stage; and the moments: sparks held, and a count of each one-off a DJ has fired (CO2, sparks, flames), which a
/// deck plays when it sees the count rise, never in the show it finds on arriving. What stays each deck's own is what
/// depends on the machine or the ears: real lights and shadows (what a PC can draw), the beat timing nudge, the music
/// source and gain, the test light, and keeping the window up.
///
/// Choices travel by their names in the code (the same on every client, whatever its language), numbers as numbers.
/// Whatever arrives is kept to the ranges of Stage Control's own controls, so a show from the relay can do nothing a
/// DJ couldn't set by hand; and the visualiser's own limits (at most three flashes a second) hold whatever it says.
/// </summary>
internal sealed class StageShowHost : IStageShowHost
{
    // Stage Control's own ranges (StageControlWindow), for what arrives.
    private const float LeastSpeed = 0.25f, MostSpeed = 2f;
    private const float LeastBrightness = 0.5f, MostBrightness = 20f;
    private const float LeastCone = 3f, MostCone = 40f;
    private const float MostBeamStrength = 2f;
    private const float MostHaze = 1.5f;
    private const float MostFog = 1.5f, MostMirror = 1.5f, LeastTurn = 4f, MostTurn = 120f;

    /// <summary>
    /// The moments and the atmosphere: the DJ's own, over whichever preset plays, so picking a preset never turns the fog
    /// or the mirror ball off. No preset holds them, and whether the rig is hung.
    /// </summary>
    private static readonly string[] NotInPresets =
    [
        "hung", "fog", "fogStrength", "mirrorBall", "mirrorTurn", "mirrorStrength", "sparksHeld", "fireworkSize", "lightsOff", "snow",
        .. Enum.GetValues<StageShot>().Select(ShotSetting),
    ];

    /// <summary>What the screens show and the dance floor plays: a DJ's own preset holds them (their logo), the deck's looks don't.</summary>
    private static readonly string[] DjsOwn = ["screens", "midShow", "sideShow", "midLogo", "sideLogo", "floor", "wall", "wallOff"];

    private static string ShotSetting(StageShot shot) => shot switch
    {
        StageShot.Co2 => "co2Shots",
        StageShot.Sparks => "sparkShots",
        StageShot.Fireworks => "fireworkShots",
        StageShot.Countdown => "countdownShots",
        _ => "flameShots",
    };

    private static string ColourSetting(ColourGroup group) => group switch
    {
        ColourGroup.Lights => "lightColours",
        ColourGroup.Lasers => "laserColours",
        ColourGroup.Edge => "edgeColours",
        ColourGroup.Screens => "screenColours",
        ColourGroup.Fog => "fogColours",
        ColourGroup.Mirror => "mirrorColours",
        ColourGroup.Pyro => "pyroColours",
        _ => "floorColours",
    };

    /// <summary>A show's settings without the moments and the atmosphere, nor the screens and the floor: one of the deck's looks.</summary>
    public static string LookOnly(string settings)
        => Without(settings, [.. NotInPresets, .. DjsOwn]);

    /// <summary>A show's settings without the moments and the atmosphere: a DJ's own preset, saved on their deck.</summary>
    public static string ForPreset(string settings)
        => Without(settings, NotInPresets);

    private static string Without(string settings, string[] names)
    {
        var show = JsonNode.Parse(settings)!.AsObject();
        foreach (var name in names)
            show.Remove(name);
        return show.ToJsonString();
    }

    private readonly StageControl stage;

    public StageShowHost(StageControl stage)
        => this.stage = stage;

    public bool RigUp => stage.Rig.IsUp;

    public bool RigOnStage => stage.Rig.OnStage;

    public string HangOnStage()
        => stage.Rig.HangOnStage();

    public void TakeDown()
        => stage.Rig.TakeDown();

    public string CaptureSettings(bool hung)
    {
        var rig = stage.Rig;
        var look = stage.Visualiser;
        var buffer = new ArrayBufferWriter<byte>(1024);
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteBoolean("hung", hung);
            json.WriteString("program", rig.Program.ToString());
            json.WriteBoolean("autoProgram", rig.AutoProgram);
            json.WriteBoolean("autoLasers", rig.AutoLasers);
            Number(json, "speed", rig.Speed);
            json.WriteString("flash", rig.Flash.ToString());
            Number(json, "beatDip", rig.BeatDip);
            json.WriteString("beam", rig.Beam.ToString());
            json.WriteBoolean("lensGlow", rig.LensGlow);
            json.WriteBoolean("truss", rig.ShowTruss);
            Number(json, "brightness", rig.Brightness);
            Number(json, "cone", rig.ConeDegrees);
            Number(json, "beamStrength", rig.BeamStrength);
            json.WriteString("lasers", rig.LaserLook.ToString());
            json.WriteNumber("laserBeams", rig.LaserBeams);
            Number(json, "laserStrength", rig.LaserStrength);
            json.WriteString("lightsOff", LightsOffText.Compact(rig.LightsOff));
            json.WriteBoolean("haze", rig.Haze);
            json.WriteBoolean("energy", rig.FollowEnergy);
            json.WriteBoolean("speakers", rig.SpeakerLights);
            json.WriteBoolean("waves", rig.SpeakerWaves);
            Number(json, "hazeStrength", rig.HazeStrength);
            json.WriteBoolean("edge", rig.EdgeSpectrum);
            json.WriteBoolean("edgePeaks", rig.EdgePeaks);
            json.WriteString("edgeStyle", rig.EdgeLook.ToString());
            json.WriteString("colour", look.Reaction.ToString());
            json.WriteString("flashOn", look.FlashOn.ToString());
            json.WriteBoolean("halfTime", look.HalfTime);
            Number(json, "depth", look.Depth);
            Number(json, "flashLength", look.FlashSeconds);
            Number(json, "fade", look.FadeSeconds);
            json.WriteString("palette", look.Scheme.Show);
            foreach (var group in Enum.GetValues<ColourGroup>())
                json.WriteString(ColourSetting(group), look.Scheme.Choice(group));
            json.WriteString("myColours", StagePalettes.ToText(look.Scheme.CustomColours));
            json.WriteBoolean("fog", rig.Fog);
            Number(json, "fogStrength", rig.FogStrength);
            json.WriteBoolean("mirrorBall", rig.MirrorBall);
            Number(json, "mirrorTurn", rig.MirrorTurnSeconds);
            Number(json, "mirrorStrength", rig.MirrorStrength);
            json.WriteBoolean("sparksHeld", rig.SparksHeld);
            Number(json, "fireworkSize", rig.FireworkSize);
            json.WriteString("snow", stage.Snow.Strength.ToString());
            json.WriteBoolean("screens", rig.Screens);
            json.WriteString("midShow", rig.MidShow.ToString());
            json.WriteString("sideShow", rig.SideShow.ToString());
            json.WriteString("midLogo", rig.MidLogo);
            json.WriteString("sideLogo", rig.SideLogo);
            json.WriteBoolean("wall", rig.SpeakerWall);
            // Always written: the relay tells a deck whose "hung" it can trust by it (backend/src/stage/protocol.ts keepHung).
            json.WriteString("wallOff", rig.WallOff);
            json.WriteString("floor", stage.Floor.Pattern.ToString());
            foreach (var shot in Enum.GetValues<StageShot>())
                json.WriteNumber(ShotSetting(shot), rig.ShotCount(shot));
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public bool TakeUrgent()
        => stage.Rig.TakeShotToSend();

    public bool? TakeStageChoice()
        => stage.Rig.TakeStageChoice();

    public bool? ApplySettings(JsonElement settings, bool arriving)
    {
        if (settings.ValueKind != JsonValueKind.Object)
            return null;

        var rig = stage.Rig;
        var look = stage.Visualiser;
        bool? hung = null;
        foreach (var setting in settings.EnumerateObject())
        {
            var value = setting.Value;
            switch (setting.Name)
            {
                case "hung" when Switch(value, out var on): hung = on; break;
                case "program" when Choice<RigProgram>(value, out var program): rig.Program = program; break;
                case "autoProgram" when Switch(value, out var auto): rig.AutoProgram = auto; break;
                case "autoLasers" when Switch(value, out var autoLasers): rig.AutoLasers = autoLasers; break;
                case "speed" when Number(value, LeastSpeed, MostSpeed, out var speed): rig.Speed = speed; break;
                case "flash" when Choice<RigFlash>(value, out var flash): rig.Flash = flash; break;
                case "beatDip" when Number(value, 0f, 1f, out var dip): rig.BeatDip = dip; break;
                case "beam" when Choice<RigBeam>(value, out var beam): rig.Beam = beam; break;
                case "lensGlow" when Switch(value, out var lens): rig.LensGlow = lens; break;
                case "truss" when Switch(value, out var truss): rig.ShowTruss = truss; break;
                case "brightness" when Number(value, LeastBrightness, MostBrightness, out var brightness): rig.Brightness = brightness; break;
                case "cone" when Number(value, LeastCone, MostCone, out var cone): rig.ConeDegrees = cone; break;
                case "beamStrength" when Number(value, 0f, MostBeamStrength, out var strength): rig.BeamStrength = strength; break;
                case "lasers" when Choice<LaserProgram>(value, out var lasers): rig.LaserLook = lasers; break;
                case "lightsOff" when value.ValueKind == JsonValueKind.String: rig.LightsOff = LightsOffText.Expand(value.GetString() ?? string.Empty); break;
                case "laserBeams" when Number(value, 1, StageRig.MostLaserBeams, out var beams): rig.LaserBeams = (int)MathF.Round(beams); break;
                case "laserStrength" when Number(value, 0f, 1f, out var laser): rig.LaserStrength = laser; break;
                case "haze" when Switch(value, out var haze): rig.Haze = haze; break;
                case "energy" when Switch(value, out var energy): rig.FollowEnergy = energy; break;
                case "speakers" when Switch(value, out var speakers): rig.SpeakerLights = speakers; break;
                case "waves" when Switch(value, out var waves): rig.SpeakerWaves = waves; break;
                case "hazeStrength" when Number(value, 0f, MostHaze, out var hazeStrength): rig.HazeStrength = hazeStrength; break;
                case "edge" when Switch(value, out var edge): rig.EdgeSpectrum = edge; break;
                case "edgePeaks" when Switch(value, out var peaks): rig.EdgePeaks = peaks; break;
                case "edgeStyle" when Choice<EdgeStyle>(value, out var style): rig.EdgeLook = style; break;
                case "colour" when Choice<LightReaction>(value, out var colour): look.Reaction = colour; break;
                case "flashOn" when Choice<FlashTrigger>(value, out var trigger): look.FlashOn = trigger; break;
                case "halfTime" when Switch(value, out var half): look.HalfTime = half; break;
                case "depth" when Number(value, 0f, StageVisualiser.MostDepth, out var depth): look.Depth = depth; break;
                case "flashLength" when Number(value, StageVisualiser.LeastFlashSeconds, StageVisualiser.MostFlashSeconds, out var length): look.FlashSeconds = length; break;
                case "fade" when Number(value, 0f, StageVisualiser.MostFadeSeconds, out var fade): look.FadeSeconds = fade; break;
                case "palette" when Text(value, out var palette) && StagePalettes.IsPalette(palette): look.Scheme.Show = palette; break;
                case "myColours" when Text(value, out var mine) && StagePalettes.FromText(mine) is { } colours:
                    for (var i = 0; i < look.Scheme.CustomColours.Length; i++)
                        look.Scheme.CustomColours[i] = colours[Math.Min(i, colours.Length - 1)];
                    break;
                case var name when ColourGroupOf(name) is { } group && Text(value, out var choice): look.Scheme.Choose(group, choice); break;
                case "fog" when Switch(value, out var fog): rig.Fog = fog; break;
                case "fogStrength" when Number(value, 0f, MostFog, out var fogStrength): rig.FogStrength = fogStrength; break;
                case "mirrorBall" when Switch(value, out var ball): rig.MirrorBall = ball; break;
                case "mirrorTurn" when Number(value, LeastTurn, MostTurn, out var turn): rig.MirrorTurnSeconds = turn; break;
                case "mirrorStrength" when Number(value, 0f, MostMirror, out var mirror): rig.MirrorStrength = mirror; break;
                case "sparksHeld" when Switch(value, out var held): rig.SparksHeld = held; break;
                case "fireworkSize" when Number(value, StageRig.LeastFireworkSize, StageRig.MostFireworkSize, out var size): rig.FireworkSize = size; break;
                case "snow" when Choice<SnowStrength>(value, out var snow): stage.Snow.Strength = snow; break;
                case "screens" when Switch(value, out var screens): rig.Screens = screens; break;
                case "wall" when Switch(value, out var wall): rig.SpeakerWall = wall; break;
                case "wallOff" when value.ValueKind == JsonValueKind.String: rig.WallOff = value.GetString() ?? string.Empty; break;
                case "midShow" when Choice<ScreenShow>(value, out var midShow): rig.MidShow = midShow; break;
                case "sideShow" when Choice<ScreenShow>(value, out var sideShow): rig.SideShow = sideShow; break;
                case "midLogo" when Logo(value, out var midLogo): rig.MidLogo = midLogo; break;
                case "sideLogo" when Logo(value, out var sideLogo): rig.SideLogo = sideLogo; break;
                case "floor" when Choice<FloorPattern>(value, out var floor): stage.Floor.Pattern = floor; break;
                case "co2Shots" when Count(value, out var co2): rig.HearShots(StageShot.Co2, co2, play: !arriving); break;
                case "sparkShots" when Count(value, out var sparks): rig.HearShots(StageShot.Sparks, sparks, play: !arriving); break;
                case "flameShots" when Count(value, out var flames): rig.HearShots(StageShot.Flames, flames, play: !arriving); break;
                case "fireworkShots" when Count(value, out var fireworks): rig.HearShots(StageShot.Fireworks, fireworks, play: !arriving); break;
                case "countdownShots" when Count(value, out var countdowns): rig.HearShots(StageShot.Countdown, countdowns, play: !arriving); break;
            }
        }

        return hung;
    }

    /// <summary>Rounded, so a value read back after it arrived is written as it came, and the same show is the same text.</summary>
    private static void Number(Utf8JsonWriter json, string name, float value)
        => json.WriteNumber(name, Math.Round(value, 3));

    private static bool Number(JsonElement value, float least, float most, out float number)
    {
        number = 0f;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var read) || !double.IsFinite(read))
            return false;
        number = (float)Math.Clamp(read, least, most);
        return true;
    }

    /// <summary>One of the screens' logos, by its id.</summary>
    private static bool Logo(JsonElement value, out string logo)
        => Text(value, out logo) && StageRig.IsLogo(logo);

    private static bool Text(JsonElement value, out string text)
    {
        text = value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
        return value.ValueKind == JsonValueKind.String;
    }

    /// <summary>The group a colour setting is for, or null for any other name.</summary>
    private static ColourGroup? ColourGroupOf(string name)
    {
        foreach (var group in Enum.GetValues<ColourGroup>())
        {
            if (ColourSetting(group) == name)
                return group;
        }
        return null;
    }

    private static bool Count(JsonElement value, out int count)
    {
        count = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out count) && count >= 0;
    }

    private static bool Switch(JsonElement value, out bool on)
    {
        on = value.ValueKind == JsonValueKind.True;
        return value.ValueKind is JsonValueKind.True or JsonValueKind.False;
    }

    /// <summary>One of the code's own names for a choice; never a number, which a newer deck's list could mean differently.</summary>
    private static bool Choice<T>(JsonElement value, out T choice)
        where T : struct, Enum
    {
        choice = default;
        var name = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return !string.IsNullOrEmpty(name)
               && char.IsLetter(name[0])
               && Enum.TryParse(name, ignoreCase: false, out choice)
               && Enum.IsDefined(choice);
    }
}
