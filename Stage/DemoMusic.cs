using System;

namespace GridNrootUpdate.Stage;

/// <summary>
/// A stand-in for music, for the few seconds after a change made with none playing, so a DJ sees what they picked (the
/// owner, 2026-12-11: a change of screens "nothing happens" with no music; "yes 5s for everything", "including the
/// spotlights"). A steady 120 BPM: a kick on each beat, a spectrum leaning to the lows that breathes, and a wave.
/// Nothing flashes faster than the beat. Pure, so the tests can run it.
/// </summary>
internal static class DemoMusic
{
    public const float Bpm = 120f;

    /// <summary>How loud it plays: the floor's meter reaches this far.</summary>
    public const float Level = 0.6f;

    /// <summary>Fills <paramref name="frame"/> as music heard <paramref name="seconds"/> into the stand-in.</summary>
    public static void Fill(MusicFrame frame, double seconds)
    {
        var beats = seconds * Bpm / 60.0;
        var phase = (float)(beats - Math.Floor(beats));
        var kick = MathF.Exp(-phase * 5f);
        var t = (float)(seconds % 60.0);

        frame.Kick = kick;
        frame.Level = Math.Clamp(Level - 0.15f + 0.3f * kick, 0f, 1f);
        frame.LevelDb = -18f;
        frame.Bass = 0.5f + 0.35f * kick;
        frame.Energy = 1f;
        frame.Mid = 0.5f + 0.1f * MathF.Sin(t * 1.3f);
        frame.High = 0.4f + 0.15f * MathF.Sin(t * 2.1f);
        frame.Beats = (int)Math.Floor(beats);
        frame.Kicks = frame.Beats;
        frame.SinceBeat = frame.SinceKick = phase * 60f / Bpm;
        frame.Bpm = Bpm;
        frame.Confidence = 1f;
        frame.Hearing = true;

        for (var b = 0; b < MusicFrame.BandCount; b++)
        {
            var x = b / (float)(MusicFrame.BandCount - 1);
            var shape = 0.62f - 0.3f * x;
            var breathe = 0.16f * MathF.Sin(t * 2.3f + b * 0.55f) + 0.08f * MathF.Sin(t * 0.9f - b * 0.3f);
            var punch = kick * (1f - x) * 0.32f;
            frame.Bands[b] = Math.Clamp(shape + breathe + punch, 0.04f, 1f);
            frame.Peaks[b] = Math.Clamp(frame.Bands[b] + 0.08f, 0f, 1f);
        }

        for (var i = 0; i < MusicFrame.WaveLength; i++)
        {
            var u = i / (float)MusicFrame.WaveLength;
            frame.Wave[i] = (0.35f + 0.3f * kick) * MathF.Sin(MathF.Tau * 3f * u) + 0.22f * MathF.Sin(MathF.Tau * 11f * u + t * 3f);
        }
    }
}
