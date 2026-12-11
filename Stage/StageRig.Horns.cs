using System;
using System.Collections.Generic;
using System.Numerics;

namespace GridNrootUpdate.Stage;

/// <summary>
/// The speaker wall's horns lit as the Grid DJ wall's were (the owner, 2026-12-11, after the neon outlines round the
/// cabinets: "borders for speakers look bad... remove", "but in Grid DJ there was nice lighting on those subwoofers or
/// how they called", drawing curves in a horn from its mouth's corners in to its throat). The VFX project's horn light
/// in every horn of the wall's standing stacks, one effect for each horn shape (hang_points.json's horns): a glowing
/// slot at the throat and its light up the four flare walls, brightest along the corners, fading out at the mouth.
///
/// As the DJ wall's "horn throats": half bright at rest and never under, so the horns are never dark; full on beats 2
/// and 4 of the show's clock while music plays, back to half over <see cref="HornFall"/> s (one flash every two beats).
/// In the highs' colour of the edge palette, as the rings'. With the speaker lights, from the Medium effects level, as
/// the wall's rings.
/// </summary>
internal sealed unsafe partial class StageRig
{
    // Rest: of full, between the flashes and with no music. Fall: seconds back to rest. Band: where the colour is taken
    // along the edge palette (the highs', as the small drivers' rings).
    private const float HornRest = 0.5f, HornFall = 0.4f, HornBand = 0.85f;

    private readonly List<Spawned> hornLights = [];
    private long hornBeat = long.MinValue;
    private float hornAge = float.NaN;
    private DateTime hornsAt;

    /// <summary>The horns' brightness now, 0.5 to 1, for STAGE's scene.</summary>
    public float HornNow { get; private set; } = HornRest;

    /// <summary>The horns' colour: the edge palette's highs.</summary>
    public Vector3 HornColourNow => StagePalettes.Along(visualiser.Scheme.For(ColourGroup.Edge) ?? visualiser.Scheme.ShowColours, HornBand);

    /// <summary>Once a frame, after the rings (whose music it reads): the horns' flash on beats 2 and 4, and each horn's light placed.</summary>
    private void UpdateHorns(bool served)
    {
        var frame = PluginService.Framework.LastUpdateUTC;
        var dt = hornsAt == default ? 0f : Math.Clamp((float)(frame - hornsAt).TotalSeconds, 0f, 0.25f);
        hornsAt = frame;

        // The clock's beats count from 0 at a bar's first, so beats 2 and 4 are the odd counts.
        var hearing = ringFrame.Hearing && ShowTruss && Effects >= StageEffects.Low;
        if (!float.IsNaN(hornAge))
            hornAge += dt;
        var beat = (long)Math.Floor(moment.Beats);
        if (beat != hornBeat)
        {
            if (hornBeat != long.MinValue && hearing && (beat & 1) == 1)
                hornAge = 0f;
            hornBeat = beat;
        }
        if (!float.IsNaN(hornAge) && hornAge >= HornFall)
            hornAge = float.NaN;
        var left = float.IsNaN(hornAge) ? 0f : 1f - hornAge / HornFall;
        HornNow = HornRest + (1f - HornRest) * left * left;

        var horns = new List<(string Effect, Vector3 At, Quaternion Turn)>();
        if (SpeakerLightsShown && served && Effects >= StageEffects.Medium && layout is not null)
        {
            foreach (var stack in layout.Walls)
            {
                if (!WallStands(stack.Id) || !trussBySpot.TryGetValue("truss_" + stack.Id, out var owner))
                    continue;
                foreach (var horn in stack.Horns)
                {
                    if (horn.Effect.Length == 0 || !effectFiles.Has(horn.Effect))
                        continue;
                    var (at, turn) = PointOn(owner, horn.Mouth);
                    horns.Add((horn.Effect, at, turn));
                }
            }
        }

        while (hornLights.Count < horns.Count)
            hornLights.Add(new Spawned());
        for (var i = horns.Count; i < hornLights.Count; i++)
            hornLights[i].Remove();
        if (horns.Count == 0)
            return;
        var tint = new Vector4(Additive(HornColourNow, HornNow), 1f);
        for (var i = 0; i < horns.Count; i++)
        {
            var (effect, at, turn) = horns[i];
            if (hornLights[i].Ensure(effect))
                hornLights[i].Place(at, turn, Vector3.One, tint);
        }
    }

    private void RemoveHorns()
    {
        foreach (var effect in hornLights)
            effect.Remove();
    }
}
