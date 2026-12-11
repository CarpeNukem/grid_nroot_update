using System;
using System.Collections.Generic;
using System.Numerics;

namespace GridNrootUpdate.Stage;

/// <summary>A straight stretch of the stage's edge: from its end nearer the logo to its far end, at the bars' foot, and the way bars on it face (yaw: +Z turned to the crowd).</summary>
internal sealed record EdgeRun(Vector3 From, Vector3 To, float Yaw);

/// <summary>
/// The stage's front edge for the spectrum: each side of the logo, its stretches from the logo outward (the band bends
/// round the stage's corners), and how tall the bars may grow from their foot.
/// </summary>
internal sealed record StageEdge(EdgeRun[][] Sides, float Height);

/// <summary>One bar of the edge spectrum: the middle of its foot, its width, the way it faces, which bar of its side it is (0 by the logo), and the way along the edge away from the logo.</summary>
internal readonly record struct EdgeBar(Vector3 Foot, float Width, float Yaw, int Band, Vector3 Way);

internal static class EdgeLayout
{
    /// <summary>
    /// The venue's front edge (the owner: "bars either side of the logo", 2026-12-10), measured by the VFX project from
    /// the live venue models in the house frame (VFX/build/stage_rig/handoff/stage_band.json): the band is the west face
    /// and the two 45° faces at its corners, between cyan lines at y 24.90 and 25.84. The bars stand on the lower line,
    /// 0.03 out from the band (the logo is 0.005 out), from 0.15 past the logo's letters (z 1.00 north, 3.00 south) to
    /// the band's far ends; nothing stands in front of it in the gala setup.
    /// </summary>
    public static readonly StageEdge Venue = new(
    [
        [
            new EdgeRun(new Vector3(4.749f, 24.90f, 1.001f), new Vector3(4.749f, 24.90f, -2.005f), -MathF.PI / 2f),
            new EdgeRun(new Vector3(4.749f, 24.90f, -2.005f), new Vector3(7.590f, 24.90f, -4.847f), -3f * MathF.PI / 4f),
        ],
        [
            new EdgeRun(new Vector3(4.749f, 24.90f, 2.999f), new Vector3(4.749f, 24.90f, 6.027f), -MathF.PI / 2f),
            new EdgeRun(new Vector3(4.749f, 24.90f, 6.027f), new Vector3(7.590f, 24.90f, 8.868f), -MathF.PI / 4f),
        ],
    ], 0.94f);

    /// <summary>
    /// The bars along each side, from the logo outward: the side's bars shared among its stretches by length, each
    /// stretch's share spread evenly along it, each bar <paramref name="fill"/> of its share wide. So no bar straddles a
    /// corner: the gap either side of one is half the rest of its share.
    /// </summary>
    public static List<EdgeBar> Bars(StageEdge edge, int perSide, float fill)
    {
        var bars = new List<EdgeBar>(perSide * edge.Sides.Length);
        foreach (var side in edge.Sides)
        {
            var lengths = Array.ConvertAll(side, run => Vector3.Distance(run.From, run.To));
            var counts = Share(lengths, perSide);
            var band = 0;
            for (var r = 0; r < side.Length; r++)
            {
                if (counts[r] == 0)
                    continue;
                var run = side[r];
                var way = (run.To - run.From) / lengths[r];
                var pitch = lengths[r] / counts[r];
                for (var j = 0; j < counts[r]; j++)
                    bars.Add(new EdgeBar(run.From + way * ((j + 0.5f) * pitch), pitch * fill, run.Yaw, band++, way));
            }
        }
        return bars;
    }

    /// <summary><paramref name="count"/> shared out by length, largest remainders first; every stretch longer than nothing gets one if there are enough.</summary>
    private static int[] Share(float[] lengths, int count)
    {
        var counts = new int[lengths.Length];
        var total = 0f;
        foreach (var length in lengths)
            total += MathF.Max(0f, length);
        if (total <= 0f || count <= 0)
            return counts;
        var given = 0;
        var remainders = new (float Left, int Run)[lengths.Length];
        for (var r = 0; r < lengths.Length; r++)
        {
            var exact = count * MathF.Max(0f, lengths[r]) / total;
            counts[r] = (int)MathF.Floor(exact);
            given += counts[r];
            remainders[r] = (exact - counts[r], r);
        }
        Array.Sort(remainders, (a, b) => b.Left.CompareTo(a.Left));
        for (var i = 0; given < count; i = (i + 1) % remainders.Length)
        {
            counts[remainders[i].Run]++;
            given++;
        }
        return counts;
    }


    /// <summary>A bar's level, 0 to 1, from the analyser's bands: the loudest of the bands it stands for.</summary>
    public static float Level(float[] bands, int bar, int perSide)
    {
        var per = Math.Max(1, bands.Length / perSide);
        var level = 0f;
        for (var i = bar * per; i < Math.Min(bands.Length, (bar + 1) * per); i++)
            level = MathF.Max(level, bands[i]);
        return Math.Clamp(level, 0f, 1f);
    }
}
