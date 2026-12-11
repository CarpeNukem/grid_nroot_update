using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GridNrootUpdate.Stage;

/// <summary>
/// STAGE's SCENE tab (the owner, 2026-12-11: "make a visual of a scene with all controls you can put on, including
/// TVs, lasers, spotlight, whatever... so it will look like interactive scene control"): the stage drawn as the floor
/// sees it (<see cref="StageScene"/>), lit as the show lights it now. Click a part to switch it on or off (or fire it);
/// right-click it for its settings. Everything it sets goes to every deck at the venue, as the other tabs' do.
/// </summary>
internal sealed partial class StagePanel
{
    private List<SceneHit> sceneHits = [];
    private SceneTile[] sceneTiles = [];
    private string sceneMenu = string.Empty;

    // This player's view of it: from above (the owner, 2026-12-11: "maybe stage control can be from the top
    // projection"), or as the floor sees it.
    private bool sceneTop = true;

    private void DrawScene(float scale)
    {
        var rig = stage.Rig;
        if (ImGui.RadioButton("From above###sceneTop", sceneTop))
            sceneTop = true;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A plan of the stage, north up as on the map: the floor on the left, the stage on the right.");
        ImGui.SameLine();
        if (ImGui.RadioButton("From the floor###sceneFront", !sceneTop))
            sceneTop = false;
        ImGui.SameLine();
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Click a part to switch it on or off; right-click it for its settings.");

        // The picture: as wide as the window, as tall as fits, leaving room for the line under it.
        var aspect = sceneTop ? StageScene.TopAspect : StageScene.Aspect;
        var room = ImGui.GetContentRegionAvail();
        var reserve = ImGui.GetFrameHeightWithSpacing() * 2.2f;
        var width = room.X;
        var height = width / aspect;
        var most = MathF.Max(120f * scale, room.Y - reserve);
        if (height > most)
        {
            height = most;
            width = height * aspect;
        }
        var size = new Vector2(MathF.Floor(width), MathF.Floor(height));
        var start = ImGui.GetCursorScreenPos();
        var origin = start + new Vector2(MathF.Floor((room.X - size.X) / 2f), 0f);
        ImGui.SetCursorScreenPos(origin);
        ImGui.InvisibleButton("##stage_scene", size);
        var hovering = ImGui.IsItemHovered();
        var leftClick = ImGui.IsItemClicked(ImGuiMouseButton.Left);
        var rightClick = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        var mouse = ImGui.GetMousePos() - origin;
        var hovered = hovering ? StageScene.At(sceneHits, mouse) : null;

        var (shapes, hits) = StageScene.Draw(Look(hovered), size);
        sceneHits = hits;
        hovered = hovering ? StageScene.At(hits, mouse) : null;
        Paint(shapes, origin, size, scale);

        if (hovered is { } part)
        {
            ImGui.SetTooltip(Tooltip(part));
            if (leftClick)
                Click(part);
        }
        if (rightClick)
        {
            sceneMenu = hovered ?? string.Empty;
            ImGui.OpenPopup("##scene_part");
        }
        if (ImGui.BeginPopup("##scene_part"))
        {
            PartMenu(sceneMenu, scale);
            ImGui.EndPopup();
        }

        // Under it: everything on or off at once, and what the last shot said.
        if (ImGui.SmallButton("All lights on###sceneAllOn"))
            SwitchAll(rig, true);
        ImGui.SameLine();
        if (ImGui.SmallButton("All lights off###sceneAllOff"))
            SwitchAll(rig, false);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Every spotlight, laser and screen. A spotlight switched off rests looking down, dark; a screen switched off is taken off the stage.\nPresets leave these as they are.");
        if (said.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, said);
        }
    }

    /// <summary>
    /// The dance floor's tiles as they are now: the deck's picture while it's on the floor, the venue's dark otherwise
    /// (its own film's lights can't be read back); and a line saying which, or why a pattern isn't playing.
    /// </summary>
    private SceneTile[] SceneTiles(out string note)
    {
        var floor = stage.Floor;
        var map = floor.Map;
        if (map is null)
        {
            note = "Dance floor: the deck's map of its tiles didn't load";
            return [];
        }
        if (sceneTiles.Length != map.Tiles.Length)
            sceneTiles = new SceneTile[map.Tiles.Length];

        var showing = floor.Showing;
        var picture = floor.Picture;
        // A dark tile still shows where it is.
        var least = new Vector3(0.07f, 0.085f, 0.1f);
        var resting = showing ? least : new Vector3(0.09f, 0.12f, 0.12f);
        for (var i = 0; i < map.Tiles.Length; i++)
        {
            var tile = map.Tiles[i];
            var colour = resting;
            if (showing && tile.Column < picture.Count)
            {
                // The film takes a light's square root: squared back, and kept to what a screen shows.
                var shown = picture[tile.Column];
                colour = Vector3.Max(least, Vector3.Min(Vector3.One, shown * shown));
            }
            sceneTiles[i] = new SceneTile(tile.X, tile.Z, colour);
        }

        var pattern = floor.Pattern;
        note = pattern == FloorPattern.Venue
            ? "Dance floor: the venue's own lights"
            : floor.TilesTrouble is { } trouble
                ? $"Dance floor: {trouble}"
                : showing
                    ? $"Dance floor: {FloorTiles.Name(pattern)}"
                    : $"Dance floor: {FloorTiles.Name(pattern)}, once the lights are up";
        return sceneTiles;
    }

    private SceneLook Look(string? hovered)
    {
        var rig = stage.Rig;
        stage.Analyser.Read(frame);
        return new SceneLook
        {
            IsOn = rig.IsOn,
            Screens = rig.Screens,
            MidShow = rig.MidShow.ToString(),
            SideShow = rig.SideShow.ToString(),
            MidLogo = StageRig.LogoName(rig.MidLogo),
            SideLogo = StageRig.LogoName(rig.SideLogo),
            Edge = rig.EdgeSpectrum,
            Fog = rig.Fog,
            Haze = rig.Haze,
            Ball = rig.MirrorBall,
            Truss = rig.ShowTruss,
            Top = sceneTop,
            SpeakerLights = rig.SpeakerLights,
            SpeakerWaves = rig.SpeakerWaves,
            Wall = rig.SpeakerWall,
            WallStacks = rig.WallLayout,
            HornLevel = rig.HornNow,
            HornColour = rig.HornColourNow,
            SpeakerColour = rig.SpeakerColourNow,
            Waves = rig.SceneWaves,
            Tiles = SceneTiles(out var floorNote),
            FloorNote = floorNote,
            Moments = rig.HasMoments,
            SparksHeld = rig.SparksHeld,
            ShowColour = rig.LightColourNow,
            LaserColour = rig.LaserColourNow,
            ConeDegrees = rig.ConeDegrees,
            Heads = rig.SceneHeads(),
            LaserEnds = rig.SceneLaserEnds(),
            Bands = frame.Bands,
            Resting = stage.Visualiser.Resting || !frame.Hearing,
            Hovered = hovered,
            Seconds = (float)ImGui.GetTime(),
        };
    }

    private static void Paint(List<SceneShape> shapes, Vector2 origin, Vector2 size, float scale)
    {
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(origin, origin + size, true);
        foreach (var shape in shapes)
        {
            var colour = ImGui.GetColorU32(shape.Colour);
            switch (shape.Kind)
            {
                case ShapeKind.Fill:
                    var points = shape.Points.Select(p => origin + p).ToArray();
                    draw.AddConvexPolyFilled(ref points[0], points.Length, colour);
                    break;
                case ShapeKind.Line:
                    draw.AddLine(origin + shape.Points[0], origin + shape.Points[1], colour, shape.Size * MathF.Max(1f, scale * 0.9f));
                    break;
                case ShapeKind.Circle:
                    draw.AddCircleFilled(origin + shape.Points[0], shape.Size, colour);
                    break;
                case ShapeKind.Frame:
                    draw.AddRect(origin + shape.Points[0], origin + shape.Points[1], colour, 3f * scale, ImDrawFlags.None, shape.Size * scale);
                    break;
                case ShapeKind.Text:
                    var text = shape.Text ?? string.Empty;
                    draw.AddText(origin + shape.Points[0] - ImGui.CalcTextSize(text) / 2f, colour, text);
                    break;
            }
        }
        draw.AddRect(origin, origin + size, ImGui.GetColorU32(CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Cyan, 0.35f)), 0f, ImDrawFlags.None, 1f);
        draw.PopClipRect();
    }

    private static void SwitchAll(StageRig rig, bool on)
    {
        foreach (var (id, _) in StageRig.Spotlights.Concat(StageRig.LaserUnits).Concat(StageRig.ScreenUnits))
            rig.SwitchOn(id, on);
        if (on)
            rig.Screens = true;
    }

    /// <summary>A part's name as the window calls it.</summary>
    private static string PartName(string part)
    {
        if (StageRig.Spotlights.FirstOrDefault(s => s.Id == part).Name is { } head)
            return $"Spotlight: {head}";
        if (StageRig.LaserUnits.FirstOrDefault(l => l.Id == part).Name is { } laser)
            return $"Laser: {laser}";
        if (StageRig.ScreenUnits.FirstOrDefault(s => s.Id == part).Name is { } screen)
            return screen;
        if (StageRig.WallNames.FirstOrDefault(s => s.Id == part).Name is { } stack)
            return $"Speaker wall: {stack}";
        return part switch
        {
            "edge" => "Stage edge visualiser",
            "speakers" => "Speakers",
            "floor" => "Dance floor",
            "fog" => "Floor haze",
            "haze" => "Hazer",
            "ball" => "Mirror ball",
            _ when Shot(part) is { } shot => StageRig.ShotName(shot),
            _ => "The stage",
        };
    }

    private static StageShot? Shot(string part)
        => part.StartsWith("shot:", StringComparison.Ordinal) && Enum.TryParse<StageShot>(part[5..], out var shot) && !StageRig.IsAdminShot(shot) ? shot : null;

    private bool IsSwitch(string part)
        => StageRig.Spotlights.Any(s => s.Id == part) || StageRig.LaserUnits.Any(l => l.Id == part) || StageRig.ScreenUnits.Any(s => s.Id == part)
            || TrussLayout.IsWall(part);

    private string Tooltip(string part)
    {
        var rig = stage.Rig;
        var name = PartName(part);
        if (TrussLayout.IsWall(part))
        {
            var stands = rig.IsOn(part);
            return $"{name}: {(stands ? "up" : "off")}\nClick: switch {(stands ? "off" : "on")}. Right-click: the wall and the speakers.\nThe back screen is down while the wall stands.";
        }
        if (IsSwitch(part))
        {
            var screen = part.StartsWith("screen_", StringComparison.Ordinal);
            var on = rig.IsOn(part) && (!screen || rig.Screens);
            // A screen says what it shows: its logo, or its visualiser.
            var shows = string.Empty;
            if (screen && on)
            {
                var middle = part == "screen_back";
                var show = middle ? rig.MidShow : rig.SideShow;
                shows = show == ScreenShow.Logo ? $", {StageRig.LogoName(middle ? rig.MidLogo : rig.SideLogo)}" : $", {StageRig.ShowName(show)}";
            }
            return $"{name}: {(on ? "on" : "off")}{shows}\nClick: switch {(on ? "off" : "on")}. Right-click: its settings.";
        }
        if (Shot(part) is { } shot)
        {
            var wait = rig.CooldownLeft(shot);
            var held = shot == StageShot.Sparks && rig.SparksHeld ? " (held)" : string.Empty;
            return wait > 0f
                ? $"{name}{held}: ready in {MathF.Ceiling(wait):0} s\nRight-click: its settings."
                : $"{name}{held}\nClick: fire it at every deck. Right-click: its settings.";
        }
        return part switch
        {
            "edge" => $"{name}: {(rig.EdgeSpectrum ? StageRig.EdgeName(rig.EdgeLook) : "off")}\nClick: switch {(rig.EdgeSpectrum ? "off" : "on")}. Right-click: its style.",
            "speakers" => $"{name}: lights {(rig.SpeakerLights ? "on" : "off")}, sound waves {(rig.SpeakerWaves ? "on" : "off")}, speaker wall {(rig.SpeakerWall ? "up" : "off")}\nClick: switch the lights and waves {(rig.SpeakerLights || rig.SpeakerWaves ? "off" : "on")}. Right-click: each, and the speaker wall.",
            "floor" => $"{name}: {FloorTiles.Name(stage.Floor.Pattern)}\nClick or right-click: pick its pattern.",
            "fog" => $"{name}: {(rig.Fog ? "on" : "off")}\nClick: switch {(rig.Fog ? "off" : "on")}. Right-click: its strength.",
            "haze" => $"{name}: {(rig.Haze ? "on" : "off")}\nClick: switch {(rig.Haze ? "off" : "on")}. The haze shows the beams in the air.",
            "ball" => $"{name}: {(rig.MirrorBall ? "turning" : "off")}\nClick: switch {(rig.MirrorBall ? "off" : "on")}. Right-click: its speed and brightness.",
            _ => name,
        };
    }

    private void Click(string part)
    {
        var rig = stage.Rig;
        if (IsSwitch(part))
        {
            if (part.StartsWith("screen_", StringComparison.Ordinal) && !rig.Screens)
            {
                // All the screens were off: this one comes on by itself.
                rig.Screens = true;
                foreach (var (id, _) in StageRig.ScreenUnits)
                    rig.SwitchOn(id, id == part);
            }
            else
            {
                rig.SwitchOn(part, !rig.IsOn(part));
            }
            return;
        }
        if (Shot(part) is { } shot)
        {
            if (rig.CooldownLeft(shot) <= 0f)
                said = rig.Fire(shot);
            return;
        }
        switch (part)
        {
            case "edge":
                rig.EdgeSpectrum = !rig.EdgeSpectrum;
                break;
            case "speakers":
                var on = !(rig.SpeakerLights || rig.SpeakerWaves);
                rig.SpeakerLights = rig.SpeakerWaves = on;
                break;
            case "fog":
                rig.Fog = !rig.Fog;
                break;
            case "haze":
                rig.Haze = !rig.Haze;
                break;
            case "ball":
                rig.MirrorBall = !rig.MirrorBall;
                break;
            case "floor":
                sceneMenu = part;
                ImGui.OpenPopup("##scene_part");
                break;
        }
    }

    /// <summary>A part's settings, in the popup its right-click opens.</summary>
    private void PartMenu(string part, float scale)
    {
        var rig = stage.Rig;
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, PartName(part).ToUpperInvariant());
        ImGui.Separator();

        if (StageRig.Spotlights.Any(s => s.Id == part))
        {
            UnitSwitch(rig, part, "This spotlight");
            ImGui.SetNextItemWidth(200 * scale);
            if (ImGui.BeginCombo("Program###sceneHeads", StageRig.ProgramName(rig.Program)))
            {
                foreach (var program in Enum.GetValues<RigProgram>())
                {
                    if (ImGui.Selectable(StageRig.ProgramName(program), rig.Program == program))
                        rig.Program = program;
                }
                ImGui.EndCombo();
            }
            var auto = rig.AutoProgram;
            if (ImGui.Checkbox("Change program every 8 bars###sceneAutoHeads", ref auto))
                rig.AutoProgram = auto;
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "The program is every spotlight's.");
            GroupButtons(rig, "spotlights", StageRig.Spotlights);
        }
        else if (StageRig.LaserUnits.Any(l => l.Id == part))
        {
            UnitSwitch(rig, part, "This laser");
            ImGui.SetNextItemWidth(200 * scale);
            if (ImGui.BeginCombo("Program###sceneLasers", LaserName(rig.LaserLook)))
            {
                foreach (var program in Enum.GetValues<LaserProgram>())
                {
                    if (ImGui.Selectable(LaserName(program), rig.LaserLook == program))
                        rig.LaserLook = program;
                }
                ImGui.EndCombo();
            }
            var beams = rig.LaserBeams;
            ImGui.SetNextItemWidth(200 * scale);
            if (ImGui.SliderInt("Beams###sceneBeams", ref beams, 1, StageRig.MostLaserBeams))
                rig.LaserBeams = beams;
            var autoLasers = rig.AutoLasers;
            if (ImGui.Checkbox("Change with the spotlights###sceneAutoLasers", ref autoLasers))
                rig.AutoLasers = autoLasers;
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Every laser's. With no music they go out.");
            GroupButtons(rig, "lasers", StageRig.LaserUnits);
        }
        else if (StageRig.ScreenUnits.Any(s => s.Id == part))
        {
            UnitSwitch(rig, part, "This screen");
            var all = rig.Screens;
            if (ImGui.Checkbox("All screens###sceneScreens", ref all))
                rig.Screens = all;
            if (part == "screen_back")
            {
                var show = rig.MidShow;
                var logo = rig.MidLogo;
                if (ScreenPicker("Middle", ref show, ref logo, scale))
                {
                    rig.MidShow = show;
                    rig.MidLogo = logo;
                }
            }
            else
            {
                var show = rig.SideShow;
                var logo = rig.SideLogo;
                if (ScreenPicker("Sides", ref show, ref logo, scale))
                {
                    rig.SideShow = show;
                    rig.SideLogo = logo;
                }
                ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Both side screens show the same.");
            }
        }
        else if (part == "speakers" || TrussLayout.IsWall(part))
        {
            if (TrussLayout.IsWall(part))
                UnitSwitch(rig, part, "This stack");
            var wall = rig.SpeakerWall;
            if (ImGui.Checkbox("Speaker wall###sceneSpeakerWall", ref wall))
                rig.SpeakerWall = wall;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Five stacks of speakers behind the DJ, lit by the spotlights. The back screen comes down while it stands.");
            if (rig.SpeakerWall)
            {
                foreach (var (id, name) in StageRig.WallNames)
                {
                    var stands = rig.IsOn(id);
                    if (ImGui.Checkbox($"{name}###sceneWall{id}", ref stands))
                        rig.SwitchOn(id, stands);
                }
            }
            var lights = rig.SpeakerLights;
            if (ImGui.Checkbox("Lights###sceneSpeakerLights", ref lights))
                rig.SpeakerLights = lights;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Rings round the subs' woofers that swell with the bass, and a meter on each hanging speaker.");
            var waves = rig.SpeakerWaves;
            if (ImGui.Checkbox("Sound waves###sceneSpeakerWaves", ref waves))
                rig.SpeakerWaves = waves;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("On every beat a ring of light leaves each speaker towards the floor (Medium effects and up).");
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "In the stage edge's colours.");
        }
        else if (part == "edge")
        {
            var edge = rig.EdgeSpectrum;
            if (ImGui.Checkbox("On###sceneEdge", ref edge))
                rig.EdgeSpectrum = edge;
            ImGui.SetNextItemWidth(160 * scale);
            if (ImGui.BeginCombo("Style###sceneEdgeStyle", StageRig.EdgeName(rig.EdgeLook)))
            {
                foreach (var style in Enum.GetValues<EdgeStyle>())
                {
                    if (ImGui.Selectable(StageRig.EdgeName(style), rig.EdgeLook == style))
                        rig.EdgeLook = style;
                }
                ImGui.EndCombo();
            }
            var peaks = rig.EdgePeaks;
            if (ImGui.Checkbox("Peaks###sceneEdgePeaks", ref peaks))
                rig.EdgePeaks = peaks;
        }
        else if (part == "floor")
        {
            var floor = stage.Floor;
            foreach (var pattern in Enum.GetValues<FloorPattern>())
            {
                if (ImGui.Selectable(FloorTiles.Name(pattern), floor.Pattern == pattern))
                    floor.Pattern = pattern;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(FloorTiles.About(pattern));
            }
        }
        else if (part == "fog")
        {
            var fog = rig.Fog;
            if (ImGui.Checkbox("On###sceneFog", ref fog))
                rig.Fog = fog;
            var strength = rig.FogStrength;
            ImGui.SetNextItemWidth(160 * scale);
            if (ImGui.SliderFloat("Strength###sceneFogStrength", ref strength, 0f, 1.5f, "%.2f"))
                rig.FogStrength = strength;
        }
        else if (part == "haze")
        {
            var haze = rig.Haze;
            if (ImGui.Checkbox("On###sceneHaze", ref haze))
                rig.Haze = haze;
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "A thin haze in the air, so the beams show.");
        }
        else if (part == "ball")
        {
            var ball = rig.MirrorBall;
            if (ImGui.Checkbox("Turning###sceneBall", ref ball))
                rig.MirrorBall = ball;
            var turn = rig.MirrorTurnSeconds;
            ImGui.SetNextItemWidth(160 * scale);
            if (ImGui.SliderFloat("Seconds a turn###sceneTurn", ref turn, 4f, 120f, "%.0f"))
                rig.MirrorTurnSeconds = turn;
            var mirror = rig.MirrorStrength;
            ImGui.SetNextItemWidth(160 * scale);
            if (ImGui.SliderFloat("Spots' brightness###sceneMirror", ref mirror, 0f, 1.5f, "%.2f"))
                rig.MirrorStrength = mirror;
        }
        else if (Shot(part) is { } shot)
        {
            var wait = rig.CooldownLeft(shot);
            var name = StageRig.ShotName(shot).ToUpperInvariant();
            ImGui.BeginDisabled(wait > 0f);
            if (ImGui.Button(wait > 0f ? $"{name} ({MathF.Ceiling(wait):0})###sceneShot" : $"FIRE {name}###sceneShot"))
                said = rig.Fire(shot);
            ImGui.EndDisabled();
            if (shot == StageShot.Sparks)
            {
                var held = rig.SparksHeld;
                if (ImGui.Checkbox("Hold the sparks###sceneHeld", ref held))
                    rig.SparksHeld = held;
                ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "The fountains throw until you let go: a build-up.");
            }
        }
        else
        {
            // The stage itself: what isn't one part.
            var truss = rig.ShowTruss;
            if (ImGui.Checkbox("Truss###sceneTruss", ref truss))
                rig.ShowTruss = truss;
            var glow = rig.LensGlow;
            if (ImGui.Checkbox("Lens glow###sceneGlow", ref glow))
                rig.LensGlow = glow;
            var half = stage.Visualiser.HalfTime;
            if (ImGui.Checkbox("Half time###sceneHalf", ref half))
                stage.Visualiser.HalfTime = half;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Everything on the beat goes half as fast.");
            var energy = rig.FollowEnergy;
            if (ImGui.Checkbox("Follow the music's energy###sceneEnergy", ref energy))
                rig.FollowEnergy = energy;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(EnergyHint);
            if (ImGui.Button("All lights on###sceneMenuOn"))
                SwitchAll(rig, true);
            ImGui.SameLine();
            if (ImGui.Button("All lights off###sceneMenuOff"))
                SwitchAll(rig, false);
        }
    }

    private static void UnitSwitch(StageRig rig, string id, string label)
    {
        var on = rig.IsOn(id);
        if (ImGui.Checkbox($"{label} on###sceneUnit", ref on))
            rig.SwitchOn(id, on);
    }

    private static void GroupButtons(StageRig rig, string group, (string Id, string Name)[] units)
    {
        if (ImGui.SmallButton($"All {group} on###sceneGroupOn"))
            foreach (var unit in units)
                rig.SwitchOn(unit.Id, true);
        ImGui.SameLine();
        if (ImGui.SmallButton($"All {group} off###sceneGroupOff"))
            foreach (var unit in units)
                rig.SwitchOn(unit.Id, false);
    }
}
