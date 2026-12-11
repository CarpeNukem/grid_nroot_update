using System;
using System.Diagnostics;

namespace GridNrootUpdate.Stage;

/// <summary>One look at the music, copied out of <see cref="MusicAnalyser"/> for a frame.</summary>
internal sealed class MusicFrame
{
    public const int BandCount = 32, WaveLength = 512;

    /// <summary>The spectrum, 30 Hz to 16 kHz on a log scale, each 0 to 1: rises at once, falls gently.</summary>
    public readonly float[] Bands = new float[BandCount];

    /// <summary>Each band's recent peak, 0 to 1: holds a moment, then sinks.</summary>
    public readonly float[] Peaks = new float[BandCount];

    /// <summary>The last ~45 ms of sound, -1 to 1, started on a rising zero crossing so it stands still.</summary>
    public readonly float[] Wave = new float[WaveLength];

    /// <summary>Loudness, 0 to 1 between the music's own recent quietest and loudest; and the plain level in dBFS.</summary>
    public float Level, LevelDb = -120f;

    /// <summary>Lows (kick, bass), mids (voice, synths) and highs (hats, air), each 0 to 1, smoothed.</summary>
    public float Bass, Mid, High;

    /// <summary>
    /// How full the music is, 0 to 1, slow (seconds): its loudness and its lows against their own loudest of the last
    /// minute or so. Near 1 in a drop, lower in a breakdown or a quiet part; 1 until music has been heard.
    /// </summary>
    public float Energy = 1f;

    /// <summary>
    /// The kick, 0 to 1: the lowest range (under 150 Hz) against its own last few seconds, so it swings from the floor
    /// between kicks to the top on each one. <see cref="Bass"/> barely moves through a beat; this is what pulses.
    /// </summary>
    public float Kick;

    /// <summary>
    /// Kicks counted since listening began (each a sharp rise of <see cref="Kick"/>), and seconds since the last. Truer
    /// to the beat than <see cref="Beats"/>, which off-beat hi-hats can take over.
    /// </summary>
    public int Kicks;
    public float SinceKick = 999f;

    /// <summary>Beats counted since listening began, the tempo (0 while unsure) and how sure, 0 to 1.</summary>
    public int Beats;
    public float Bpm, Confidence;

    /// <summary>Seconds since the last beat (large when none yet).</summary>
    public float SinceBeat = 999f;

    /// <summary>
    /// Whether music came in over the last second: a level that holds between its hits, near the music's own. The
    /// game's footsteps, clicks and calls, with near-silence between, don't count, so the lights rest once the music
    /// stops (the owner: still "blinking to last beat" with no music, 2026-12-10).
    /// </summary>
    public bool Hearing;

    public int SampleRate;

    public void CopyTo(MusicFrame other)
    {
        Array.Copy(Bands, other.Bands, BandCount);
        Array.Copy(Peaks, other.Peaks, BandCount);
        Array.Copy(Wave, other.Wave, WaveLength);
        other.Level = Level;
        other.LevelDb = LevelDb;
        other.Bass = Bass;
        other.Mid = Mid;
        other.High = High;
        other.Energy = Energy;
        other.Kick = Kick;
        other.Kicks = Kicks;
        other.SinceKick = SinceKick;
        other.Beats = Beats;
        other.Bpm = Bpm;
        other.Confidence = Confidence;
        other.SinceBeat = SinceBeat;
        other.Hearing = Hearing;
        other.SampleRate = SampleRate;
    }
}

/// <summary>
/// Turns sound into what a light show can follow: a spectrum, a waveform, bass / mid / high levels, beats and a tempo.
/// Samples come in on the capture thread (<see cref="Push"/>); a frame is read on any other (<see cref="Read"/>).
///
/// Every 512 samples (~86 times a second) it looks at the last 2048 through a Hann window. Levels are measured against
/// the music's own recent loudest, so quiet and loud tracks both fill the display. Beats are sudden rises in the lows
/// (spectral flux over an adaptive threshold); the tempo is the strongest repeat in the last six seconds of those rises.
/// </summary>
internal sealed class MusicAnalyser
{
    private const int Size = 2048, Hop = 512, Ring = 8192;
    private const float LowestHz = 30f, HighestHz = 16000f;

    // The display spans this many dB under the recent loudest, which itself sinks this fast when the music gets quieter.
    // 48 at first, and the bars lived between 40% and 80% of their height (the owner, 2026-12-11: "should we somehow
    // normalize output for visualizers? ... feels very narrow gain window"; measured on three of the arcade's tracks):
    // at 36 they reach down to about 25%, and the highs still show.
    private const float RangeDb = 36f, CeilingFallDbPerSecond = 3f, CeilingFloorDb = -60f;

    // The level against its own recent top and floor, like the kick: against the loudest alone it sat between 82% and
    // 95% of full, as a song's level moves little beside its spectrum. Now about 40% to 95%.
    private const float LevelDriftDbPerSecond = 3f, LevelLeastRangeDb = 9f;

    // Bars and levels fall at most this much (of full height) a second; peak caps hold, then sink.
    private const float BarFall = 1.6f, PeakHold = 0.6f, PeakFall = 0.7f;
    private const float EnvelopeAttack = 0.02f, EnvelopeRelease = 0.25f;

    // The kick's own range: its top sinks and its floor rises this fast, and they stay at least this far apart (so a
    // steady hum doesn't swing it). It rises at once and falls away quickly.
    private const float KickRangeDriftDbPerSecond = 6f, KickLeastRangeDb = 6f, KickAttack = 0.01f, KickRelease = 0.12f;

    // A kick: the kick at KickOnAt or more, having risen KickRiseBy from its lowest since the last one; ready for the
    // next once it falls KickRiseBy from its highest, so fast kicks that never let it settle still count.
    private const float KickOnAt = 0.5f, KickRiseBy = 0.25f;

    // How full the music is (the owner, 2026-12-11, yes to the spotlights and lasers following the music's loudness:
    // "dimmer and calmer in quiet parts, full in the drops"): the level and the lows, each as power over the last
    // EnergySeconds, against their own loudest, which sinks EnergyFallDbPerSecond, across EnergySpanDb. A breakdown loses
    // its kick and bass first, so the lows tell it best. Forgotten after EnergyForgetSeconds without music, so the next
    // song is measured against itself.
    private const float EnergySeconds = 1.5f, EnergyFallDbPerSecond = 0.25f, EnergySpanDb = 12f, EnergyForgetSeconds = 8f;

    // Spectra fall off toward the highs: tilt them up this many dB an octave above 1 kHz (down below) so the highs show.
    private const float TiltDbPerOctave = 3f;

    // Music has a level of its own between its hits (a bass line, pads, the mix); the game's own sounds are hits with a
    // faint room between. So music is heard while the quietest look (with GainDb) of the last QuietWindow seconds is
    // louder than MusicLeastDb, within MusicRangeDb of the music's own (that quietest at its loudest lately), and within
    // SteadyRangeDb of the loudest look of the window. The music's own level sinks MusicFallDbPerSecond while music
    // plays, to follow a quieter song, and MusicForgetDbPerSecond while none does, so music turned down a long way is
    // heard again in a few seconds rather than never (a friend's deck, 2026-12-10: the window's spectrum moved and the
    // stage edge's bars lay still). MusicLeastDb is what keeps a faint room from passing for music between the game's
    // sounds (at -62 the footsteps test blinked all through): music quieter than it needs GainDb, which Stage Control
    // says (TooQuiet).
    // And a look only counts once looks have passed for SustainSeconds on end: a quiet room passes between footsteps,
    // but never for that long, so gain that lifts quiet music (FIT GAIN) doesn't have footsteps flashing the lights.
    private const float QuietWindow = 0.4f, MusicLeastDb = -50f, MusicRangeDb = 24f, MusicFallDbPerSecond = 0.25f,
        MusicForgetDbPerSecond = 2f, SteadyRangeDb = 30f, SustainSeconds = 0.75f;

    /// <summary>
    /// The level (dBFS, with <see cref="GainDb"/>) music should reach for the deck to count it as music: the quietest
    /// between its hits must pass <see cref="MusicLeastDb"/>, which a mix's level about 5 dB over it does (Stage
    /// Control's "too quiet" hint).
    /// </summary>
    public const float MusicLevelDb = MusicLeastDb + 5f;


    // Drums alone fall near silent between their hits, so the test above never passes for them (the owner, 2026-12-11:
    // "if there are only drums in music - it doesn't count as music"; a song's 42 s drum intro at -26 dB went unheard).
    // So a pulse counts too: the onsets repeating at one tempo (60 to 190 BPM) with at least PulseLeast of their
    // variation in that repeat, the tempo agreeing within PulseAgree from one look to the next, hits with a kick's rise
    // (PulseHitLeast, as a beat's) and as loud as PulseLoudDb (with GainDb), and the last PulseRecentRepeats repeats'
    // hardest hits landing where the kicks fall: the window holds TempoSeconds, so without that a song stopped a moment
    // ago passed for a pulse through the game's sounds after it (lights flashing on steps 5 s after the music).
    // But steps are as steady as a drum machine (the game times them by the animation), so a pulse alone is never
    // enough. It counts:
    // - as drums, with hits between the kicks: the highs (hats, claps) rising where the kicks don't, in the same places
    //   each repeat (OffBeatShare of their rises, OffBeatPeak times their average there). A step is one hit, its highs
    //   with its thump. Drums count after PulseStartSeconds of that.
    // - or as the music just heard going on: its tempo (within PulseKeepAgree) PulseMemorySeconds or less after music
    //   last passed one of the tests above, for PulseKeepSeconds. That carries a kick alone, a break or the next song's
    //   intro at much the same tempo.
    private const float PulseLeast = 0.5f, PulseAgree = 0.04f, PulseHitLeast = 0.5f, PulseLoudDb = MusicLeastDb + 10f,
        OffBeatShare = 0.2f, OffBeatPeak = 2.5f, PulseStartSeconds = 2f, PulseRecentRepeats = 2f,
        PulseKeepAgree = 0.06f, PulseMemorySeconds = 20f, PulseKeepSeconds = 1f;
    private const float HatsFromHz = 5000f;

    // Beats: rises at least this many deviations over the last second's average, at most this often.
    private const float BeatDeviations = 1.4f, ShortestBeat = 0.28f;
    private const float TempoSeconds = 6f, TempoEvery = 0.5f, SlowestBpm = 60f, FastestBpm = 190f;

    private readonly object gate = new();
    private readonly MusicFrame published = new();
    private long publishedAt;

    private readonly float[] ring = new float[Ring];
    private long written;
    private int sinceHop, rate;

    private readonly float[] window = new float[Size];
    private readonly float[] re = new float[Size], im = new float[Size];
    private readonly float[] cos = new float[Size / 2], sin = new float[Size / 2];
    private readonly int[] reversed = new int[Size];
    private readonly float amplitudeScale;

    private readonly int[] bandLo = new int[MusicFrame.BandCount], bandHi = new int[MusicFrame.BandCount];
    private readonly float[] bandTilt = new float[MusicFrame.BandCount];
    private readonly float[] bars = new float[MusicFrame.BandCount], peaks = new float[MusicFrame.BandCount];
    private readonly float[] peakHeld = new float[MusicFrame.BandCount];
    private readonly float[] logMagnitude = new float[Size / 2 + 1], lastLogMagnitude = new float[Size / 2 + 1];
    private int bassEnd, midEnd, highEnd, kickEnd;

    private float ceiling = CeilingFloorDb, levelTop = CeilingFloorDb, levelFloor;
    private float bass, mid, high, level, levelDb = -120f;
    private float kick, kickTop = -120f, kickFloor = 0f;
    private float loudPower, lowPower, loudTop = -120f, lowTop = -120f, energy = 1f;
    private bool kickReady = true;
    private float kickLowest = 1f, kickHighest, sinceKick = 999f;
    private int kicks;
    private float heardFor = 999f, musicTop = -120f, musicRun;
    private float[] looks = new float[1];
    private int lookAt;
    // Onset strength, the last second of it for the threshold, the last six seconds for the tempo.
    private float[] onsets = new float[1];
    private long onsetCount;
    private float lastOnset, lastButOneOnset;
    private float sinceBeat = 999f, sinceTempo;
    private int beats;
    private float bpm, confidence;
    private float pulseFor, drumsFor, pulseBpm, pulseLoudest = -120f, pulseLoudestBefore = -120f;
    private float sinceMusic = 999f, musicBpm;
    // The highs' rises (hats, claps), beside the onsets.
    private float[] highOnsets = new float[1];
    private int hatsFrom;
    private readonly float[] tempoGuesses = new float[5];
    private int tempoGuessCount;

    /// <summary>Added to every level before it is measured, in dB: turn up quiet sources, down loud ones.</summary>
    public float GainDb { get; set; }

    public MusicAnalyser()
    {
        var sum = 0.0;
        for (var i = 0; i < Size; i++)
        {
            window[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / (Size - 1));
            sum += window[i];
        }
        // A full-scale sine reads 1: its half-spectrum peak is (window sum) / 2.
        amplitudeScale = (float)(2.0 / sum);

        for (var i = 0; i < Size / 2; i++)
        {
            cos[i] = MathF.Cos(-2f * MathF.PI * i / Size);
            sin[i] = MathF.Sin(-2f * MathF.PI * i / Size);
        }
        var bits = (int)Math.Log2(Size);
        for (var i = 0; i < Size; i++)
        {
            var r = 0;
            for (var b = 0; b < bits; b++)
                r |= ((i >> b) & 1) << (bits - 1 - b);
            reversed[i] = r;
        }
    }

    /// <summary>Forgets everything heard: for a new source.</summary>
    public void Clear()
    {
        lock (gate)
        {
            rate = 0;
            new MusicFrame().CopyTo(published);
            publishedAt = 0;
        }
    }

    /// <summary>Takes mono samples, -1 to 1, at this sample rate. Capture thread.</summary>
    public void Push(ReadOnlySpan<float> samples, int sampleRate)
    {
        // 88.2 kHz and up are averaged down to 44.1 / 48 kHz, so the window keeps its length in time (and its bass).
        var factor = sampleRate >= 88200 ? sampleRate / 44100 : 1;
        if (sampleRate / factor != rate)
            Restart(sampleRate / factor);

        for (var i = 0; i + factor <= samples.Length; i += factor)
        {
            var sample = 0f;
            for (var j = 0; j < factor; j++)
                sample += samples[i + j];
            ring[written++ % Ring] = sample / factor;
            if (++sinceHop < Hop || written < Size)
                continue;
            sinceHop = 0;
            Analyse();
        }
    }

    /// <summary>Copies the latest look into <paramref name="frame"/>, faded when nothing has come in for a moment
    /// (Windows sends nothing at all while the PC is silent).</summary>
    public void Read(MusicFrame frame)
    {
        long at;
        lock (gate)
        {
            published.CopyTo(frame);
            at = publishedAt;
        }

        var stale = at == 0 ? 999f : (float)Stopwatch.GetElapsedTime(at).TotalSeconds;
        frame.SinceBeat += stale;
        frame.SinceKick += stale;
        if (stale <= 0.1f)
            return;

        var keep = Math.Clamp(1f - (stale - 0.1f) * BarFall, 0f, 1f);
        for (var i = 0; i < MusicFrame.BandCount; i++)
        {
            frame.Bands[i] *= keep;
            frame.Peaks[i] *= keep;
        }
        for (var i = 0; i < MusicFrame.WaveLength; i++)
            frame.Wave[i] *= keep;
        frame.Level *= keep;
        frame.Bass *= keep;
        frame.Mid *= keep;
        frame.High *= keep;
        frame.Kick *= keep;
        if (stale > 1f)
            frame.Hearing = false;
    }

    private void Restart(int sampleRate)
    {
        rate = sampleRate;
        written = 0;
        sinceHop = 0;
        Array.Clear(ring);
        Array.Clear(bars);
        Array.Clear(peaks);
        Array.Clear(peakHeld);
        Array.Clear(lastLogMagnitude);
        onsets = new float[(int)(TempoSeconds * rate / Hop) + 8];
        onsetCount = 0;
        lastOnset = lastButOneOnset = 0f;
        ceiling = levelTop = CeilingFloorDb;
        levelFloor = 0f;
        bass = mid = high = level = kick = 0f;
        levelDb = -120f;
        kickTop = -120f;
        kickFloor = 0f;
        loudPower = lowPower = 0f;
        loudTop = lowTop = -120f;
        energy = 1f;
        kickReady = true;
        kickLowest = 1f;
        kickHighest = 0f;
        sinceKick = 999f;
        kicks = 0;
        heardFor = 999f;
        musicTop = -120f;
        musicRun = 0f;
        looks = new float[Math.Max(1, (int)MathF.Ceiling(QuietWindow * rate / Hop))];
        Array.Fill(looks, -120f);
        lookAt = 0;
        sinceBeat = 999f;
        sinceTempo = 0f;
        beats = 0;
        bpm = confidence = 0f;
        tempoGuessCount = 0;
        pulseFor = drumsFor = pulseBpm = 0f;
        pulseLoudest = pulseLoudestBefore = -120f;
        sinceMusic = 999f;
        musicBpm = 0f;
        highOnsets = new float[onsets.Length];

        var binHz = (float)rate / Size;
        for (var band = 0; band < MusicFrame.BandCount; band++)
        {
            var lo = LowestHz * MathF.Pow(HighestHz / LowestHz, (float)band / MusicFrame.BandCount);
            var hi = LowestHz * MathF.Pow(HighestHz / LowestHz, (float)(band + 1) / MusicFrame.BandCount);
            // Each bin belongs to one band (the lowest bands, narrower than a bin, share theirs).
            bandLo[band] = Math.Clamp((int)MathF.Round(lo / binHz), 1, Size / 2);
            bandHi[band] = Math.Clamp((int)MathF.Round(hi / binHz), bandLo[band] + 1, Size / 2 + 1);
            bandTilt[band] = TiltDbPerOctave * MathF.Log2(MathF.Sqrt(lo * hi) / 1000f);
        }
        kickEnd = Bin(150f);
        bassEnd = Bin(250f);
        midEnd = Bin(4000f);
        highEnd = Bin(HighestHz);
        hatsFrom = Bin(HatsFromHz);
    }

    private int Bin(float hz) => Math.Clamp((int)MathF.Round(hz * Size / rate), 1, Size / 2);

    private void Analyse()
    {
        var dt = (float)Hop / rate;

        // The last 2048 samples, windowed, in bit-reversed order for the transform; and this hop's level.
        var start = written - Size;
        var sumSquares = 0f;
        for (var i = 0; i < Size; i++)
        {
            var sample = ring[(start + i) % Ring];
            var at = reversed[i];
            re[at] = sample * window[i];
            im[at] = 0f;
            if (i >= Size - Hop)
                sumSquares += sample * sample;
        }
        Transform();

        var rms = MathF.Sqrt(sumSquares / Hop);
        levelDb = 20f * MathF.Log10(rms + 1e-9f);
        heardFor = HearMusic(dt) ? 0f : heardFor + dt;

        for (var k = 0; k <= Size / 2; k++)
        {
            var magnitude = MathF.Sqrt(re[k] * re[k] + im[k] * im[k]) * amplitudeScale;
            logMagnitude[k] = MathF.Log(1f + 1000f * magnitude);
        }

        // The spectrum: each band's loudest bin, tilted, against the recent loudest band.
        var loudest = -120f;
        Span<float> bandDb = stackalloc float[MusicFrame.BandCount];
        for (var band = 0; band < MusicFrame.BandCount; band++)
        {
            var most = 0f;
            for (var k = bandLo[band]; k < bandHi[band]; k++)
                most = MathF.Max(most, re[k] * re[k] + im[k] * im[k]);
            bandDb[band] = 10f * MathF.Log10(most * amplitudeScale * amplitudeScale + 1e-12f) + bandTilt[band] + GainDb;
            loudest = MathF.Max(loudest, bandDb[band]);
        }
        ceiling = MathF.Max(MathF.Max(loudest, ceiling - CeilingFallDbPerSecond * dt), CeilingFloorDb);

        for (var band = 0; band < MusicFrame.BandCount; band++)
        {
            var value = Normalise(bandDb[band], ceiling);
            bars[band] = value >= bars[band] ? value : MathF.Max(value, bars[band] - BarFall * dt);
            if (bars[band] >= peaks[band])
            {
                peaks[band] = bars[band];
                peakHeld[band] = 0f;
            }
            else if ((peakHeld[band] += dt) > PeakHold)
                peaks[band] = MathF.Max(bars[band], peaks[band] - PeakFall * dt);
        }

        // Lows, mids and highs: mean power in each, against the same ceiling, smoothed.
        bass = Follow(bass, Normalise(PowerDb(1, bassEnd), ceiling), dt);
        mid = Follow(mid, Normalise(PowerDb(bassEnd, midEnd), ceiling), dt);
        high = Follow(high, Normalise(PowerDb(midEnd, highEnd), ceiling), dt);

        // The kick against its own recent top and floor.
        var kickDb = PowerDb(1, kickEnd);
        kickTop = MathF.Max(kickDb, kickTop - KickRangeDriftDbPerSecond * dt);
        kickFloor = MathF.Min(kickDb, kickFloor + KickRangeDriftDbPerSecond * dt);
        var kickRange = MathF.Max(kickTop - kickFloor, KickLeastRangeDb);
        var kickTarget = heardFor < 0.5f ? Math.Clamp((kickDb - (kickTop - kickRange)) / kickRange, 0f, 1f) : 0f;
        kick += (kickTarget - kick) * (1f - MathF.Exp(-dt / (kickTarget > kick ? KickAttack : KickRelease)));
        CountKick(dt);

        var leveled = levelDb + GainDb;
        levelTop = MathF.Max(MathF.Max(leveled, levelTop - LevelDriftDbPerSecond * dt), CeilingFloorDb);
        levelFloor = MathF.Min(leveled, levelFloor + LevelDriftDbPerSecond * dt);
        var levelRange = MathF.Max(levelTop - levelFloor, LevelLeastRangeDb);
        level = Follow(level, Math.Clamp((leveled - (levelTop - levelRange)) / levelRange, 0f, 1f), dt);

        // How full: slow power, against its own loudest while music is heard.
        var smooth = 1f - MathF.Exp(-dt / EnergySeconds);
        loudPower += (rms * rms - loudPower) * smooth;
        lowPower += (PowerOf(1, bassEnd) - lowPower) * smooth;
        if (heardFor < 0.5f)
        {
            var loudDb = 10f * MathF.Log10(loudPower + 1e-12f);
            var lowDb = 10f * MathF.Log10(lowPower + 1e-12f);
            loudTop = MathF.Max(loudDb, loudTop - EnergyFallDbPerSecond * dt);
            lowTop = MathF.Max(lowDb, lowTop - EnergyFallDbPerSecond * dt);
            energy = 0.4f * Math.Clamp((loudDb - (loudTop - EnergySpanDb)) / EnergySpanDb, 0f, 1f)
                + 0.6f * Math.Clamp((lowDb - (lowTop - EnergySpanDb)) / EnergySpanDb, 0f, 1f);
        }
        else if (heardFor > EnergyForgetSeconds)
        {
            loudTop = lowTop = -120f;
            energy = 1f;
        }

        Beat(dt);
        Array.Copy(logMagnitude, lastLogMagnitude, logMagnitude.Length);
        Publish();
    }

    /// <summary>Whether this look is music, against the last <see cref="QuietWindow"/> seconds of looks.</summary>
    private bool HearMusic(float dt)
    {
        looks[lookAt++ % looks.Length] = levelDb + GainDb;
        float quietest = 0f, loudest = -120f;
        foreach (var look in looks)
        {
            quietest = MathF.Min(quietest, look);
            loudest = MathF.Max(loudest, look);
        }
        pulseLoudest = MathF.Max(pulseLoudest, levelDb + GainDb);
        var steady = quietest > MusicLeastDb && quietest > musicTop - MusicRangeDb && quietest > loudest - SteadyRangeDb;
        // Or drums; or the music just heard going on at its own tempo.
        steady |= drumsFor >= PulseStartSeconds;
        sinceMusic = steady ? 0f : sinceMusic + dt;
        steady |= pulseFor >= PulseKeepSeconds && sinceMusic <= PulseMemorySeconds && Agrees(pulseBpm, musicBpm, PulseKeepAgree);
        // Steady looks fill it, the others drain it twice as fast (a room passes well under half the time between
        // footsteps; music near the floor, which dips under it now and then, most of the time); topped at a little
        // over SustainSeconds so it drains soon after the music stops.
        musicRun = steady ? MathF.Min(musicRun + dt, SustainSeconds + 0.5f) : MathF.Max(0f, musicRun - 2f * dt);
        var music = musicRun >= SustainSeconds;
        musicTop = music
            ? MathF.Max(quietest, musicTop - MusicFallDbPerSecond * dt)
            : MathF.Max(-120f, musicTop - MusicForgetDbPerSecond * dt);
        return music;
    }

    private float PowerDb(int from, int to) => 10f * MathF.Log10(PowerOf(from, to) + 1e-12f) + GainDb;

    /// <summary>The mean power of these bins, full scale 1, before <see cref="GainDb"/>.</summary>
    private float PowerOf(int from, int to)
    {
        var power = 0f;
        for (var k = from; k < to; k++)
            power += re[k] * re[k] + im[k] * im[k];
        return power / Math.Max(1, to - from) * amplitudeScale * amplitudeScale;
    }

    private static float Normalise(float db, float top) => Math.Clamp((db - (top - RangeDb)) / RangeDb, 0f, 1f);

    private static float Follow(float current, float target, float dt)
    {
        var time = target > current ? EnvelopeAttack : EnvelopeRelease;
        return current + (target - current) * (1f - MathF.Exp(-dt / time));
    }

    private void CountKick(float dt)
    {
        sinceKick += dt;
        if (kickReady)
        {
            kickLowest = MathF.Min(kickLowest, kick);
            if (kick >= KickOnAt && kick - kickLowest >= KickRiseBy)
            {
                kickReady = false;
                kickHighest = kick;
                kicks++;
                sinceKick = 0f;
            }
        }
        else
        {
            kickHighest = MathF.Max(kickHighest, kick);
            if (kick <= kickHighest - KickRiseBy)
            {
                kickReady = true;
                kickLowest = kick;
            }
        }
    }

    private void Beat(float dt)
    {
        // Onset strength: how much the kick range rose since the last look, plus a little of everything else rising.
        var kick = 0f;
        var all = 0f;
        for (var k = 1; k < highEnd; k++)
        {
            var rise = MathF.Max(0f, logMagnitude[k] - lastLogMagnitude[k]);
            if (k < kickEnd)
                kick += rise;
            else
                all += rise;
        }
        var onset = kick + 0.03f * all;
        var highs = 0f;
        for (var k = hatsFrom; k < highEnd; k++)
            highs += MathF.Max(0f, logMagnitude[k] - lastLogMagnitude[k]);
        highOnsets[onsetCount % highOnsets.Length] = highs;
        onsets[onsetCount++ % onsets.Length] = onset;

        // A beat is the last look's onset, if it stood out over the last second's and was a local peak.
        var second = (int)Math.Min(onsetCount, rate / Hop);
        float sum = 0f, sumSquares = 0f;
        for (var i = 1; i <= second; i++)
        {
            var o = onsets[(onsetCount - i) % onsets.Length];
            sum += o;
            sumSquares += o * o;
        }
        var mean = sum / second;
        var deviation = MathF.Sqrt(MathF.Max(0f, sumSquares / second - mean * mean));
        // Once the tempo is known, nothing closer than 60% of a beat counts: off-beat hats and snares aren't beats.
        sinceBeat += dt;
        var shortestBeat = bpm > 0f && confidence > 0.3f ? MathF.Max(ShortestBeat, 0.6f * 60f / bpm) : ShortestBeat;
        if (lastOnset > lastButOneOnset && lastOnset >= onset && lastOnset > mean + BeatDeviations * deviation &&
            lastOnset > 0.5f && heardFor < 0.5f && sinceBeat >= shortestBeat)
        {
            beats++;
            sinceBeat = dt;
        }
        lastButOneOnset = lastOnset;
        lastOnset = onset;

        if ((sinceTempo += dt) >= TempoEvery)
        {
            sinceTempo = 0f;
            Tempo();
        }
    }

    private static bool Agrees(float a, float b, float within = PulseAgree)
        => a > 0f && b > 0f && MathF.Abs(a - b) <= within * MathF.Max(a, b);

    private void Tempo()
    {
        var (found, strength, hit, offBeat, onTime) = Periodicity();

        // The pulse, heard or not: how long the onsets have kept one tempo, strongly, with loud kicks; and how long
        // with hits between the kicks as well.
        var loud = MathF.Max(pulseLoudest, pulseLoudestBefore) >= PulseLoudDb;
        pulseLoudestBefore = pulseLoudest;
        pulseLoudest = -120f;
        var pulse = found > 0f && strength >= PulseLeast && hit >= PulseHitLeast && onTime && loud && Agrees(found, pulseBpm);
        pulseFor = pulse ? pulseFor + TempoEvery : 0f;
        drumsFor = pulse && offBeat ? drumsFor + TempoEvery : 0f;
        pulseBpm = found;
        // The tempo music had: while music is heard, and through the moment it stops.
        if (heardFor < 0.5f && found > 0f)
            musicBpm = found;

        if (found <= 0f || heardFor > 1f)
        {
            confidence *= 0.8f;
            if (heardFor > 3f)
                bpm = 0f;
            return;
        }

        tempoGuesses[tempoGuessCount++ % tempoGuesses.Length] = found;
        var guesses = Math.Min(tempoGuessCount, tempoGuesses.Length);
        Span<float> sorted = stackalloc float[guesses];
        tempoGuesses.AsSpan(0, guesses).CopyTo(sorted);
        sorted.Sort();
        bpm = sorted[guesses / 2];
        confidence = strength;
    }

    /// <summary>
    /// The tempo the last <see cref="TempoSeconds"/> of onsets repeat at (folded into 80 to 170 BPM; 0 for none), how
    /// strongly (0 to 1: the share of their variation that repeats), and how hard a typical hit rises.
    /// </summary>
    private (float Found, float Strength, float Hit, bool OffBeat, bool OnTime) Periodicity()
    {
        var framesPerSecond = (float)rate / Hop;
        var count = (int)Math.Min(onsetCount, (long)(TempoSeconds * framesPerSecond));
        var shortest = (int)MathF.Floor(60f * framesPerSecond / FastestBpm);
        var longest = (int)MathF.Ceiling(60f * framesPerSecond / SlowestBpm);
        if (count < longest * 3)
            return default;

        Span<float> envelope = stackalloc float[count];
        var mean = 0f;
        for (var i = 0; i < count; i++)
        {
            envelope[i] = onsets[(onsetCount - count + i) % onsets.Length];
            mean += envelope[i];
        }
        mean /= count;
        var energy = 0f;
        for (var i = 0; i < count; i++)
        {
            envelope[i] -= mean;
            energy += envelope[i] * envelope[i];
        }
        if (energy <= 1e-6f)
            return default;

        Span<float> correlation = stackalloc float[longest + 2];
        var best = -1;
        var bestScore = 0f;
        for (var lag = shortest - 1; lag <= longest + 1; lag++)
        {
            var c = 0f;
            for (var i = lag; i < count; i++)
                c += envelope[i] * envelope[i - lag];
            correlation[lag] = c / (count - lag);
            if (lag < shortest || lag > longest)
                continue;

            // Prefer tempos near 120: the same groove also repeats at half and double speed.
            var guess = 60f * framesPerSecond / lag;
            var octaves = MathF.Log2(guess / 120f) / 0.7f;
            var score = correlation[lag] * MathF.Exp(-0.5f * octaves * octaves);
            if (score > bestScore)
            {
                bestScore = score;
                best = lag;
            }
        }
        if (best < 0)
            return default;

        // Between whole lags: fit a parabola through the best and its neighbours.
        var (left, middle, right) = (correlation[best - 1], correlation[best], correlation[best + 1]);
        var curve = left - 2f * middle + right;
        var offset = curve < 0f ? Math.Clamp(0.5f * (left - right) / curve, -0.5f, 0.5f) : 0f;
        var found = 60f * framesPerSecond / (best + offset);
        while (found < 80f)
            found *= 2f;
        while (found > 170f)
            found /= 2f;

        // A typical hit: the strongest onset in each repeat, on average (before the mean came off).
        var hits = 0f;
        var repeats = 0;
        for (var from = 0; from + best <= count; from += best, repeats++)
        {
            var most = 0f;
            for (var i = from; i < from + best; i++)
                most = MathF.Max(most, envelope[i]);
            hits += most + mean;
        }
        var (offBeat, onTime) = Fold(envelope, mean, count, best, best + offset);
        return (found, Math.Clamp(middle / (energy / count), 0f, 1f), repeats > 0 ? hits / repeats : 0f, offBeat, onTime);
    }

    /// <summary>
    /// The onsets laid over one repeat (<paramref name="exact"/> frames long, in <paramref name="period"/> places):
    /// whether the highs hit between the kicks, in the same places each repeat (drums' hats and claps, which a step,
    /// one hit, hasn't), and whether the last repeats' hardest hits, loud as a beat's, land where the kicks fall.
    /// </summary>
    private (bool OffBeat, bool OnTime) Fold(ReadOnlySpan<float> envelope, float mean, int count, int period, float exact)
    {
        Span<float> lows = stackalloc float[period];
        Span<float> highs = stackalloc float[period];
        for (var i = 0; i < count; i++)
        {
            // By the repeat's own length, not the whole frames nearest it, or the hits drift across the places.
            var at = Math.Min(period - 1, (int)(i % exact / exact * period));
            lows[at] += envelope[i];
            highs[at] += highOnsets[(onsetCount - count + i) % highOnsets.Length];
        }

        float lowMost = float.MinValue, lowSum = 0f, highSum = 0f;
        for (var i = 0; i < period; i++)
        {
            lowMost = MathF.Max(lowMost, lows[i]);
            lowSum += lows[i];
            highSum += highs[i];
        }
        // Where the kicks fall: within two frames of the lows' rises (above their average, by a third of the way to the top).
        var lowMean = lowSum / period;
        var kickAt = lowMean + (lowMost - lowMean) / 3f;
        Span<bool> nearKick = stackalloc bool[period];
        for (var i = 0; i < period; i++)
            for (var d = -2; d <= 2 && !nearKick[i]; d++)
                nearKick[i] = lows[(i + d + period) % period] >= kickAt;

        float off = 0f, offMost = 0f;
        for (var i = 0; i < period; i++)
        {
            if (nearKick[i])
                continue;
            off += highs[i];
            offMost = MathF.Max(offMost, highs[i]);
        }
        var offBeat = highSum > 1e-4f && off >= OffBeatShare * highSum && offMost >= OffBeatPeak * highSum / period;

        // The last repeats, one by one from the newest: each one's hardest hit (with the mean back on) where a kick falls.
        var onTime = true;
        for (var r = 0; r < (int)PulseRecentRepeats && onTime; r++)
        {
            var to = count - (int)MathF.Round(r * exact);
            var from = Math.Max(0, count - (int)MathF.Round((r + 1) * exact));
            if (to - from < 2)
                return (offBeat, false);
            var hardest = from;
            for (var i = from; i < to; i++)
                if (envelope[i] > envelope[hardest])
                    hardest = i;
            onTime = envelope[hardest] + mean >= PulseHitLeast
                && nearKick[Math.Min(period - 1, (int)(hardest % exact / exact * period))];
        }
        return (offBeat, onTime);
    }

    private void Transform()
    {
        for (var length = 2; length <= Size; length <<= 1)
        {
            var half = length >> 1;
            var step = Size / length;
            for (var at = 0; at < Size; at += length)
            {
                for (var j = 0; j < half; j++)
                {
                    float wr = cos[j * step], wi = sin[j * step];
                    int a = at + j, b = a + half;
                    var tr = re[b] * wr - im[b] * wi;
                    var ti = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }

    private void Publish()
    {
        lock (gate)
        {
            Array.Copy(bars, published.Bands, MusicFrame.BandCount);
            Array.Copy(peaks, published.Peaks, MusicFrame.BandCount);

            // The scope: 4 samples a point, from a rising zero crossing in the first quarter, so the shape stands still.
            const int step = 4, span = MusicFrame.WaveLength * step;
            var from = Math.Max(0, written - span - Size / 4);
            var trigger = 0;
            for (var i = 1; i < Size / 4; i++)
            {
                if (ring[(from + i - 1) % Ring] < 0f && ring[(from + i) % Ring] >= 0f)
                {
                    trigger = i;
                    break;
                }
            }
            for (var i = 0; i < MusicFrame.WaveLength; i++)
                published.Wave[i] = ring[(from + trigger + i * step) % Ring];

            published.Level = level;
            published.LevelDb = levelDb;
            published.Bass = bass;
            published.Mid = mid;
            published.High = high;
        published.Energy = energy;
            published.Kick = kick;
            published.Kicks = kicks;
            published.SinceKick = sinceKick;
            published.Beats = beats;
            published.Bpm = bpm;
            published.Confidence = confidence;
            published.SinceBeat = sinceBeat;
            published.Hearing = heardFor < 1f;
            published.SampleRate = rate;
            publishedAt = Stopwatch.GetTimestamp();
        }
    }
}
