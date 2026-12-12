using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Xunit;

namespace GridNrootUpdate.Tests;

/// <summary>The entrance's laser scanner: whom it scans, how the light runs, and that it always falls on them.</summary>
public sealed class EntranceScanTests
{
    private const float Frame = 0.02f;

    private static EntranceScan.Person Someone(ulong id, float x = 0f, float z = 10.4f, float y = 0f, float height = 1.75f, bool own = false)
        => new(id, new Vector3(x, y, z), height, own);

    private static void Pass(EntranceScan scan, float seconds, params EntranceScan.Person[] people)
    {
        for (var t = 0f; t < seconds - 0.001f; t += Frame)
        {
            scan.Look(people);
            scan.Step(Frame);
        }
    }

    [Fact]
    public void Scans_someone_for_as_long_as_they_stand_there()
    {
        var scan = new EntranceScan();
        Pass(scan, 1f);
        Assert.Empty(scan.Scans);

        Pass(scan, EntranceScan.FadeSeconds + 0.1f, Someone(1));
        Assert.Equal(1f, Assert.Single(scan.Scans).Level);
        Pass(scan, 30f, Someone(1));
        Assert.Equal(1f, Assert.Single(scan.Scans).Level);

        // Gone: it fades, then is gone too.
        Pass(scan, EntranceScan.FadeSeconds / 2);
        Assert.InRange(Assert.Single(scan.Scans).Level, 0.2f, 0.8f);
        Pass(scan, EntranceScan.FadeSeconds);
        Assert.Empty(scan.Scans);
    }

    [Theory]
    [InlineData(0f, 0f, 11.5f, true)]    // in the doorway
    [InlineData(0f, 0f, 9.0f, true)]
    [InlineData(1.8f, 0f, 10.5f, true)]
    [InlineData(0f, 1.2f, 10.5f, true)]  // jumping
    [InlineData(0.12f, 0f, 7.49f, true)] // where the owner stood on coming in (2026-12-12)
    [InlineData(0f, 0f, 6.3f, false)]    // further into the room
    [InlineData(2.5f, 0f, 10.5f, false)] // along the wall
    [InlineData(0f, 7f, 10.5f, false)]   // the floors over and under it
    [InlineData(0f, -7f, 10.5f, false)]
    public void Only_at_the_entrance(float x, float y, float z, bool scanned)
        => Assert.Equal(scanned, EntranceScan.AtEntrance(new Vector3(x, y, z)));

    [Fact]
    public void Scans_whoever_comes_in_where_the_game_stands_them()
    {
        // The game spreads people who come in together round its spot: a step any way still counts.
        foreach (var (x, z) in new[] { (0f, 0f), (0.7f, 0f), (-0.7f, 0f), (0f, 0.7f), (0f, -0.7f) })
            Assert.True(EntranceScan.AtEntrance(EntranceScan.Arrival + new Vector3(x, 0f, z)));
    }

    [Fact]
    public void The_line_runs_from_feet_to_head_and_never_jumps()
    {
        var scan = new EntranceScan();
        var person = Someone(1, height: 1.9f);
        float lowest = float.MaxValue, highest = 0f;
        float? before = null;
        for (var t = 0f; t < EntranceScan.SweepSeconds * 3; t += Frame)
        {
            Pass(scan, Frame, person);
            var line = scan.Scans[0].Line;
            if (before is { } last)
                Assert.True(MathF.Abs(line - last) < 0.05f, $"{last} to {line} in a frame");
            (before, lowest, highest) = (line, MathF.Min(lowest, line), MathF.Max(highest, line));
        }
        Assert.InRange(lowest, 0.04f, 0.08f);
        Assert.InRange(highest, 1.90f, 1.95f);
    }

    [Fact]
    public void The_trace_hangs_behind_the_line()
    {
        var scan = new EntranceScan();
        var person = Someone(1);
        Pass(scan, Frame, person);
        for (var t = 0f; t < EntranceScan.SweepSeconds; t += Frame)
        {
            var was = scan.Scans[0].Line;
            Pass(scan, Frame, person);
            var moved = scan.Scans[0].Line - was;
            if (MathF.Abs(moved) > 0.003f)
                Assert.Equal(MathF.Sign(moved), MathF.Sign(scan.Scans[0].Trace));
            Assert.InRange(MathF.Abs(scan.Scans[0].Trace), 0.19f, 1f);
        }
    }

    [Theory]
    [InlineData(0f, 10.4f)]
    [InlineData(-1.8f, 11.3f)] // right under a unit
    [InlineData(1.9f, 9f)]
    [InlineData(0f, 7.58f)]    // coming in
    [InlineData(-1.8f, 6.7f)]  // about as far as it gets
    [InlineData(0.3f, 11.9f)]  // in the doorway, past the wall's face
    public void Both_fans_reach_the_line_on_them_and_lie_level_across(float x, float z)
    {
        var scan = new EntranceScan();
        var person = Someone(1, x, z);
        for (var t = 0f; t < EntranceScan.SweepSeconds; t += 0.1f)
        {
            Pass(scan, 0.1f, person);
            var one = scan.Scans[0];
            var line = person.At + new Vector3(0f, one.Line, 0f);
            foreach (var unit in EntranceScan.Units)
            {
                var fan = one.FanFrom(unit);
                var along = Vector3.Transform(Vector3.UnitZ, fan.Turn);
                var far = (line - fan.From).Length();
                Assert.True((fan.From + (along * far) - line).Length() < 0.01f);
                // The light is full on them: it only fades over the last seventh (tools/Scanner, ROWS).
                Assert.True(far / fan.Length <= 0.87f);
                Assert.InRange(Vector3.Transform(Vector3.UnitX, fan.Turn).Y, -0.001f, 0.001f);
                // Wide enough where they stand to cover them.
                if (far > 0.3f)
                    Assert.True(fan.Width * far / fan.Length >= 2f * one.Round);
                Assert.True(float.IsFinite(fan.Width) && float.IsFinite(fan.Turn.W));
            }
        }
    }

    [Fact]
    public void A_crowd_is_scanned_a_few_at_a_time_and_always_the_decks_own_player()
    {
        var scan = new EntranceScan();
        var crowd = Enumerable.Range(1, 9).Select(i => Someone((ulong)i, x: (i - 5) * 0.2f)).ToArray();
        Pass(scan, 1f, crowd);
        Assert.Equal(EntranceScan.MostPeople, scan.Scans.Count);

        Pass(scan, 1f, [.. crowd, Someone(99, own: true)]);
        Assert.Contains(scan.Scans, s => s.Who.Own);
        Assert.InRange(scan.Scans.Count, 1, EntranceScan.MostPeople + 1);

        // Another takes the place of one who left.
        Pass(scan, 1f, crowd[4..]);
        Assert.Equal(EntranceScan.MostPeople, scan.Scans.Count);
        Assert.All(scan.Scans, s => Assert.True(s.Who.Id >= 5));
    }

    [Fact]
    public void Follows_someone_who_walks()
    {
        var scan = new EntranceScan();
        Pass(scan, 1f, Someone(1, x: -1f));
        Pass(scan, Frame, Someone(1, x: 0.5f));
        Assert.Equal(0.5f, Assert.Single(scan.Scans).Who.At.X);
    }

    [Fact]
    public void Heights_run_from_the_shortest_to_the_tallest_of_every_tribe()
    {
        for (var tribe = 1; tribe <= 16; tribe++)
        {
            foreach (var woman in new[] { false, true })
            {
                var least = EntranceScan.HeightOf(tribe, woman, 0);
                var most = EntranceScan.HeightOf(tribe, woman, 100);
                Assert.InRange(least, 0.8f, 2.2f);
                Assert.InRange(most, least + 0.05f, 2.4f);
                Assert.InRange(EntranceScan.HeightOf(tribe, woman, 50), least, most);
            }
        }
        // Lalafell are the small ones, and what isn't a tribe counts as a Midlander.
        Assert.True(EntranceScan.HeightOf(5, false, 100) < 1f);
        Assert.Equal(EntranceScan.HeightOf(1, false, 50), EntranceScan.HeightOf(0, false, 50));
        Assert.Equal(EntranceScan.HeightOf(1, true, 100), EntranceScan.HeightOf(200, true, 255));
    }
}
