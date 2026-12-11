using System;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using GameTransform = FFXIVClientStructs.FFXIV.Client.Graphics.Transform;
using RenderLight = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Light;
using SceneLight = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Light;
using VfxObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.VfxObject;

namespace GridNrootUpdate.Stage;

/// <summary>
/// A try-out of the game's own scene lights, the kind a housing lamp casts, on the way to DJ lights for the stage (the
/// owner's ask, 2026-12-08). One light, put where the player stands: a spotlight hanging over them and shining straight
/// down, or a light shining all around. Its colour and brightness come from <see cref="StageVisualiser"/> every frame:
/// a slow trip through the Grid's colours, or the music. It is this deck's alone, so only this player sees it.
///
/// A light only shows where it lands; the light in the air is always an effect. A housing Indirect Lighting plays one
/// beside its light (the owner: "indirect lighting had like vfx alongside"), and this plays the same one, the game's
/// own file, its head at the light and turned to run straight down, tinted to the light's colour and brightness every
/// frame.
///
/// It comes down on a loading screen, on leaving the zone, on <see cref="Remove"/> and on Dispose: the game never
/// clears plugin-made objects itself. Made the way the Stagehand plugin makes its lights: Scene.Light.Create, the
/// render light's transform pointed at the object's own, no reach limit, and the materials updated every frame.
///
/// Framework thread only (commands, the window and IFramework.Update).
/// </summary>
internal sealed unsafe class StageLight : IDisposable
{
    // Where it hangs over the floor the player stood on, in yalms: a spot from a rig over the stage, an all-round light
    // just over a standing player's head.
    private const float SpotHeight = 4f, PointHeight = 2.6f;

    private const float ConeFalloffDegrees = 12f, Reach = 12f;

    // The effect a housing Indirect Lighting plays beside its light. Read from the file itself: its lamp head is at
    // EffectHead, and its emitters are turned 0.8588 rad about X, so the glow and smoke run 49° up and forward, the way
    // the furnishing's light shines (and the way its culling box sits). Merely turning it over left it slanting 49°
    // down to one side (the owner: "looks somewhat 45 degrees top/side, not down"); turned by π - 0.8588 instead it
    // runs straight down, and it is moved so its head sits at the light.
    private const string GlowEffect = "bgcommon/hou/common/vfx_hou_ind1/eff/igene_0453_y.avfx";
    private const float EffectTiltRadians = 0.8588f;
    private static readonly Vector3 EffectHead = new(0f, 0.659f, 0.081f);
    private static readonly Quaternion EffectShiningDown = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI - EffectTiltRadians);

    // A spot shines along its own +Z: turned a quarter about X, +Z points straight down.
    private static readonly Quaternion ShiningDown = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f);

    private readonly StageVisualiser visualiser;
    private readonly Func<StageMoment> now;
    private SceneLight* light;
    private VfxObject* effect;
    private bool showEffect = true;
    private LightShape shape = LightShape.SpotLight;
    private bool shadows = true;
    private Vector3 floor;
    private uint territory;
    private Vector3 shownColour;
    private float shownBrightness;

    /// <param name="visualiser">Described in the status line.</param>
    /// <param name="now">This frame's colour and brightness, from <see cref="StageControl.Now"/>.</param>
    public StageLight(StageVisualiser visualiser, Func<StageMoment> now)
    {
        this.visualiser = visualiser;
        this.now = now;
        PluginService.Framework.Update += OnUpdate;
    }

    public bool IsUp => light is not null;

    public bool IsSpot => shape == LightShape.SpotLight;

    /// <summary>Its brightness at full, before the music takes any away (a housing Indirect Lighting is 3).</summary>
    public float Brightness { get; set; } = 4f;

    /// <summary>The spot's cone of full brightness, in degrees (Indirect Lighting: 35 to 45).</summary>
    public float ConeDegrees { get; set; } = 40f;

    public bool Shadows
    {
        get => shadows;
        set
        {
            shadows = value;
            if (light is null)
                return;
            light->RenderLight->LightFlags = Flags();
            light->UpdateMaterials();
        }
    }

    /// <summary>Whether Indirect Lighting's effect plays beside the light.</summary>
    public bool ShowEffect
    {
        get => showEffect;
        set
        {
            showEffect = value;
            if (!value)
                RemoveEffect();
            else if (light is not null)
                MakeEffect();
        }
    }

    public bool EffectUp => effect is not null;

    /// <summary>What it shows this frame, for the window.</summary>
    public Vector3 ShownColour => shownColour;
    public float ShownBrightness => shownBrightness;

    /// <summary>
    /// "" or "spot": a spotlight over where the player stands (moved there when one is up); "point": a light shining all
    /// around instead; "shadows": shadows on or off; "off": taken down; "status": what is up.
    /// </summary>
    /// <returns>What happened, for the chat.</returns>
    public string Command(string argument)
    {
        switch (argument)
        {
            case "":
            case "spot":
                return Place(spot: true);
            case "point":
                return Place(spot: false);
            case "shadows":
                Shadows = !Shadows;
                return $"shadows {(Shadows ? "on" : "off")}.";
            case "off":
                var was = light is not null;
                Remove();
                return was ? "taken down." : "none was up.";
            case "status":
                return Status();
            default:
                return "use /grid debug stage-light [spot | point | shadows | off | status], or /grid debug stage for the window.";
        }
    }

    /// <summary>Hangs a spotlight (or an all-round light) over where the player stands, or moves it there.</summary>
    public string Place(bool spot)
    {
        var player = PluginService.Objects.LocalPlayer;
        if (player is null)
            return "no character to hang it over.";

        var wanted = spot ? LightShape.SpotLight : LightShape.PointLight;
        if (light is not null && shape != wanted)
            Remove();
        shape = wanted;
        floor = player.Position;
        territory = PluginService.ClientState.TerritoryType;

        if (light is null)
        {
            light = SceneLight.Create(shape, "GridNrootUpdate.StageLight", null);
            if (light is null)
                return "the game made no light.";
            Setup();
            PluginService.Log.Information($"[stage light] {Describe()} made at {floor}");
        }

        Pose();
        if (showEffect)
            MakeEffect();
        return Status();
    }

    private void MakeEffect()
    {
        if (effect is null)
        {
            effect = VfxObject.Create(GlowEffect, "GridNrootUpdate.StageLightEffect");
            if (effect is null)
            {
                PluginService.Log.Warning($"[stage light] The game made no effect from {GlowEffect}");
                return;
            }
            // Stagehand clears this flag, which sometimes keeps an effect from showing.
            effect->SomeFlags &= 0xF7;
            PluginService.Log.Information($"[stage light] Effect {GlowEffect} made");
        }

        Vector3 at = light->Position;
        effect->Position = at - Vector3.Transform(EffectHead, EffectShiningDown);
        effect->Rotation = EffectShiningDown;
        effect->Scale = Vector3.One;
        effect->NotifyTransformChanged();
        effect->Update(0f);
    }

    private void RemoveEffect()
    {
        if (effect is null)
            return;
        var made = effect;
        effect = null;
        made->CleanupRender();
        made->Dtor(1);
    }

    public string Status()
        => light is null
            ? "none up. /grid debug stage-light puts one over you."
            : $"a {Describe()} {(IsSpot ? SpotHeight : PointHeight)} yalms over {floor:0.00}, shadows {(shadows ? "on" : "off")}, " +
              $"brightness {Brightness:0.0}, reach {Reach} yalms{(IsSpot ? $", cone {ConeDegrees:0}°" : "")}, {visualiser.Describe()}" +
              (showEffect ? effect is not null ? ", with Indirect Lighting's effect." : ", no effect (the game made none)." : ".");

    private void Setup()
    {
        var render = light->RenderLight;
        render->Transform = (GameTransform*)&light->Position;
        render->LightShape = shape;
        render->LightFlags = Flags();
        render->MaxRange = RenderLight.UnlimitedMaxRange;
        render->FalloffType = LightFalloffType.Quadratic;
        render->FalloffFactor = 1f;
        render->SpotLightAngleDegrees = ConeDegrees;
        render->AngularFalloffDegrees = ConeFalloffDegrees;
        render->Range = Reach;
        render->FlatLightSkewAngleDegrees = default;
        render->CharacterShadowRange = 50f;
        render->ShadowPlaneNear = 0.5f;
        render->ShadowPlaneFar = 17f;
        render->Color = Vector3.One;
        render->Intensity = Brightness;
    }

    private void Pose()
    {
        light->Position = floor + new Vector3(0f, IsSpot ? SpotHeight : PointHeight, 0f);
        light->Rotation = ShiningDown;
        light->Scale = Vector3.One;
        light->NotifyTransformChanged();
        light->UpdateTransforms(false);
        light->UpdateMaterials();
    }

    private LightFlags Flags()
        => LightFlags.SpecularHighlights |
           (shadows ? LightFlags.DynamicShadows | LightFlags.CharacterShadows | LightFlags.ObjectShadows : 0);

    private static readonly int CostLight = FrameCost.Slot("Stage: test light");

    /// <summary>What the test light has in the scene, for Stage Control's PERFORMANCE section.</summary>
    public RigCounts Counts()
        => light is null
            ? new RigCounts(0, 0, effect is null ? 0 : 1, 0)
            : new RigCounts(1, (light->RenderLight->LightFlags & LightFlags.DynamicShadows) != 0 ? 1 : 0, effect is null ? 0 : 1, 0);

    private void OnUpdate(IFramework _)
    {
        if (light is null)
            return;

        using var cost = FrameCost.Measure(CostLight);
        try
        {
            // A loading screen: down now, while the scene still holds it.
            if (PluginService.Condition[ConditionFlag.BetweenAreas] || PluginService.Condition[ConditionFlag.BetweenAreas51] ||
                PluginService.ClientState.TerritoryType != territory)
            {
                Remove();
                return;
            }

            var moment = now();
            (shownColour, shownBrightness) = (moment.Colour, moment.Brightness);
            var render = light->RenderLight;
            render->Color = shownColour;
            render->Intensity = Brightness * shownBrightness;
            render->SpotLightAngleDegrees = ConeDegrees;
            light->UpdateMaterials();
            if (effect is not null)
                effect->Color = new Vector4(shownColour * shownBrightness, 1f);
        }
        catch (Exception ex)
        {
            PluginService.Log.Warning(ex, "[stage light] Update failed; taking it down.");
            Remove();
        }
    }

    private string Describe() => IsSpot ? "spotlight" : "all-round light";

    public void Remove()
    {
        RemoveEffect();
        if (light is null)
            return;
        var made = light;
        light = null;
        made->CleanupRender();
        made->Dtor(1);
        PluginService.Log.Information("[stage light] Taken down");
    }

    public void Dispose()
    {
        PluginService.Framework.Update -= OnUpdate;
        Remove();
    }
}
