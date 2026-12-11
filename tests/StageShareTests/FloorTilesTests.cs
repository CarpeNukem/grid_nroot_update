using System;
using System.IO;
using System.Linq;
using System.Numerics;
using GridNrootUpdate.Stage;
using Xunit;

namespace GridNrootUpdate.Tests;

/// <summary>The dance floor's tiles (Stage/FloorTiles.cs): the VFX project's map, the patterns' pictures, and their pace.</summary>
public sealed class FloorTilesTests
{
    private static readonly FloorTiles Map = FloorTiles.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "floor_tiles.json")));
    private static readonly Vector3[] Grid = StagePalettes.Find(StagePalettes.Grid)!.Colours;

    [Fact]
    public void The_map_holds_every_tile_once_within_the_film()
    {
        Assert.Equal(333, Map.Tiles.Length);
        Assert.Equal(333, Map.Tiles.Select(t => t.Column).Distinct().Count());
        Assert.All(Map.Tiles, t => Assert.InRange(t.Column, 0, FloorTiles.FilmWidth - 1));
        Assert.Equal(219, Map.Tiles.Count(t => t.Strip == "west"));
        // The main floor sits round the west, the strip behind the stage at the ends.
        Assert.All(Map.Tiles.Where(t => t.Strip == "west"), t => Assert.InRange(t.Turn, -90f, 90f));
        Assert.All(Map.Tiles.Where(t => t.Strip == "east"), t => Assert.True(MathF.Abs(t.Turn) > 60f));
    }

    [Fact]
    public void The_chequer_holds_a_bar_in_big_squares_and_never_goes_dark()
    {
        Vector3[] Paint(long step)
        {
            var picture = new Vector3[FloorTiles.FilmWidth];
            Map.Paint(FloorPattern.Chequer, step, 1, Grid, picture);
            return picture;
        }

        // A bar of four steps paints the same picture; the next bar swaps the halves.
        var first = Paint(0);
        for (var step = 1; step < 4; step++)
            Assert.Equal(first, Paint(step));
        var next = Paint(4);
        Assert.NotEqual(first, next);

        // Tiles in the same three-by-three square light alike; the resting half stays lit, a little.
        foreach (var square in Map.Tiles.GroupBy(t => (t.I / 3, t.J / 3)))
            Assert.Single(square.Select(t => first[t.Column]).Distinct());
        Assert.All(Map.Tiles, t => Assert.True(first[t.Column].Length() > FloorTiles.VenueOff.Length() - 1e-4f));
        Assert.Equal(2, Map.Tiles.Select(t => first[t.Column].Length() > 1f).Distinct().Count());
    }

    [Fact]
    public void A_column_twice_is_refused()
    {
        const string twice = """{"tiles": [{"column": 3, "i": 0, "j": 0, "strip": "west", "ring_stage": 0, "ring_dj": 0, "angle_dj": 270, "chequer": 0, "rank": 0}, {"column": 3, "i": 1, "j": 0, "strip": "west", "ring_stage": 0, "ring_dj": 0, "angle_dj": 270, "chequer": 1, "rank": 1}]}""";
        Assert.Throws<FormatException>(() => FloorTiles.Parse(twice));
    }

    [Fact]
    public void The_probe_paints_the_main_floor_red_and_the_rest_blue()
    {
        var picture = new Vector3[FloorTiles.FilmWidth];
        Map.Probe(FloorProbe.Strips, picture);
        foreach (var tile in Map.Tiles)
            Assert.Equal(tile.Strip == "west" ? new Vector3(1f, 0f, 0f) : new Vector3(0f, 0f, 1f), picture[tile.Column]);
        Assert.Equal(FloorTiles.VenueOff, picture[FloorTiles.FilmWidth - 1]);
    }

    [Theory]
    [InlineData("Ripple")]
    [InlineData("Rings")]
    [InlineData("Sweep")]
    [InlineData("Rows")]
    [InlineData("Chequer")]
    [InlineData("Disco")]
    [InlineData("Meter")]
    public void No_tile_goes_black_or_past_the_brightest_and_each_step_lights_some(string name)
    {
        var pattern = Enum.Parse<FloorPattern>(name);
        var picture = new Vector3[FloorTiles.FilmWidth];
        var most = MathF.Sqrt(1.5f) + 1e-4f;
        foreach (var palette in new[] { Grid, [Vector3.One], [new Vector3(0.1f, 0.3f, 1f)] })
        {
            for (var step = -3L; step < 40; step++)
            {
                Map.Paint(pattern, step, 5, palette, picture);
                Assert.All(picture, p =>
                {
                    Assert.True(p.X >= FloorTiles.VenueOff.X - 1e-6f && p.Y >= FloorTiles.VenueOff.Y - 1e-6f && p.Z >= FloorTiles.VenueOff.Z - 1e-6f);
                    Assert.True(p.X <= most && p.Y <= most && p.Z <= most);
                });
                Assert.Contains(Map.Tiles, t => picture[t.Column] != FloorTiles.VenueOff);
            }
        }
    }

    [Fact]
    public void A_ripple_rolls_out_from_the_stage_a_ring_a_step()
    {
        var picture = new Vector3[FloorTiles.FilmWidth];
        for (var step = 0; step < 6; step++)
        {
            Map.Paint(FloorPattern.Ripple, step, 1, [Vector3.One], picture);
            var brightest = Map.Tiles.Where(t => picture[t.Column].X > 0.99f).Select(t => t.RingStage).Distinct().Order().ToArray();
            Assert.Contains(step, brightest);
            Assert.All(brightest, ring => Assert.Equal(step, ring % 6));
        }
    }

    [Fact]
    public void The_meter_lights_its_rings_out_from_the_stage()
    {
        var picture = new Vector3[FloorTiles.FilmWidth];
        int Lit(int rings)
        {
            Map.Paint(FloorPattern.Meter, 0, rings, Grid, picture);
            return Map.Tiles.Count(t => picture[t.Column] != FloorTiles.VenueOff);
        }
        Assert.True(Lit(0) > 0);
        Assert.Equal(Lit(0), Lit(1));
        Assert.True(Lit(5) > Lit(1));
        Assert.Equal(Map.Tiles.Length, Lit(Map.Rings));
    }

    [Fact]
    public void With_steady_music_the_meter_runs_out_to_the_back_and_home_a_ring_a_step()
    {
        var meter = new FloorMeter(Map.Rings);
        var lit = new System.Collections.Generic.List<int>();
        for (var step = 0; step < 4 * Map.Rings; step++)
        {
            for (var frame = 0; frame < 30; frame++)
                meter.Hear(-14f);
            lit.Add(meter.Step());
        }
        Assert.All(lit, rings => Assert.InRange(rings, 1, Map.Rings));
        Assert.Contains(Map.Rings, lit);
        Assert.Contains(1, lit.Skip(Map.Rings));
        // Never more than a ring a step, and it never stands still.
        for (var i = 1; i < lit.Count; i++)
            Assert.Equal(1, Math.Abs(lit[i] - lit[i - 1]));
    }

    [Fact]
    public void A_breakdown_keeps_the_meter_near_the_stage_and_a_drop_sends_it_to_the_back()
    {
        var meter = new FloorMeter(Map.Rings);
        void Play(float db, int steps)
        {
            for (var step = 0; step < steps; step++)
            {
                meter.Hear(db);
                meter.Step();
            }
        }

        Play(-14f, 16);
        Assert.Equal(Map.Rings, meter.Reach);
        Play(-14f - FloorMeter.SpanDb, 8);
        Assert.Equal(1, meter.Reach);
        Play(-14f - FloorMeter.SpanDb / 2f, 4);
        Assert.InRange(meter.Reach, Map.Rings / 2 - 1, Map.Rings / 2 + 2);
        Play(-14f, 1);
        Assert.Equal(Map.Rings, meter.Reach);

        // With nothing heard it keeps its reach; a change being shown reaches all the way.
        meter.Step();
        Assert.Equal(Map.Rings, meter.Reach);
        Play(-14f - FloorMeter.SpanDb, 1);
        meter.Step(full: true);
        Assert.Equal(Map.Rings, meter.Reach);
    }

    [Fact]
    public void White_lights_a_tile_as_the_venue_does_and_dark_colours_get_a_lift()
    {
        Assert.Equal(Vector3.One, FloorTiles.Picture(Vector3.One, 1f));
        var blue = FloorTiles.Picture(new Vector3(0f, 0f, 1f), 1f);
        Assert.True(blue.Z > 1f);
        Assert.Equal(FloorTiles.VenueOff, FloorTiles.Picture(Vector3.Zero, 1f));
    }

    [Theory]
    [InlineData(120f, true, 1)]
    [InlineData(180f, true, 1)]
    [InlineData(190f, true, 2)]
    [InlineData(110f, false, FloorSteps.RestingBeats)]
    public void The_floor_steps_on_the_beat_at_most_three_times_a_second(float bpm, bool hearing, int beatsAStep)
    {
        var steps = new FloorSteps();
        var secondsABeat = 60.0 / bpm;
        var stepped = new System.Collections.Generic.List<double>();
        for (var frame = 0; frame < 60 * 20; frame++)
        {
            var seconds = frame / 60.0;
            if (steps.Advance(seconds / secondsABeat, bpm, hearing, seconds))
                stepped.Add(seconds);
        }

        var gaps = stepped.Zip(stepped.Skip(1), (a, b) => b - a).ToArray();
        Assert.NotEmpty(gaps);
        Assert.All(gaps, gap => Assert.True(gap >= FloorSteps.LeastSeconds));
        Assert.All(gaps, gap => Assert.InRange(gap, beatsAStep * secondsABeat - 0.02, beatsAStep * secondsABeat + 0.02));
    }

    [Fact]
    public void A_count_racing_ahead_still_steps_no_more_than_three_times_a_second()
    {
        var steps = new FloorSteps();
        var count = 0;
        // Beats every frame, as a count gone wrong might: still a third of a second apart.
        for (var frame = 0; frame < 600; frame++)
            count += steps.Advance(frame, 170f, true, frame / 60.0) ? 1 : 0;
        Assert.InRange(count, 25, 33);
    }
}
