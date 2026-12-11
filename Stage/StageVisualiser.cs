using System;
using System.Collections.Generic;
using System.Numerics;

namespace GridNrootUpdate.Stage;

/// <summary>How the stage light follows the music.</summary>
internal enum LightReaction
{
    /// <summary>No music: a slow trip through the Grid's colours at full brightness.</summary>
    ColourCycle,

    /// <summary>The colours still cycle; the light flashes with the music.</summary>
    BassPulse,

    /// <summary>
    /// The colour is the music's balance (in the Grid's colours bass magenta, mids violet, highs cyan); the light flashes
    /// with the music. A palette of more than three colours lends it three at a time, one further along every bar.
    /// </summary>
    MusicColour,

    /// <summary>A new colour every bar (four beats), crossfaded; the light flashes with the music.</summary>
    ColourEveryBar,
}

/// <summary>What sets the light flashing.</summary>
internal enum FlashTrigger
{
    /// <summary>Every kick drum as it is heard: follows fills and off-beat kicks, stops when the drums do.</summary>
    Kick,

    /// <summary>The beat, kept by <see cref="BeatClock"/>: on time, steady, and on through a breakdown.</summary>
    Beat,
}

/// <summary>
/// The visualiser: turns <see cref="MusicAnalyser"/>'s look at the music into the stage light's colour and brightness,
/// once a frame.
///
/// On the music it blinks: each kick, or each beat, switches the light full on at once for <see cref="FlashSeconds"/>,
/// then it drops to what <see cref="Depth"/> leaves over <see cref="FadeSeconds"/>, in a straight line. The owner
/// asked for that over the smooth swell it had at first ("for visibility it should not smoothly transition but almost
/// blink on/off", 2026-12-08); a longer fade brings the swell back. Kicks are counted by the analyser.
///
/// It still never strobes: it flashes at most three times a second however busy the drums, the line photosensitivity
/// guidance draws (170 BPM is 2.8). With nothing heard, or no flash for two seconds (a breakdown, on the kick), it rises
/// back to full over a second rather than sitting dark. Colours change by crossfades of 0.3 s.
/// </summary>
internal sealed class StageVisualiser
{
    public const float MostDepth = 1f, LeastFlashSeconds = 0.03f, MostFlashSeconds = 0.3f, MostFadeSeconds = 0.4f;

    // The slow trip spends this long on each of a palette's colours (the Grid's three: 12 s round, as at first).
    private const float SecondsPerColour = 4f, ColourTime = 0.3f;

    // Flashes no closer together than this.
    private const float ShortestBlink = 1f / 3f;

    // With nothing heard, or no flash for Breakdown seconds, it rises back to full over SlowRise seconds.
    private const float Breakdown = 2f, SlowRise = 1f;

    // Grid cyan, magenta and violet.
    public static readonly Vector3[] Colours = [new(0f, 0.9f, 1f), new(1f, 0.1f, 0.75f), new(0.55f, 0.2f, 1f)];

    private readonly MusicAnalyser analyser;
    private readonly MusicFrame frame = new();
    private readonly DateTime started = DateTime.UtcNow;

    // Each palette asked for, its colour eased towards what it wants, and the clock when it was last eased.
    private readonly Dictionary<Vector3[], (Vector3 Colour, double At)> eased = new(ReferenceEqualityComparer.Instance);
    private float brightness = 1f;
    private Vector3 colour = Colours[0];
    private int barColour, beatsInBar, lastBeats = -1, lastKicks = -1;
    private bool beatCounts = true, kickCounts = true;
    private float sinceFlash = 999f, bass, mid, high;
    private double clock, cycleAt;

    public StageVisualiser(MusicAnalyser analyser) => this.analyser = analyser;

    /// <summary>The show's colours: its palette and each group's (the owner, 2026-12-11).</summary>
    public StageColours Scheme { get; } = new();

    /// <summary>What it reads the music from, for others that show the music as it is (the stage edge's spectrum).</summary>
    public MusicAnalyser Analyser => analyser;

    public LightReaction Reaction { get; set; } = LightReaction.BassPulse;

    public FlashTrigger FlashOn { get; set; } = FlashTrigger.Beat;

    /// <summary>
    /// Half time: every other beat counts, and every other flash fires, so everything on the beat goes half as fast
    /// (the owner, 2026-12-11: "maybe we need 'half-beat' option so effects will be slower").
    /// </summary>
    public bool HalfTime { get; set; }

    /// <summary>Keeps the beat whichever sets the light flashing, so switching to it is instant.</summary>
    public BeatClock Clock { get; } = new();

    /// <summary>How far the light drops between flashes, 0 to 1 (1: right out). "Almost" on and off by default.</summary>
    public float Depth { get; set; } = 0.9f;

    /// <summary>How long a flash holds the light full on, in seconds.</summary>
    public float FlashSeconds { get; set; } = 0.1f;

    /// <summary>How long it takes to drop after the flash, in seconds, 0 to <see cref="MostFadeSeconds"/>.</summary>
    public float FadeSeconds { get; set; } = 0.05f;

    /// <summary>Whether the light is flashing this frame, for the window and the tests.</summary>
    public bool Flashing { get; private set; }

    /// <summary>Whether a beat fell this frame: the clock's tick on the beat, a beat heard on the kick.</summary>
    public bool Beat { get; private set; }

    /// <summary>Whether the light rests at full this frame (no music, steady colours, or no flash for a while), rather than flashing.</summary>
    public bool Resting { get; private set; } = true;

    /// <summary>Whether the music is heard this frame (see <see cref="MusicFrame.Hearing"/>).</summary>
    public bool Hearing { get; private set; }

    /// <summary>The music's loudness this frame, 0 to 1 between its own recent quietest and loudest (see <see cref="MusicFrame.Level"/>).</summary>
    public float Level { get; private set; }

    /// <summary>The music's plain level this frame, in dBFS (see <see cref="MusicFrame.LevelDb"/>).</summary>
    public float LevelDb { get; private set; } = -120f;

    /// <summary>How full the music is now, 0 to 1 (see <see cref="MusicFrame.Energy"/>); 1 while none is heard.</summary>
    public float Energy { get; private set; } = 1f;

    /// <summary>The brightness the light drops to between flashes, 0 to 1 of full.</summary>
    public float Floor => 1f - Math.Clamp(Depth, 0f, MostDepth);

    public string Describe() => Reaction == LightReaction.ColourCycle
        ? "cycling colours"
        : (Reaction switch
          {
              LightReaction.BassPulse => "cycling colours",
              LightReaction.MusicColour => "coloured by the music",
              _ => "a new colour every bar",
          }) + (FlashOn == FlashTrigger.Kick ? ", flashing on the kick" : ", flashing on the beat");

    /// <summary>Forgets the beat: for a new source.</summary>
    public void Reset()
    {
        Clock.Reset();
        lastBeats = lastKicks = -1;
    }

    /// <summary>This frame's colour (0 to 1 a channel) and brightness (0 to 1, of the light's full).</summary>
    public (Vector3 Colour, float Brightness) Next(float dt)
    {
        analyser.Read(frame);

        // Both kept every frame, whichever is in use.
        var kick = lastKicks >= 0 && frame.Kicks > lastKicks;
        lastKicks = frame.Kicks;
        var tick = Clock.Step(dt, frame);
        var heardBeat = lastBeats >= 0 && frame.Beats > lastBeats;
        lastBeats = frame.Beats;

        var onBeat = FlashOn == FlashTrigger.Beat;

        // Bars: counted in the clock's ticks on the beat, in beats heard on the kick. In half time every other one.
        var beat = onBeat ? tick : heardBeat;
        if (beat)
            beatCounts = !HalfTime || !beatCounts;
        Beat = beat && beatCounts;
        if (Beat)
            beatsInBar++;
        if (kick)
            kickCounts = !HalfTime || !kickCounts;

        sinceFlash += dt;
        if ((onBeat ? Beat : kick && kickCounts) && sinceFlash >= ShortestBlink)
            sinceFlash = 0f;
        Flashing = sinceFlash < Math.Clamp(FlashSeconds, LeastFlashSeconds, MostFlashSeconds);

        // What every palette's colour follows this frame: where the slow trip is, the music's balance, the bar.
        clock += dt;
        cycleAt = (DateTime.UtcNow - started).TotalSeconds / SecondsPerColour;
        (bass, mid, high) = (frame.Bass, frame.Mid, frame.High);
        // Bars are counted whatever the colours do: the music's colours move along a long palette by them too.
        if (beatsInBar >= 4)
        {
            beatsInBar = 0;
            barColour++;
        }

        Hearing = frame.Hearing;
        Level = frame.Level;
        LevelDb = frame.LevelDb;
        Energy = frame.Hearing ? Math.Clamp(frame.Energy, 0f, 1f) : 1f;
        var resting = Reaction == LightReaction.ColourCycle || !frame.Hearing || sinceFlash > Breakdown * (HalfTime ? 2f : 1f);
        Resting = resting;
        var wanted = resting || Flashing ? 1f : 1f - Math.Clamp(Depth, 0f, MostDepth);
        if (wanted >= brightness)
        {
            // Up at once on a flash; slowly when coming back to rest.
            brightness = Flashing ? wanted : MathF.Min(wanted, brightness + dt / SlowRise);
        }
        else
        {
            var fade = Math.Clamp(FadeSeconds, 0f, MostFadeSeconds);
            brightness = fade <= 0f ? wanted : MathF.Max(wanted, brightness - dt / fade);
        }

        colour = ColourOf(Scheme.ShowColours);
        return (colour, brightness);
    }

    /// <summary>
    /// This frame's colour from a palette, as the show's moves through its own: the slow trip, the music's balance (bass
    /// the second colour, mids the third, highs the first) or a colour a bar, crossfaded. Any palette, any number of
    /// times a frame; each is eased on its own.
    /// </summary>
    public Vector3 ColourOf(Vector3[] palette)
    {
        if (palette.Length == 0)
            return Vector3.One;
        if (!eased.TryGetValue(palette, out var was))
        {
            var first = Wanted(palette, palette[0]);
            eased[palette] = (first, clock);
            return first;
        }
        if (was.At == clock)
            return was.Colour;
        var since = (float)Math.Clamp(clock - was.At, 0.0, 0.25);
        // Round the colour wheel, so going from one colour to the next never passes through a pale one.
        var now = StagePalettes.Blend(was.Colour, Wanted(palette, was.Colour), 1f - MathF.Exp(-since / ColourTime));
        eased[palette] = (now, clock);
        return now;
    }

    private Vector3 Wanted(Vector3[] palette, Vector3 was)
    {
        var n = palette.Length;
        switch (Reaction)
        {
            case LightReaction.MusicColour:
                // The highs' colour, the bass's and the mids', the palette's first three; a longer palette's three move
                // one along every bar. Only the first three, mixed as light, held Rainbow on its red, orange and yellow:
                // orange, all night (the owner, 2026-12-11: "for rainbow they are just orange").
                var first = n > 3 ? barColour % n : 0;
                var total = bass + mid + high;
                if (total <= 0.05f)
                    return was;
                var low = StagePalettes.Blend(palette[(first + 1) % n], palette[(first + 2) % n], mid / MathF.Max(bass + mid, 1e-4f));
                return StagePalettes.Blend(low, palette[first], high / total);
            case LightReaction.ColourEveryBar:
                return palette[barColour % n];
            default:
                return Cycle(palette);
        }
    }

    /// <summary>The slow trip through a palette's colours, easing out of one and into the next.</summary>
    private Vector3 Cycle(Vector3[] palette)
    {
        var n = palette.Length;
        var at = (float)(cycleAt % n);
        var from = (int)at % n;
        var ease = (1f - MathF.Cos((at - MathF.Floor(at)) * MathF.PI)) / 2f;
        return StagePalettes.Blend(palette[from], palette[(from + 1) % n], ease);
    }
}
