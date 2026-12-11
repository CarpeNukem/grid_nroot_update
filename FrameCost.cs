using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace GridNrootUpdate;

/// <summary>
/// How long the deck's own code takes each frame, part by part, for the PERFORMANCE section of Stage Control (the
/// owner, 2026-12-11: "how we can measure performance drop"). A part is timed with
/// <c>using (FrameCost.Measure(slot)) { ... }</c>; one inside another counts only its own time, the outer one the rest,
/// so the parts add up to the deck's whole. Nothing is made or freed while timing: it runs every frame.
///
/// Each thread keeps its own nesting; the totals are shared. Whoever reads them (Stage/StagePerformance) takes the
/// difference from one frame to the next.
/// </summary>
internal static class FrameCost
{
    public const int MostSlots = 64;
    private const int MostDepth = 16;

    private static readonly object NamingGate = new();
    private static readonly Dictionary<string, int> ByName = new(StringComparer.Ordinal);
    private static readonly string[] Names = new string[MostSlots];
    private static readonly long[] Totals = new long[MostSlots];
    private static int count;

    [ThreadStatic] private static int[]? stackSlot;
    [ThreadStatic] private static long[]? stackStart, stackInner;
    [ThreadStatic] private static int depth;

    /// <summary>How many parts have a slot.</summary>
    public static int Count => Volatile.Read(ref count);

    public static string Name(int slot) => Names[slot];

    /// <summary>A part's slot, the same for the same name; -1 (not timed) once every slot is taken.</summary>
    public static int Slot(string name)
    {
        lock (NamingGate)
        {
            if (ByName.TryGetValue(name, out var slot))
                return slot;
            if (count >= MostSlots)
                return -1;
            slot = count;
            Names[slot] = name;
            ByName[name] = slot;
            Volatile.Write(ref count, slot + 1);
            return slot;
        }
    }

    /// <summary>Every part's time so far, in Stopwatch ticks, into <paramref name="into"/> (at least <see cref="MostSlots"/> long).</summary>
    public static int ReadTotals(long[] into)
    {
        var n = Count;
        for (var i = 0; i < n; i++)
            into[i] = Interlocked.Read(ref Totals[i]);
        return n;
    }

    /// <summary>Starts timing a part, until the scope is disposed.</summary>
    public static Scope Measure(int slot)
    {
        if (slot < 0)
            return default;
        stackSlot ??= new int[MostDepth];
        stackStart ??= new long[MostDepth];
        stackInner ??= new long[MostDepth];
        if (depth >= MostDepth)
            return default;
        stackSlot[depth] = slot;
        stackInner[depth] = 0;
        stackStart[depth] = Stopwatch.GetTimestamp();
        depth++;
        return new Scope(true);
    }

    private static void End()
    {
        var now = Stopwatch.GetTimestamp();
        depth--;
        var whole = now - stackStart![depth];
        Interlocked.Add(ref Totals[stackSlot![depth]], whole - stackInner![depth]);
        if (depth > 0)
            stackInner[depth - 1] += whole;
    }

    /// <summary>One part being timed; disposing it stops the clock. A default one times nothing.</summary>
    public readonly struct Scope : IDisposable
    {
        private readonly bool timing;

        internal Scope(bool timing) => this.timing = timing;

        public void Dispose()
        {
            if (timing)
                End();
        }
    }

    public static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}

/// <summary>A run of frames summed up: the frame rate, the average frame, the slowest 1 %, and the deck's share.</summary>
internal readonly record struct FrameSummary(int Frames, float Fps, float FrameMs, float SlowestMs, float DeckMs, float DeckPeakMs)
{
    /// <summary>
    /// From each frame's length and the deck's time in it, both in ms. The slowest 1 % is the average of the slowest
    /// frame in every 100 (at least one): what shows as stutter, where the average hides it. <paramref name="scratch"/>
    /// is sorted in place (as long as the frames).
    /// </summary>
    public static FrameSummary Of(ReadOnlySpan<float> frameMs, ReadOnlySpan<float> deckMs, Span<float> scratch)
    {
        var n = Math.Min(frameMs.Length, deckMs.Length);
        if (n == 0)
            return default;
        double frames = 0, deck = 0;
        var deckPeak = 0f;
        for (var i = 0; i < n; i++)
        {
            frames += frameMs[i];
            deck += deckMs[i];
            deckPeak = MathF.Max(deckPeak, deckMs[i]);
        }
        var sorted = scratch[..n];
        frameMs[..n].CopyTo(sorted);
        sorted.Sort();
        var slowest = Math.Max(1, n / 100);
        double slowSum = 0;
        for (var i = n - slowest; i < n; i++)
            slowSum += sorted[i];
        var slow = (float)(slowSum / slowest);
        var average = (float)(frames / n);
        return new FrameSummary(n, average > 0f ? 1000f / average : 0f, average, slow, (float)(deck / n), deckPeak);
    }
}
