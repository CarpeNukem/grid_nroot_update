using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GridNrootUpdate.WorldProps;

namespace GridNrootUpdate.Stage;

/// <summary>
/// The speakers play as the VFX project's speaker wall for the DJ Carpe mod does (the owner, 2026-12-11, of rings drawn
/// as LED bars round a polygon: "them rims look silly... DJ mod had some subwoofers also... and nicer effects", "same on
/// front speakers actually"), on the stage subs and the wall's standing stacks, every speaker from the VFX project's
/// data (hang_points.json: its middle, facing, ring_radius, ripple_radius, cone and travel):
///   rings    stage_ring over each speaker's flange: a smooth ring, a bright core and a soft halo, tinted by the deck and
///            brightened with its band (the subs and the 15" with the bass and the kick, the mids and the highs with
///            theirs: the highs follow their level, never flashing on every hat), in the edge's colours from the bass's
///            to the highs'; a faint glow at rest. The subs' from the Low effects level, the wall's from Medium.
///   ripples  on the kick, stage_ripple grows from each of the wall's bass speakers' ring to its ripple_radius and fades
///            (not on the stage subs: their two woofers are too close). At most one every <see cref="RippleGap"/> s.
///   cones    every speaker's cone (its own model, cut out of the cabinet) pushes out with its band, up to its travel:
///            a hard kick all of it. They stand with the truss and move while music is heard (Low effects and up).
/// Nothing of the rings or ripples shows until their effects are in the deck's effects.
/// </summary>
internal sealed unsafe partial class StageRig
{
    private const string RingEffect = "vfx/gridstage/stage_ring.avfx", RippleEffect = "vfx/gridstage/stage_ripple.avfx";

    // The rings and ripples stand DrawOut in front of the speaker's middle (over the flange and its bolts, inside the
    // cabinet's recess). RingGlow: how bright a ring is at rest, of full.
    private const float DrawOut = 0.006f, RingGlow = 0.25f;

    // A ripple: out over RippleSeconds, leaving at RippleStrength of a full ring's light and fading as (1 - p)^1.5;
    // never two within RippleGap (3 a second at most).
    private const float RippleSeconds = 0.35f, RippleGap = 0.34f, RippleStrength = 0.5f;

    // A mid's or a high's cone moves ConeSmall of its travel at full level (only the bass drivers take the whole travel).
    private const float ConeSmall = 0.6f;

    /// <summary>A cone standing on its speaker: the piece it's in (a wall stack or a sub), its model, travel and band, and how far out it is now.</summary>
    private sealed class Cone
    {
        public required string Owner;
        public required int Model;
        public required float Travel, Band;
        public float Push;
    }

    /// <summary>A speaker where it stands now: its middle and turn, its data, and whose it is.</summary>
    private readonly record struct Speaker(Vector3 At, Quaternion Turn, WallDriver Driver, string Owner, bool OnWall);

    private readonly List<Spawned> rings = [], ripples = [];
    private readonly MusicFrame ringFrame = new();
    private readonly List<Cone> cones = [];
    private float rippleAge = float.NaN, sinceRipple = RippleGap, lastSinceKick = float.MaxValue;
    private DateTime ringsAt;

    /// <summary>A speaker's band: 0 the bass (the subs and the 15"), up to 1 the highs.</summary>
    private static float BandOf(string kind) => kind switch
    {
        "sub_18" => 0f,
        "woofer_15" => 0.12f,
        "mid_12" => 0.3f,
        "mid_10" => 0.4f,
        "mid_8" => 0.5f,
        "mid_6" => 0.62f,
        _ => 0.85f,
    };

    private static bool IsBass(WallDriver driver) => BandOf(driver.Kind) <= 0.15f;

    /// <summary>Where a speaker of a piece stands now: its middle (the piece's own frame, from the layout's) on the piece's spot.</summary>
    private static (Vector3 At, Quaternion Turn) SpeakerOn(TrussStand owner, WallDriver driver) => PointOn(owner, driver.Middle);

    /// <summary>Where a point of a piece (house frame, as the layout has it) stands now on the piece's spot, and the piece's turn there.</summary>
    private static (Vector3 At, Quaternion Turn) PointOn(TrussStand owner, Vector3 point)
    {
        var local = Vector3.Transform(point - owner.Piece.At, Quaternion.Inverse(Quaternion.CreateFromAxisAngle(Vector3.UnitY, owner.Piece.Yaw)));
        return (owner.Spot.At(local), Quaternion.CreateFromAxisAngle(Vector3.UnitY, owner.Spot.Rotation));
    }

    /// <summary>Every speaker, the stage subs' then the wall's: with <paramref name="standingOnly"/> only the wall's standing stacks.</summary>
    private IEnumerable<Speaker> Speakers(bool standingOnly)
    {
        if (layout is null)
            yield break;
        foreach (var (id, drivers) in layout.SubDrivers.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            if (!trussBySpot.TryGetValue("truss_" + id, out var owner))
                continue;
            foreach (var driver in drivers)
            {
                var (at, turn) = SpeakerOn(owner, driver);
                yield return new Speaker(at, turn, driver, id, false);
            }
        }
        foreach (var stack in layout.Walls)
        {
            if ((standingOnly && !WallStands(stack.Id)) || !trussBySpot.TryGetValue("truss_" + stack.Id, out var owner))
                continue;
            foreach (var driver in stack.Drivers)
            {
                var (at, turn) = SpeakerOn(owner, driver);
                yield return new Speaker(at, turn, driver, stack.Id, true);
            }
        }
    }

    /// <summary>Stands a cone on every speaker that has one, as truss pieces of their own (called as the truss stands).</summary>
    private void StandCones()
    {
        cones.Clear();
        var number = 5000;
        foreach (var speaker in Speakers(false).ToList())
        {
            var driver = speaker.Driver;
            if (driver.Cone.Length == 0 || !trussModel.TryGetValue(driver.Cone, out var model)
                || !trussBySpot.TryGetValue("truss_" + speaker.Owner, out var owner))
                continue;
            var id = $"CONE_{speaker.Owner}_{cones.Count:00}";
            var cone = new Cone { Owner = speaker.Owner, Model = model, Travel = driver.Travel, Band = BandOf(driver.Kind) };
            var stand = new TrussStand
            {
                Piece = new TrussPiece(id, driver.Cone, driver.Middle, owner.Piece.Yaw, []),
                Spot = new FurnitureSpot("truss_" + id, ++number, speaker.At, owner.Spot.Rotation),
                Uses = [model],
                Poses = (PartPose[])trussStill.Clone(),
                Cone = cone,
            };
            cones.Add(cone);
            trussBySpot[stand.Spot.Id] = stand;
        }
    }

    /// <summary>A cone's poses: out by its push, or hidden with its stack.</summary>
    private IReadOnlyList<PartPose> ConePoses(TrussStand stand, Cone cone)
    {
        if (TrussLayout.IsWall(cone.Owner) && !WallStands(cone.Owner))
            return trussHidden;
        stand.Poses![cone.Model] = new PartPose(new Vector3(0f, 0f, cone.Push), Quaternion.Identity);
        return stand.Poses;
    }

    /// <summary>A speaker's level now, 0 to 1: the kick and the bass for the bass drivers, its band's level for the rest.</summary>
    private float SpeakerLevel(float band, bool hearing)
        => !hearing ? 0f
            : band <= 0.15f ? Math.Clamp(MathF.Max(ringFrame.Bass, 0.9f * ringFrame.Kick), 0f, 1f)
            : Level(ringFrame.Bands, band);

    /// <summary>Once a frame: the cones out with their bands, each ring as bright as its band, the ripples on the kick.</summary>
    private void UpdateRings(bool served)
    {
        var frame = PluginService.Framework.LastUpdateUTC;
        var dt = ringsAt == default ? 0f : Math.Clamp((float)(frame - ringsAt).TotalSeconds, 0f, 0.25f);
        ringsAt = frame;
        visualiser.Analyser.Read(ringFrame);
        if (!ringFrame.Hearing && previewLeft > 0f)
            DemoMusic.Fill(ringFrame, previewTime);
        var hearing = ringFrame.Hearing && ShowTruss && Effects >= StageEffects.Low;

        foreach (var cone in cones)
        {
            var level = SpeakerLevel(cone.Band, hearing);
            cone.Push = cone.Travel * level * (cone.Band <= 0.15f ? 1f : ConeSmall);
        }

        var lit = SpeakerLightsShown && served;
        var speakers = lit && effectFiles.Has(RingEffect) ? Speakers(true).Where(s => s.OnWall ? Effects >= StageEffects.Medium : true).ToList() : [];
        var palette = visualiser.Scheme.For(ColourGroup.Edge) ?? visualiser.Scheme.ShowColours;
        while (rings.Count < speakers.Count)
            rings.Add(new Spawned());
        for (var i = speakers.Count; i < rings.Count; i++)
            rings[i].Remove();
        for (var i = 0; i < speakers.Count; i++)
        {
            var speaker = speakers[i];
            var band = BandOf(speaker.Driver.Kind);
            var colour = Additive(StagePalettes.Along(palette, band), RingGlow + (1f - RingGlow) * SpeakerLevel(band, hearing));
            if (rings[i].Ensure(RingEffect))
                rings[i].Place(speaker.At + Vector3.Transform(Vector3.UnitZ, speaker.Turn) * DrawOut, speaker.Turn, new Vector3(speaker.Driver.RingRadius), new Vector4(colour, 1f));
        }

        // The ripples: the wall's bass speakers, on a kick heard (the analyser's time since its last kick starts again).
        sinceRipple += dt;
        if (!float.IsNaN(rippleAge))
            rippleAge = rippleAge + dt >= RippleSeconds ? float.NaN : rippleAge + dt;
        // A new kick: the time since the last one starts again (not the analyser's clock wobbling by a few ms).
        var kicked = ringFrame.SinceKick < lastSinceKick - 0.05f && ringFrame.SinceKick < 0.15f;
        lastSinceKick = ringFrame.SinceKick;
        var rippling = lit && Effects >= StageEffects.Medium && effectFiles.Has(RippleEffect);
        if (kicked && hearing && rippling && sinceRipple >= RippleGap)
        {
            rippleAge = 0f;
            sinceRipple = 0f;
        }
        var bass = rippling && !float.IsNaN(rippleAge) ? Speakers(true).Where(s => s.OnWall && IsBass(s.Driver)).ToList() : [];
        while (ripples.Count < bass.Count)
            ripples.Add(new Spawned());
        for (var i = bass.Count; i < ripples.Count; i++)
            ripples[i].Remove();
        if (bass.Count == 0)
            return;
        var p = rippleAge / RippleSeconds;
        var grown = 1f - (1f - p) * (1f - p);
        var fade = Additive(StagePalettes.Along(palette, 0f), RippleStrength * MathF.Pow(1f - p, 1.5f));
        for (var i = 0; i < bass.Count; i++)
        {
            var speaker = bass[i];
            var radius = speaker.Driver.RingRadius + (speaker.Driver.RippleRadius - speaker.Driver.RingRadius) * grown;
            if (ripples[i].Ensure(RippleEffect))
                ripples[i].Place(speaker.At + Vector3.Transform(Vector3.UnitZ, speaker.Turn) * DrawOut, speaker.Turn, new Vector3(radius), new Vector4(fade, 1f));
        }
    }

    private void RemoveRings()
    {
        foreach (var effect in rings.Concat(ripples))
            effect.Remove();
    }
}
