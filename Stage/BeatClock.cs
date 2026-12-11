using System;

namespace GridNrootUpdate.Stage;

/// <summary>
/// A clock that keeps the music's beat, for lights that flash on the beat rather than on every kick (the owner: "maybe
/// on beat?", 2026-12-08). It starts at <see cref="MusicAnalyser"/>'s tempo, and every kick heard on the beat pulls its
/// timing and its tempo into step, so it ticks on time (as the beat plays, not after hearing it), holds steady
/// through fills and off-beat kicks, and keeps time through a breakdown with no drums.
///
/// It follows kicks, not the analyser's beats: off-beat hi-hats can take those over, and then every tick landed half a
/// beat out. Where most kicks fall decides where the beat is, so a pattern with kicks as often off the beat as on it
/// (1, 1-and-a, 3, 3-and-a) can leave it on the off-beat kicks.
///
/// Stepped once a frame, on the same frame as the visualiser.
/// </summary>
internal sealed class BeatClock
{
    // The analyser hears a kick about this late (it tells most once it reaches the middle of the analyser's window).
    // Measured on test tracks: the analyser test's "beat" run.
    public const float DetectionLag = 0.03f;

    // A kick within OnGrid (of a beat) of a tick moves the clock PhaseGain of the way to it. Within Close, a kick also
    // changes the beat length, by PeriodGain of the miss, at most MostPeriodChange of it: a tempo drifting shows as
    // small misses, while one stray hit (a tom, a drop) can miss by a lot, and once set the tempo carries every tick
    // after it through a breakdown. Between Close and OnGrid it only moves the clock half as far.
    private const float OnGrid = 0.2f, Close = 0.1f, PhaseGain = 0.35f, PeriodGain = 0.08f, MostPeriodChange = 0.004f;

    // Where the kicks fall, in eighths of a beat from the ticks (0: on them), the older counting for less. When more
    // land in one other place than on the ticks, the clock moves there.
    private const int Places = 8;
    private const float PlaceMemory = 0.8f, PlaceMajority = 1.5f, PlaceLeast = 2f;

    // The analyser's tempo: taken before the clock first starts, and while it is losing the kicks (if it moved by
    // TempoJump or more, a new song); not while it has them, as the analyser takes seconds to hear a change. Never in or
    // after a breakdown until the drums are back, as its tempo guesses there are noise; nor below LeastConfidence.
    private const float TempoJump = 0.06f, TempoEase = 2f, LeastConfidence = 0.2f;

    // With no kick on the beat for this many ticks (a breakdown), it stops, until the drums come back.
    public const int CoastBeats = 32;

    private readonly float[] places = new float[Places];
    private double now, nextBeat;
    private float period;
    private int lastKicks = -1;

    /// <summary>Whether it is keeping time (else the light follows the kicks as they are heard).</summary>
    public bool Running { get; private set; }

    /// <summary>The tempo it keeps, 0 before it has one.</summary>
    public float Bpm => period > 0f ? 60f / period : 0f;

    /// <summary>Ticks since a kick was last heard on the beat: 0 or 1 while the drums play, rising in a breakdown.</summary>
    public int Unheard { get; private set; }

    /// <summary>Whether most recent kicks landed on its ticks.</summary>
    public bool Locked
    {
        get
        {
            var all = 0f;
            foreach (var weight in places)
                all += weight;
            return Running && all > 0f && places[0] >= 0.5f * all;
        }
    }

    /// <summary>Moves every tick, in seconds: less to flash earlier, more to flash later.</summary>
    public float NudgeSeconds { get; set; }

    /// <summary>Forgets the tempo and the beat: for a new source.</summary>
    public void Reset()
    {
        period = 0f;
        lastKicks = -1;
        Unheard = 0;
        Running = false;
        Array.Clear(places);
    }

    /// <summary>
    /// Moves on by <paramref name="dt"/> seconds. True when the light should flash this frame: a tick, or, before the
    /// clock runs, a kick just heard.
    /// </summary>
    public bool Step(float dt, MusicFrame frame)
    {
        now += dt;
        FollowTempo(dt, frame);

        // A kick heard since the last frame, at about the time it was played.
        var heard = false;
        if (frame.Kicks != lastKicks)
        {
            heard = lastKicks >= 0 && frame.Kicks > lastKicks;
            if (frame.Kicks < lastKicks)
                Reset();
            lastKicks = frame.Kicks;
        }
        var heardAt = now - frame.SinceKick - DetectionLag;

        if (!frame.Hearing || Unheard > CoastBeats)
            Running = false;

        if (!Running)
        {
            if (heard && period > 0f && frame.Hearing)
            {
                Array.Clear(places);
                places[0] = 1f;
                Start(heardAt);
            }
            // Not keeping time yet: flash on the kick just heard.
            return heard;
        }

        if (heard)
            Follow(heardAt);

        var at = now - NudgeSeconds;
        if (at < nextBeat)
            return false;
        nextBeat += period;
        while (nextBeat <= at)
            nextBeat += period;
        Unheard++;
        return true;
    }

    private void FollowTempo(float dt, MusicFrame frame)
    {
        // Unheard stays up once a breakdown stops the clock, so it comes back at the tempo it had, not the breakdown's.
        if (frame.Bpm <= 0f || frame.Confidence < LeastConfidence || Unheard > 2 || Locked)
            return;
        var wanted = 60f / frame.Bpm;
        if (period <= 0f || MathF.Abs(wanted - period) >= TempoJump * period)
            period = wanted;
        else
            period += (wanted - period) * (1f - MathF.Exp(-dt / TempoEase));
    }

    private void Start(double beatAt)
    {
        Running = true;
        Unheard = 0;
        nextBeat = beatAt + period;
        while (nextBeat <= now - NudgeSeconds)
            nextBeat += period;
    }

    private void Follow(double beatAt)
    {
        // How far the kick is from the nearest tick, before or after, in beats.
        var ticks = Math.Round((beatAt - nextBeat) / period);
        var error = beatAt - (nextBeat + ticks * period);
        var phase = (float)(error / period);

        for (var i = 0; i < Places; i++)
            places[i] *= PlaceMemory;

        if (MathF.Abs(phase) <= OnGrid)
        {
            var close = MathF.Abs(phase) <= Close;
            nextBeat += (close ? PhaseGain : PhaseGain / 2f) * error;
            if (close)
                period += Math.Clamp(PeriodGain * (float)error, -MostPeriodChange * period, MostPeriodChange * period);
            places[0] += 1f;
            Unheard = 0;
            return;
        }

        var place = ((int)MathF.Round(phase * Places) % Places + Places) % Places;
        places[place] += 1f;
        if (places[place] < PlaceLeast || places[place] < PlaceMajority * places[0])
            return;

        // Most kicks land here now: move the beat here.
        Span<float> moved = stackalloc float[Places];
        for (var i = 0; i < Places; i++)
            moved[(i - place + Places) % Places] = places[i];
        moved.CopyTo(places);
        Start(beatAt);
    }
}
