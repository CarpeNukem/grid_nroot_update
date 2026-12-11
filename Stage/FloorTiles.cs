using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace GridNrootUpdate.Stage;

/// <summary>What the dance floor's tiles do on the beat (the owner, 2026-12-11, of tiles changing colour on beats: "Yes, build it").</summary>
internal enum FloorPattern
{
    /// <summary>The venue's own light film, untouched.</summary>
    Venue,

    /// <summary>Square rings out from the stage, one ring a step.</summary>
    Ripple,

    /// <summary>Round rings out from the DJ.</summary>
    Rings,

    /// <summary>A beam of tiles sweeping round the DJ, across the floor and back.</summary>
    Sweep,

    /// <summary>Rows marching across the floor.</summary>
    Rows,

    /// <summary>Two halves, swapped each step.</summary>
    Chequer,

    /// <summary>Every tile one of the palette's colours, picked again each step; a quarter dark.</summary>
    Disco,

    /// <summary>Rings lit out from the stage as far as the music is loud.</summary>
    Meter,
}

/// <summary>A deck's own test picture on the floor, to check the map in game.</summary>
internal enum FloorProbe
{
    None,

    /// <summary>The main floor in front of the stage red, the rest blue (the VFX project's check).</summary>
    Strips,

    /// <summary>The rings out from the stage in the rainbow's colours, red touching the stage.</summary>
    Rings,
}

/// <summary>One light tile: its column of the film, and the groups the patterns use (the VFX project's stage_floor_tiles.json).</summary>
internal readonly record struct FloorTile(int Column, int I, int J, string Strip, int RingStage, int RingDj, float Turn, int Chequer, int Rank, float X = 0f, float Z = 0f);

/// <summary>
/// The venue dance floor's 333 light tiles. Every tile reads its own column of the floor's light film, so a picture one
/// row high in its place lights each tile on its own: texel c lights the tile whose column is c. The tile's light is
/// the colour table's glow x 0.083 x picture squared, so a picture holds the square root of the light wanted; 1 is the
/// venue's brightest. Pure, so the tests can run it.
/// </summary>
internal sealed class FloorTiles
{
    /// <summary>The picture's width: one texel a tile, the venue's dark past the tiles.</summary>
    public const int FilmWidth = 1024;

    /// <summary>
    /// The venue's own film, off and on. A dark tile keeps the venue's dark: black glass, but not black (the owner: "black
    /// glass tiles can be LIIITTLE non-black").
    /// </summary>
    public static readonly Vector3 VenueOff = new(0.141f, 0.196f, 0.184f), VenueOn = new(0.873f, 1f, 0.94f);

    // A ripple sends a wave out every RipplePeriod steps, the ring behind it at Tail; rows march RowsApart apart; the
    // sweep's beam crosses SweepSectors sectors and back. A quarter of the disco tiles rest dark.
    private const int RipplePeriod = 6, RowsApart = 4, SweepSectors = 9, DiscoDarkOneIn = 4;
    private const float Tail = 0.3f;

    // The chequer's squares are ChequerTiles tiles a side, its halves swap every ChequerSteps steps (a bar), and the
    // resting half keeps ChequerRest of the light (the owner, 2026-12-11: a tile a square swapping every beat made them
    // "dizzy... too fast and too small squares").
    private const int ChequerTiles = 3, ChequerSteps = 4;
    private const float ChequerRest = 0.15f;

    // The most light a picture asks for: dark saturated colours get up to half again, as the effects do.
    private const float MostLight = 1.5f;

    private readonly int mostRingStage, mostRingDj;
    private readonly float leastTurn, mostTurn;

    private FloorTiles(FloorTile[] tiles)
    {
        Tiles = tiles;
        leastTurn = float.MaxValue;
        mostTurn = float.MinValue;
        foreach (var tile in tiles)
        {
            mostRingStage = Math.Max(mostRingStage, tile.RingStage);
            mostRingDj = Math.Max(mostRingDj, tile.RingDj);
            leastTurn = MathF.Min(leastTurn, tile.Turn);
            mostTurn = MathF.Max(mostTurn, tile.Turn);
        }
    }

    public FloorTile[] Tiles { get; }

    /// <summary>A tile's width (yalms), as the venue's floor lays them.</summary>
    public const float TileSize = 1.3333f;

    /// <summary>The map from the VFX project's stage_floor_tiles.json; throws on one the deck can't use.</summary>
    public static FloorTiles Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var tiles = new List<FloorTile>();
        var columns = new HashSet<int>();
        foreach (var tile in document.RootElement.GetProperty("tiles").EnumerateArray())
        {
            var column = tile.GetProperty("column").GetInt32();
            if (column is < 0 or >= FilmWidth || !columns.Add(column))
                throw new FormatException($"tile column {column} is out of the film or twice in the map.");
            // Degrees round the DJ from the west (the main floor's middle), -180 to 180: the main floor runs from
            // about -65 to 65, the side strips beyond, and the strip behind the stage at the ends.
            var angle = tile.GetProperty("angle_dj").GetSingle();
            var turn = ((angle - 270f) % 360f + 540f) % 360f - 180f;
            tiles.Add(new FloorTile(
                column,
                tile.GetProperty("i").GetInt32(),
                tile.GetProperty("j").GetInt32(),
                tile.GetProperty("strip").GetString() ?? string.Empty,
                tile.GetProperty("ring_stage").GetInt32(),
                tile.GetProperty("ring_dj").GetInt32(),
                turn,
                tile.GetProperty("chequer").GetInt32(),
                tile.GetProperty("rank").GetInt32(),
                tile.TryGetProperty("x", out var x) ? x.GetSingle() : 0f,
                tile.TryGetProperty("z", out var z) ? z.GetSingle() : 0f));
        }

        if (tiles.Count == 0)
            throw new FormatException("the map has no tiles.");
        return new FloorTiles([.. tiles]);
    }

    public static string Name(FloorPattern pattern) => pattern switch
    {
        FloorPattern.Venue => "The venue's own",
        FloorPattern.Ripple => "Ripple from the stage",
        FloorPattern.Rings => "Rings round the DJ",
        FloorPattern.Sweep => "Sweep",
        FloorPattern.Rows => "Marching rows",
        FloorPattern.Chequer => "Chequer",
        FloorPattern.Disco => "Disco",
        _ => "Meter",
    };

    public static string About(FloorPattern pattern) => pattern switch
    {
        FloorPattern.Venue => "The floor's own lights, as the venue made them.",
        FloorPattern.Ripple => "Waves of light rolling out from the stage, each in the palette's next colour.",
        FloorPattern.Rings => "Round rings spreading out from the DJ.",
        FloorPattern.Sweep => "A beam of tiles sweeping round the DJ, across the floor and back.",
        FloorPattern.Rows => "Rows of light marching across the floor.",
        FloorPattern.Chequer => "A chequerboard of big squares, its halves taking turns once a bar.",
        FloorPattern.Disco => "Every tile a colour of the palette, picked again each beat; some rest dark.",
        _ => "Rings of light running out from the stage and back, one a beat: the louder the music, the further they reach.",
    };

    /// <summary>The rings out from the stage: the meter lights 1 to this many.</summary>
    public int Rings => mostRingStage + 1;

    /// <summary>
    /// The picture for one step of a pattern, into <paramref name="picture"/> (<see cref="FilmWidth"/> long). A tile's
    /// light depends on the step alone (and the meter on the rings it lights, <see cref="FloorMeter"/>, set each step), so
    /// each changes at most once a step.
    /// </summary>
    public void Paint(FloorPattern pattern, long step, int meterRings, Vector3[] palette, Vector3[] picture)
    {
        Array.Fill(picture, VenueOff);
        foreach (var tile in Tiles)
        {
            var (light, colour) = Light(pattern, tile, step, meterRings, palette);
            if (light > 0f)
                picture[tile.Column] = Picture(colour, light);
        }
    }

    /// <summary>A test picture: <see cref="FloorProbe.Strips"/> or <see cref="FloorProbe.Rings"/>, in plain colours.</summary>
    public void Probe(FloorProbe probe, Vector3[] picture)
    {
        Array.Fill(picture, VenueOff);
        var rainbow = StagePalettes.Find("rainbow")!.Colours;
        foreach (var tile in Tiles)
        {
            picture[tile.Column] = probe == FloorProbe.Strips
                ? tile.Strip == "west" ? new Vector3(1f, 0f, 0f) : new Vector3(0f, 0f, 1f)
                : Picture(StagePalettes.Along(rainbow, tile.RingStage / (float)Math.Max(1, mostRingStage)), 1f);
        }
    }

    /// <summary>The picture for a colour at a light (0 to 1): its square root, never under the venue's dark.</summary>
    public static Vector3 Picture(Vector3 colour, float light)
    {
        // Saturated colours show dimmer than white (pure blue about a third as bright): the darker ones get up to half again.
        var luma = 0.2126f * colour.X + 0.7152f * colour.Y + 0.0722f * colour.Z;
        var lift = Math.Clamp(0.5f / MathF.Max(luma, 0.01f), 1f, MostLight);
        var wanted = Vector3.Clamp(colour * (light * lift), Vector3.Zero, new Vector3(MostLight));
        return Vector3.Max(VenueOff, new Vector3(MathF.Sqrt(wanted.X), MathF.Sqrt(wanted.Y), MathF.Sqrt(wanted.Z)));
    }

    private (float Light, Vector3 Colour) Light(FloorPattern pattern, FloorTile tile, long step, int meterRings, Vector3[] palette)
    {
        switch (pattern)
        {
            case FloorPattern.Ripple:
                return Wave(step - tile.RingStage, palette);
            case FloorPattern.Rings:
                return Wave(step - tile.RingDj, palette);
            case FloorPattern.Sweep:
            {
                var turnAround = 2 * (SweepSectors - 1);
                var at = (int)Mod(step, turnAround);
                var beam = at < SweepSectors ? at : turnAround - at;
                var sector = Math.Clamp((int)((tile.Turn - leastTurn) / MathF.Max(1f, mostTurn - leastTurn) * SweepSectors), 0, SweepSectors - 1);
                var light = sector == beam ? 1f : Math.Abs(sector - beam) == 1 ? Tail : 0f;
                return (light, Pick(palette, FloorDiv(step, turnAround)));
            }
            case FloorPattern.Rows:
            {
                var row = tile.J - step;
                return (Mod(row, RowsApart) == 0 ? 1f : 0f, Pick(palette, FloorDiv(row, RowsApart)));
            }
            case FloorPattern.Chequer:
            {
                var turn = FloorDiv(step, ChequerSteps);
                var half = (int)Mod(FloorDiv(tile.I, ChequerTiles) + FloorDiv(tile.J, ChequerTiles), 2);
                return (half == (int)Mod(turn, 2) ? 1f : ChequerRest, Pick(palette, turn));
            }
            case FloorPattern.Disco:
            {
                var roll = Mix((uint)tile.Rank, (uint)step);
                return (roll % DiscoDarkOneIn == 0 ? 0f : 1f, Pick(palette, roll / DiscoDarkOneIn));
            }
            case FloorPattern.Meter:
                // At least the ring at the stage, so a quiet moment never leaves the floor all dark.
                return (tile.RingStage < Math.Max(1, meterRings) ? 1f : 0f, StagePalettes.Along(palette, tile.RingStage / (float)Math.Max(1, mostRingStage)));
            default:
                return (0f, Vector3.Zero);
        }
    }

    /// <summary>A wave's light at <paramref name="behind"/> steps past its front ring, and its colour (each wave the palette's next).</summary>
    private static (float Light, Vector3 Colour) Wave(long behind, Vector3[] palette)
    {
        var phase = Mod(behind, RipplePeriod);
        return (phase == 0 ? 1f : phase == 1 ? Tail : 0f, Pick(palette, FloorDiv(behind, RipplePeriod)));
    }

    private static Vector3 Pick(Vector3[] palette, long index)
        => palette.Length == 0 ? Vector3.One : palette[(int)Mod(index, palette.Length)];

    private static long Mod(long value, long by) => ((value % by) + by) % by;

    private static long FloorDiv(long value, long by) => (value - Mod(value, by)) / by;

    /// <summary>A fixed shuffle of a tile and a step: the same on every deck.</summary>
    private static uint Mix(uint tile, uint step)
    {
        var x = tile * 0x9E3779B1u ^ step * 0x85EBCA77u;
        x ^= x >> 15;
        x *= 0x2C1B3C6Du;
        x ^= x >> 12;
        x *= 0x297A2D39u;
        x ^= x >> 15;
        return x;
    }
}

/// <summary>
/// When the floor's picture steps: on the beat, never faster than three a second (the owner's rule: a tile changes at most
/// once a beat and never more than three times a second): every beat up to 180 BPM, every other beat above, and every
/// fourth beat of the resting tempo while no music is heard.
/// </summary>
internal sealed class FloorSteps
{
    public const float EveryBeatUpTo = 180f;
    public const int RestingBeats = 4;

    /// <summary>
    /// The least time between two steps: a third of a second, less a frame's lateness, so a beat at 180 BPM seen a frame
    /// early still steps; a count gone wrong still can't step more than about three times a second.
    /// </summary>
    public const double LeastSeconds = 0.31;

    private long lastBeat = long.MinValue, beatsSince;
    private double lastAt = double.NegativeInfinity;

    public long Step { get; private set; }

    /// <summary>Counts the beat <paramref name="beats"/> has reached; true when the floor steps.</summary>
    public bool Advance(double beats, float bpm, bool hearing, double seconds)
    {
        var beat = (long)Math.Floor(beats);
        if (lastBeat == long.MinValue)
        {
            lastBeat = beat;
            return false;
        }
        if (beat == lastBeat)
            return false;
        lastBeat = beat;
        beatsSince++;

        var every = !hearing ? RestingBeats : bpm > EveryBeatUpTo ? 2 : 1;
        if (beatsSince < every || seconds - lastAt < LeastSeconds)
            return false;
        beatsSince = 0;
        lastAt = seconds;
        Step++;
        return true;
    }
}

/// <summary>
/// The Meter pattern's rings (the owner, 2026-12-11: the first meter "doesn't move": read against the music's loudest over
/// 48 dB, dance music always filled the floor). Each step the lit rings grow by one out from the stage, then shrink by one
/// back to it, so the floor always moves, a ring a beat. How far they reach is the loudness of the last step against the
/// loudest of the last <see cref="WindowSteps"/> steps, over <see cref="SpanDb"/>: a drop reaches the back of the floor, a
/// breakdown stays by the stage. With nothing heard it keeps the last reach (all of it at first).
/// </summary>
internal sealed class FloorMeter
{
    /// <summary>The steps (beats) whose loudness the reach is measured against: 16 bars.</summary>
    public const int WindowSteps = 64;

    /// <summary>From the loudest of the window down to this much quieter: all the rings down to only the first.</summary>
    public const float SpanDb = 12f;

    private readonly float[] window = new float[WindowSteps];
    private int filled, next, front, way = 1;
    private double power;
    private int samples;
    private float loud = 1f;

    public FloorMeter(int rings) => Rings = Math.Max(1, rings);

    public int Rings { get; }

    /// <summary>How far the rings may reach now, 1 to <see cref="Rings"/>.</summary>
    public int Reach { get; private set; }

    /// <summary>One look at the music's level (dBFS), once a frame while it's heard.</summary>
    public void Hear(float levelDb)
    {
        if (!float.IsFinite(levelDb))
            return;
        power += Math.Pow(10.0, Math.Clamp(levelDb, -120f, 20f) / 10.0);
        samples++;
    }

    /// <summary>A step of the floor: the rings lit now, 1 to <see cref="Rings"/>. <paramref name="full"/>: reach all of them (a change being shown).</summary>
    public int Step(bool full = false)
    {
        if (samples > 0)
        {
            var db = (float)(10.0 * Math.Log10(power / samples));
            window[next] = db;
            next = (next + 1) % WindowSteps;
            filled = Math.Min(filled + 1, WindowSteps);
            var top = window.Take(filled).Max();
            loud = Math.Clamp((db - (top - SpanDb)) / SpanDb, 0f, 1f);
            power = 0;
            samples = 0;
        }
        Reach = full ? Rings : 1 + (int)MathF.Round(loud * (Rings - 1));

        // Out a ring a step to the reach, then back to the stage; a reach that shrank below the front pulls it in.
        front += way;
        if (front >= Reach - 1)
        {
            front = Reach - 1;
            way = -1;
        }
        if (front <= 0)
        {
            front = 0;
            way = 1;
        }
        return front + 1;
    }
}