using System;
using System.Collections.Generic;

namespace GridNrootUpdate.Stage;

/// <summary>
/// Stage Control's FIT GAIN TO THIS MUSIC: listens to the music playing now for <see cref="Seconds"/> and sets the gain
/// that puts its quieter moments <see cref="TargetDb"/>, well over where the deck stops counting sound as music
/// (<see cref="MusicAnalyser.MusicLevelDb"/>). Not automatic: a quiet room looks like quiet music, and gain that lifts
/// a room has footsteps flashing the lights; pressing it is the player saying music is playing (the owner, 2026-12-10:
/// "should it be autogain by default?" - no; a button and a remembered gain instead).
/// </summary>
internal sealed class GainFit
{
    public const float Seconds = 3f;

    // The level the music's quieter moments (its 20th percentile) are lifted to, and the most it lifts. Never cut: music
    // already loud enough keeps 0, so a quieter song later still counts.
    public const float TargetDb = -36f, MostGainDb = 24f;
    private const float Quietest = 0.2f, SilentDb = -100f;

    private readonly List<float> levels = [];
    private float elapsed;

    public bool Running { get; private set; }

    /// <summary>What the last fit did, for the window; empty before the first.</summary>
    public string Status { get; private set; } = string.Empty;

    public void Start()
    {
        levels.Clear();
        elapsed = 0f;
        Running = true;
        Status = $"listening to the music for {Seconds:0} s...";
    }

    public void Cancel(string why)
    {
        Running = false;
        Status = why;
    }

    /// <summary>One look at the music's level (dBFS, without gain); the gain to set once it has listened long enough.</summary>
    public float? Step(float levelDb, float dt)
    {
        if (!Running)
            return null;
        levels.Add(levelDb);
        elapsed += dt;
        if (elapsed < Seconds)
            return null;

        Running = false;
        var (gain, quiet) = GainFor(levels);
        if (gain is null)
        {
            Status = "Nothing heard: start the music, then press FIT again.";
            return null;
        }
        Status = gain >= MostGainDb && quiet + gain < TargetDb
            ? $"Gain set to the most, +{MostGainDb:0} dB, and the music is still quiet ({quiet:0} dBFS between its hits): turn it up too."
            : $"Gain set to {gain:+0;-0;0} dB (the music's quieter moments were at {quiet:0} dBFS).";
        return gain;
    }

    /// <summary>The gain for these levels, and their quieter moments' level; no gain when mostly silent.</summary>
    public static (float? Gain, float Quiet) GainFor(IReadOnlyList<float> levels)
    {
        var heard = new List<float>(levels.Count);
        foreach (var level in levels)
            if (level > SilentDb)
                heard.Add(level);
        if (heard.Count == 0 || heard.Count < levels.Count / 2)
            return (null, -120f);
        heard.Sort();
        var quiet = heard[(int)(Quietest * (heard.Count - 1))];
        return (Math.Clamp(MathF.Round(TargetDb - quiet), 0f, MostGainDb), quiet);
    }
}
