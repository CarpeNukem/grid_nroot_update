using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GridNrootUpdate.Stage;

/// <summary>What the stage has in the scene: real lights, those casting shadows, effects (VFX) and models (BgObjects).</summary>
internal readonly record struct RigCounts(int Lights, int Shadowed, int Effects, int Models)
{
    public static RigCounts operator +(RigCounts a, RigCounts b)
        => new(a.Lights + b.Lights, a.Shadowed + b.Shadowed, a.Effects + b.Effects, a.Models + b.Models);
}

/// <summary>One level of an effects sweep: its frames, what stood, and each of the deck's parts' time a frame.</summary>
internal sealed record SweepResult(StageEffects Level, FrameSummary Frames, RigCounts Counts, float[] PartMs);

/// <summary>
/// The numbers behind Stage Control's PERFORMANCE section (the owner, 2026-12-11: "how we can measure performance
/// drop"): the game's frames (rate, average, the slowest 1 %), the deck's own time a frame, part by part
/// (<see cref="FrameCost"/>), and what the stage has standing.
///
/// Its sweep steps the player's STAGE EFFECTS level down, Full, Medium, Low, Off, a settle and then
/// <see cref="MeasureSeconds"/> of frames at each, while they stand still with the camera on the stage; then it puts
/// their level back, hangs the rig again where it was, and writes the table to the log. Going down, the rig stays hung
/// until Off: nothing is hung again inside a measurement.
///
/// Stepped once a frame by <see cref="StageControl"/>, on the framework thread; the window reads it on the same thread.
/// </summary>
internal sealed class StagePerformance
{
    public const float SettleSeconds = 6f, MeasureSeconds = 20f;

    // The live numbers cover the last LiveSeconds of frames, published every PublishEvery; the parts' each second.
    private const float LiveSeconds = 5f, PublishEvery = 0.25f, PartSeconds = 1f, CountEvery = 0.5f;

    // Frames kept for the live numbers and for one measured level: 20 s at 400 fps.
    private const int Kept = 8192;

    public static readonly StageEffects[] SweepLevels = [StageEffects.Full, StageEffects.Medium, StageEffects.Low, StageEffects.Off];

    private readonly Func<StageEffects> level;
    private readonly Action<StageEffects> setLevel;
    private readonly Func<RigCounts> count;
    private readonly Func<(bool Up, bool OnStage)> rigWhere;
    private readonly Func<bool, string> hangAgain;
    private readonly Action keepLevel;

    // The live ring of frames: each one's length and the deck's time in it (ms).
    private readonly float[] frameMs = new float[Kept], deckMs = new float[Kept];
    private readonly float[] scratch = new float[Kept], windowFrames = new float[Kept], windowDeck = new float[Kept];
    private int newest = -1, held;

    // The parts' running totals (Stopwatch ticks) as last read, and this second's sums and peaks (ms).
    private readonly long[] totals = new long[FrameCost.MostSlots], lastTotals = new long[FrameCost.MostSlots];
    private readonly float[] partThisFrame = new float[FrameCost.MostSlots];
    private readonly double[] partSum = new double[FrameCost.MostSlots];
    private readonly float[] partPeak = new float[FrameCost.MostSlots];
    private int partFrames;
    private float partClock, publishClock, countClock;
    private bool primed;

    // The sweep: the level being measured (-1: none), settling or measuring, its frames and parts so far.
    private int step = -1;
    private bool settling;
    private float stepLeft;
    private readonly List<float> stepFrames = new(Kept), stepDeck = new(Kept);
    private readonly double[] stepParts = new double[FrameCost.MostSlots];
    private StageEffects playerLevel;
    private (bool Up, bool OnStage) rigWas;
    private readonly List<SweepResult> results = [];

    /// <param name="level">The player's STAGE EFFECTS level now.</param>
    /// <param name="setLevel">Sets it (for the sweep, not saved: the player's own is put back).</param>
    /// <param name="count">What the stage has in the scene now.</param>
    /// <param name="rigWhere">Whether the rig is up, and on the venue's stage (else over the player).</param>
    /// <param name="hangAgain">Hangs the rig again (on the stage, or over the player), and says how it went.</param>
    /// <param name="keepLevel">Saves the player's level, once it's theirs again.</param>
    public StagePerformance(Func<StageEffects> level, Action<StageEffects> setLevel, Func<RigCounts> count,
        Func<(bool Up, bool OnStage)> rigWhere, Func<bool, string> hangAgain, Action keepLevel)
    {
        this.level = level;
        this.setLevel = setLevel;
        this.count = count;
        this.rigWhere = rigWhere;
        this.hangAgain = hangAgain;
        this.keepLevel = keepLevel;
    }

    /// <summary>The last few seconds of frames.</summary>
    public FrameSummary Live { get; private set; }

    /// <summary>What the stage has in the scene now.</summary>
    public RigCounts Counts { get; private set; }

    /// <summary>The parts timed so far, each with its average and its slowest frame over the last second (ms).</summary>
    public (string Name, float AverageMs, float PeakMs)[] Parts { get; private set; } = [];

    public bool Sweeping => step >= 0;

    /// <summary>What the sweep is doing now, for the window.</summary>
    public string SweepState
        => step < 0
            ? string.Empty
            : $"{StageEffectsRow.Name(SweepLevels[step])} ({step + 1} of {SweepLevels.Length}): {(settling ? "settling" : "measuring")}, {MathF.Max(0f, stepLeft):0} s left";

    /// <summary>How far through the sweep, 0 to 1.</summary>
    public float SweepProgress
    {
        get
        {
            if (step < 0)
                return 0f;
            var each = SettleSeconds + MeasureSeconds;
            var into = settling ? SettleSeconds - stepLeft : SettleSeconds + MeasureSeconds - stepLeft;
            return Math.Clamp((step + into / each) / SweepLevels.Length, 0f, 1f);
        }
    }

    /// <summary>The last sweep's levels, in the order measured (empty before the first finishes).</summary>
    public IReadOnlyList<SweepResult> Results => results;

    /// <summary>When the last sweep finished, and anything it said about putting things back.</summary>
    public DateTime SweptAt { get; private set; }

    public string SweepNote { get; private set; } = string.Empty;

    public void StartSweep()
    {
        if (Sweeping)
            return;
        playerLevel = level();
        rigWas = rigWhere();
        results.Clear();
        SweepNote = string.Empty;
        PluginService.Log.Information($"[stage perf] Sweep started: the player's level {StageEffectsRow.Name(playerLevel)}, the rig "
                                      + (rigWas.Up ? rigWas.OnStage ? "on the stage" : "over the player" : "down") + ".");
        Begin(0);
    }

    /// <summary>
    /// Stops the sweep where it is, and puts the player's level back, and the rig unless <paramref name="hangAgain"/>
    /// is false (unloading, a loading screen: it comes down then anyway).
    /// </summary>
    public void CancelSweep(string why, bool hangAgain = true)
    {
        if (!Sweeping)
            return;
        PluginService.Log.Information($"[stage perf] Sweep stopped ({why}) at {StageEffectsRow.Name(SweepLevels[step])}.");
        step = -1;
        Restore(rehang: hangAgain);
        SweepNote = $"Stopped: {why}. " + SweepNote;
    }

    /// <summary>One frame: its length, the deck's parts in it, what stands, and the sweep's step.</summary>
    public void Sample(float frameSeconds, bool betweenAreas)
    {
        var dt = Math.Clamp(frameSeconds, 0f, 1f);
        var frame = dt * 1000f;

        // The deck's time since the last frame, part by part.
        var parts = FrameCost.ReadTotals(totals);
        var deck = 0f;
        for (var i = 0; i < parts; i++)
        {
            var ms = primed ? (float)FrameCost.Milliseconds(totals[i] - lastTotals[i]) : 0f;
            lastTotals[i] = totals[i];
            partThisFrame[i] = ms;
            partSum[i] += ms;
            partPeak[i] = MathF.Max(partPeak[i], ms);
            deck += ms;
        }
        if (!primed)
        {
            // The first frame read only the totals so far: nothing of it counts.
            primed = true;
            return;
        }
        partFrames++;

        newest = (newest + 1) % Kept;
        frameMs[newest] = frame;
        deckMs[newest] = deck;
        held = Math.Min(held + 1, Kept);

        partClock += dt;
        if (partClock >= PartSeconds)
            PublishParts(parts);
        publishClock += dt;
        if (publishClock >= PublishEvery)
        {
            publishClock = 0f;
            Live = Window(LiveSeconds * 1000f);
        }
        countClock += dt;
        if (countClock >= CountEvery)
        {
            countClock = 0f;
            Counts = count();
        }

        if (Sweeping)
            StepSweep(dt, frame, deck, parts, betweenAreas);
    }

    /// <summary>The live numbers and the last sweep, to the log (SNAPSHOT TO LOG).</summary>
    public void Snapshot()
    {
        var text = new StringBuilder();
        var live = Live;
        text.AppendLine($"[stage perf] Now, at STAGE EFFECTS {StageEffectsRow.Name(level())}: {Line(live)}; {Describe(Counts)}.");
        foreach (var (name, average, peak) in Parts.OrderByDescending(p => p.AverageMs))
            text.AppendLine($"  {name,-28} {average,7:0.000} ms a frame, slowest {peak,7:0.000} ms");
        if (results.Count > 0)
            text.Append(Table());
        PluginService.Log.Information(text.ToString().TrimEnd());
    }

    private void Begin(int index)
    {
        step = index;
        settling = true;
        stepLeft = SettleSeconds;
        stepFrames.Clear();
        stepDeck.Clear();
        Array.Clear(stepParts);
        setLevel(SweepLevels[index]);
    }

    private void StepSweep(float dt, float frame, float deck, int parts, bool betweenAreas)
    {
        if (betweenAreas)
        {
            CancelSweep("a loading screen", hangAgain: false);
            return;
        }
        // Changed by the player (the home screen's STAGE EFFECTS) while sweeping: theirs stands.
        if (level() != SweepLevels[step])
        {
            playerLevel = level();
            CancelSweep("the level was changed by hand");
            return;
        }

        stepLeft -= dt;
        if (settling)
        {
            if (stepLeft > 0f)
                return;
            settling = false;
            stepLeft = MeasureSeconds;
            return;
        }

        if (stepFrames.Count < Kept)
        {
            stepFrames.Add(frame);
            stepDeck.Add(deck);
            for (var i = 0; i < parts; i++)
                stepParts[i] += partThisFrame[i];
        }
        if (stepLeft > 0f)
            return;

        var n = stepFrames.Count;
        var summary = FrameSummary.Of(stepFrames.ToArray(), stepDeck.ToArray(), scratch);
        var partMs = new float[parts];
        for (var i = 0; i < parts; i++)
            partMs[i] = n > 0 ? (float)(stepParts[i] / n) : 0f;
        results.Add(new SweepResult(SweepLevels[step], summary, count(), partMs));

        if (step + 1 < SweepLevels.Length)
        {
            Begin(step + 1);
            return;
        }
        step = -1;
        Restore(rehang: true);
        SweptAt = DateTime.Now;
        PluginService.Log.Information("[stage perf] Sweep done.\n" + Table() + (SweepNote.Length > 0 ? "\n" + SweepNote : string.Empty));
    }

    /// <summary>The player's level back (kept, in case something saved the settings mid-sweep), and the rig hung again where it was if the sweep took it down.</summary>
    private void Restore(bool rehang)
    {
        setLevel(playerLevel);
        keepLevel();
        if (!rehang || !rigWas.Up || rigWhere().Up || playerLevel == StageEffects.Off)
            return;
        var said = hangAgain(rigWas.OnStage);
        SweepNote = $"The rig hung again {(rigWas.OnStage ? "on the stage" : "over you")}: {said}";
        PluginService.Log.Information($"[stage perf] {SweepNote}");
    }

    private void PublishParts(int parts)
    {
        var list = new (string, float, float)[parts];
        for (var i = 0; i < parts; i++)
        {
            list[i] = (FrameCost.Name(i), partFrames > 0 ? (float)(partSum[i] / partFrames) : 0f, partPeak[i]);
            partSum[i] = 0;
            partPeak[i] = 0f;
        }
        Parts = list;
        partFrames = 0;
        partClock = 0f;
    }

    /// <summary>The newest frames that add up to <paramref name="spanMs"/>.</summary>
    private FrameSummary Window(float spanMs)
    {
        var n = 0;
        var spanned = 0f;
        for (var i = 0; i < held && spanned < spanMs; i++)
        {
            var at = (newest - i + Kept) % Kept;
            windowFrames[n] = frameMs[at];
            windowDeck[n] = deckMs[at];
            spanned += frameMs[at];
            n++;
        }
        return FrameSummary.Of(windowFrames.AsSpan(0, n), windowDeck.AsSpan(0, n), scratch);
    }

    /// <summary>The last sweep as a table: a row a level, then every part's time a frame at each.</summary>
    public string Table()
    {
        var text = new StringBuilder();
        text.AppendLine($"  Sweep: {SettleSeconds:0} s settling, then {MeasureSeconds:0} s at each level.");
        text.AppendLine($"  {"Level",-8}{"FPS",7}{"Frame ms",10}{"Slow 1%",9}{"Deck ms",9}{"Deck max",10}{"Lights",8}{"Shadow",8}{"Effects",9}{"Models",8}");
        foreach (var r in results)
        {
            var f = r.Frames;
            text.AppendLine($"  {StageEffectsRow.Name(r.Level),-8}{f.Fps,7:0.0}{f.FrameMs,10:0.00}{f.SlowestMs,9:0.00}{f.DeckMs,9:0.000}{f.DeckPeakMs,10:0.00}"
                            + $"{r.Counts.Lights,8}{r.Counts.Shadowed,8}{r.Counts.Effects,9}{r.Counts.Models,8}");
        }
        var parts = results.Count == 0 ? 0 : results.Max(r => r.PartMs.Length);
        if (parts == 0)
            return text.ToString();
        text.Append($"  {"Part (ms a frame)",-28}");
        foreach (var r in results)
            text.Append($"{StageEffectsRow.Name(r.Level),9}");
        text.AppendLine();
        for (var i = 0; i < parts; i++)
        {
            text.Append($"  {FrameCost.Name(i),-28}");
            foreach (var r in results)
                text.Append($"{(i < r.PartMs.Length ? r.PartMs[i] : 0f),9:0.000}");
            text.AppendLine();
        }
        return text.ToString();
    }

    public static string Line(FrameSummary f)
        => f.Frames == 0
            ? "no frames yet"
            : $"{f.Fps:0.0} fps, {f.FrameMs:0.00} ms a frame, slowest 1 % {f.SlowestMs:0.00} ms, the deck {f.DeckMs:0.000} ms a frame (most {f.DeckPeakMs:0.00})";

    public static string Describe(RigCounts c)
        => $"{c.Lights} real lights ({c.Shadowed} with shadows), {c.Effects} effects, {c.Models} models";
}
