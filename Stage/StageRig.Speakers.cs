using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GridNrootUpdate.WorldProps;

namespace GridNrootUpdate.Stage;

/// <summary>
/// The truss's speakers play the music too (the owner, 2026-12-11: "cool effects on speakers, including 'visual audio
/// waves' effect"), in the edge's colours:
///   rings    a glowing ring round each of the subs' woofers (StageRig.Rings.cs);
///   meters   a bar of light across each of the line arrays' six cabinets, as wide as its share of the spectrum: the
///            highs at the top of the J, the bass at the bottom;
///   waves    on every beat, a ring of haze leaves each speaker towards the floor, widening as it goes and fading away,
///            each wave the palette's next colour (a sub's rises as it grows, its bottom kept over the stage). The VFX
///            project's stage_wave: additive, so half see-through. They were LED rings first, and the owner found them
///            "too visual... should be like half-transparent... like haze rings going out?".
/// A wave goes out at most every <see cref="WaveGap"/> seconds (never more than 3 a second), only while music is heard.
/// Everything follows the speakers where the truss stands (the venue's stage, or the try-out over the player), and goes
/// with the truss.
/// </summary>
internal sealed unsafe partial class StageRig
{
    // The speakers' shapes, as tools/PropBuilder/TrussModel.cs builds them (keep in step): the sub's feet, height, the
    // front of its face, its woofers' middles either side and their surrounds; the array's cabinets, hinged one under
    // the next from the bumper, each splayed down a little more.
    private const float SubFeet = 0.015f, SubHeight = 0.62f, SubFace = 0.427f, SubDriverX = 0.28f;
    private const float CabWidth = 1.0f, CabHeight = 0.33f, BumperTop = -0.06f, BumperThick = 0.05f, BumperFront = 0.24f, GrilleProud = 0.004f;
    private static readonly float[] CabSplay = [2f, 1f, 2f, 3f, 5f, 7f];

    // How far in front of a sub's face its ring and its wave start.
    private const float RingOut = 0.004f;

    // A cabinet's meter: MeterHeight tall, at least MeterLeast wide, up to MeterRoom of the cabinet; MeterOut in front.
    private const float MeterHeight = 0.035f, MeterLeast = 0.05f, MeterRoom = 0.9f, MeterOut = 0.004f;

    // The waves: WaveSlots in flight at once, out over WaveSeconds, at most one every WaveGap seconds. A sub's starts
    // round both woofers; an array's round its middle cabinet: from, to (radius), how far out. WaveStrength: how bright
    // a wave leaves (its colour times this), fading as (1 - p)^WaveFade.
    private const int WaveSlots = 2;
    private const float WaveSeconds = 0.6f, WaveGap = 0.34f, WaveStrength = 0.9f, WaveFade = 1.5f;
    // A sub's is thrown forward rather than grown (the owner, 2026-12-11: "rings on floor ones should not go up, just
    // forward", then "floor speakers still raise the rings, not throwing forward"): a ring grown round a middle 0.33
    // over the stage shows only its top from the floor, and that climbs. So it keeps the face's height, SubWaveTall
    // (its haze reaching 1.22 of it, just under the deck), widens a little across, and goes SubWaveOut over the floor.
    private const float SubWaveFrom = 0.6f, SubWaveTo = 1.0f, SubWaveTall = 0.32f, SubWaveOut = 4.0f;
    private const float ArrayWaveFrom = 0.55f, ArrayWaveTo = 2.2f, ArrayWaveOut = 3f;

    // stage_wave: a flat ring facing +z, its middle at the scale (yalms), its haze reaching 1.22 of that. It has no
    // soft edge against what it meets, so it starts WaveFront in front of the speaker's face, or the face would cut it.
    private const string WaveEffect = "vfx/gridstage/stage_wave.avfx";
    private const float WaveFront = 0.05f;

    /// <summary>A line array's cabinet, in the array's own frame: its face's middle, across it, and its turn (x across, y up its face, z out).</summary>
    private readonly record struct ArrayCabinet(Vector3 Face, Vector3 Across, Quaternion Turn);

    private static readonly ArrayCabinet[] Cabinets = BuildCabinets();

    // The middle cabinet's: where an array's wave starts, and its turn.
    private static ArrayCabinet ArrayMiddle => Cabinets[CabSplay.Length / 2];

    // A bar along +y laid along +x (a meter across its cabinet).
    private static readonly Quaternion LayAcross = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2f);

    private List<TrussStand> speakerStands = [];
    private readonly float[] waveAge = Enumerable.Repeat(float.NaN, WaveSlots).ToArray();
    private readonly Vector3[] waveColour = new Vector3[WaveSlots];
    private int nextWave, beatsHeard, beatsWaved, wavesSent;
    private float sinceWave = WaveGap;

    // The waves' effects: WaveSlots for each of the stands, laid out again for each new place.
    private readonly List<Spawned> waves = [];
    private List<TrussStand> waveStands = [];
    private int wavesFor = -1;
    private DateTime wavesAt;

    /// <summary>The speakers' LEDs: rings on the subs' woofers, meters on the line arrays.</summary>
    public bool SpeakerLights { get; set; } = true;

    /// <summary>Sound waves leaving the speakers on the beat.</summary>
    public bool SpeakerWaves { get; set; } = true;

    // On this deck: the LEDs at every effects level (they glow at Low, as the edge's), the waves from Medium.
    private bool SpeakerLightsShown => SpeakerLights && ShowTruss && Effects >= StageEffects.Low;

    private bool SpeakerWavesShown => SpeakerWaves && ShowTruss && Effects >= StageEffects.Medium;

    /// <summary>The speakers' rings' colour (the edge palette's first), for STAGE's scene.</summary>
    public Vector3 SpeakerColourNow => StagePalettes.Along(visualiser.Scheme.For(ColourGroup.Edge) ?? visualiser.Scheme.ShowColours, 0f);

    /// <summary>The waves in flight, each 0 (just out) to 1 (gone), for STAGE's scene.</summary>
    public IReadOnlyList<float> SceneWaves => waveAge.Where(a => !float.IsNaN(a) && a < WaveSeconds).Select(a => a / WaveSeconds).ToList();

    private static ArrayCabinet[] BuildCabinets()
    {
        var cabinets = new ArrayCabinet[CabSplay.Length];
        var hinge = new Vector3(0f, BumperTop - BumperThick, BumperFront);
        var tilt = 0f;
        for (var k = 0; k < CabSplay.Length; k++)
        {
            tilt += CabSplay[k] * MathF.PI / 180f;
            var front = new Vector3(0f, -MathF.Sin(tilt), MathF.Cos(tilt));
            var up = new Vector3(0f, MathF.Cos(tilt), MathF.Sin(tilt));
            var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
                1f, 0f, 0f, 0f,
                up.X, up.Y, up.Z, 0f,
                front.X, front.Y, front.Z, 0f,
                0f, 0f, 0f, 1f));
            cabinets[k] = new ArrayCabinet(hinge - up * (CabHeight / 2f) + front * (GrilleProud + MeterOut), Vector3.UnitX, Quaternion.Normalize(turn));
            hinge -= up * CabHeight;
        }
        return cabinets;
    }

    /// <summary>A beat for the waves: counted once a frame by the rig's update, sent out by the LEDs' next pose.</summary>
    private void CountWaveBeat()
    {
        if (moment.Beat)
            beatsHeard++;
    }

    /// <summary>The truss's subs and line arrays, in order.</summary>
    private List<TrussStand> SpeakerStands()
        => trussBySpot.Values.Where(s => s.Piece.Model is "sub" or "pa_array").OrderBy(s => s.Piece.Id, StringComparer.Ordinal).ToList();

    /// <summary>The speakers' LED pieces for a layout: their stands (the truss's subs and arrays), each piece in the edge's colours.</summary>
    private void LaySpeakers(List<LedPiece> laid, LedLayout layout, Vector3[] palette)
    {
        speakerStands = layout.SpeakerLights ? SpeakerStands() : [];
        // The speakers' colours stay put on the palette (they don't slide with the bars).
        int Fixed(float t) => LedColours.Nearest(StagePalettes.Along(palette, t));
        for (var s = 0; s < speakerStands.Count; s++)
        {
            var stand = speakerStands[s];
            var sub = stand.Piece.Model == "sub";
            void Add(PieceKind kind, int a, int b, int model)
                => laid.Add(new LedPiece
                {
                    Spot = new FurnitureSpot($"spk_{stand.Piece.Id}_{kind}_{a:00}_{b:00}_{model:00}", 3000 + laid.Count, stand.Spot.Position, stand.Spot.Rotation),
                    Kind = kind,
                    Model = model,
                    A = a,
                    B = b,
                    Screen = -1,
                    Speaker = s,
                });
            if (layout.SpeakerLights)
            {
                // A sub's rings are effects of their own (StageRig.Rings.cs).
                if (!sub)
                {
                    // The top cabinet in the palette's last colour, down to its first at the bottom (the bass's).
                    for (var k = 0; k < Cabinets.Length; k++)
                        Add(PieceKind.SpeakerMeter, k, 0, Fixed(1f - k / (float)(Cabinets.Length - 1)));
                }
            }
        }
    }

    /// <summary>
    /// Once a frame: the waves age, a beat heard sends one out (while music plays, never two within
    /// <see cref="WaveGap"/>), and each speaker's waves stand where they've got to.
    /// </summary>
    private void UpdateWaves(bool served)
    {
        var frame = PluginService.Framework.LastUpdateUTC;
        var dt = wavesAt == default ? 0f : Math.Clamp((float)(frame - wavesAt).TotalSeconds, 0f, 0.25f);
        wavesAt = frame;
        StepWaves(dt, visualiser.Hearing || Previewing);

        if (!SpeakerWavesShown || !served || !effectFiles.Has(WaveEffect))
        {
            RemoveWaves();
            return;
        }
        if (wavesFor != placeVersion)
        {
            RemoveWaves();
            waveStands = SpeakerStands();
            wavesFor = placeVersion;
        }
        while (waves.Count < waveStands.Count * WaveSlots)
            waves.Add(new Spawned());

        for (var s = 0; s < waveStands.Count; s++)
        {
            var stand = waveStands[s];
            var sub = stand.Piece.Model == "sub";
            var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, stand.Spot.Rotation);
            for (var slot = 0; slot < WaveSlots; slot++)
            {
                var effect = waves[s * WaveSlots + slot];
                var age = waveAge[slot];
                if (float.IsNaN(age) || age >= WaveSeconds)
                {
                    effect.Remove();
                    continue;
                }
                var p = age / WaveSeconds;
                var spread = 1f - (1f - p) * (1f - p);
                var (middle, turn, from, to, outward) = sub
                    ? (new Vector3(0f, SubFeet + SubHeight / 2f, SubFace + RingOut), Quaternion.Identity, SubWaveFrom, SubWaveTo, SubWaveOut)
                    : (ArrayMiddle.Face, ArrayMiddle.Turn, ArrayWaveFrom, ArrayWaveTo, ArrayWaveOut);
                var radius = from + (to - from) * spread;
                // Straight out from the face, at the face's height; a sub's no taller as it goes (the ring's y is its height).
                var centre = middle + Vector3.Transform(Vector3.UnitZ, turn) * (WaveFront + outward * spread);
                var size = sub ? new Vector3(radius, SubWaveTall, radius) : new Vector3(radius);
                var colour = Additive(waveColour[slot], WaveStrength * MathF.Pow(1f - p, WaveFade));
                if (effect.Ensure(WaveEffect))
                    effect.Place(stand.Spot.At(centre), Quaternion.Normalize(Quaternion.Concatenate(turn, yaw)), size, new Vector4(colour, 1f));
            }
        }
        UpdateWallWaves(true);
    }

    private void RemoveWaves()
    {
        foreach (var effect in waves)
            effect.Remove();
        RemoveWallWaves();
    }

    /// <summary>The waves age, and a beat heard sends one out, in the edge palette's next colour.</summary>
    private void StepWaves(float dt, bool hearing)
    {
        sinceWave += dt;
        for (var i = 0; i < waveAge.Length; i++)
        {
            if (!float.IsNaN(waveAge[i]))
                waveAge[i] = waveAge[i] + dt >= WaveSeconds ? float.NaN : waveAge[i] + dt;
        }
        if (beatsWaved == beatsHeard)
            return;
        beatsWaved = beatsHeard;
        if (!hearing || !SpeakerWavesShown || sinceWave < WaveGap)
            return;
        waveAge[nextWave] = 0f;
        var palette = visualiser.Scheme.For(ColourGroup.Edge) ?? visualiser.Scheme.ShowColours;
        waveColour[nextWave] = palette.Length == 0 ? Vector3.One : palette[wavesSent++ % palette.Length];
        nextWave = (nextWave + 1) % waveAge.Length;
        sinceWave = 0f;
    }

    private PartPose SpeakerPose(LedPiece piece, bool hearing)
    {
        if (piece.Speaker >= speakerStands.Count)
            return PartPose.Hidden;
        switch (piece.Kind)
        {
            default: // SpeakerMeter
            {
                var cabinet = Cabinets[piece.A];
                var level = hearing ? Share(ledFrame.Bands, Cabinets.Length - 1 - piece.A, Cabinets.Length) : 0f;
                var width = MathF.Max(MeterLeast, level * MeterRoom * CabWidth);
                return new PartPose(cabinet.Face - cabinet.Across * (width / 2f), Quaternion.Concatenate(LayAcross, cabinet.Turn), true, new Vector3(MeterHeight, width, 1f));
            }
        }
    }
}
