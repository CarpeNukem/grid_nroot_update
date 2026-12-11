using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using GridNrootUpdate.WorldProps;

namespace GridNrootUpdate;

/// <summary>
/// The pool-table look: the arcade's own pool table, in the cloth the player picked in the pool window (GRID, MIDNIGHT,
/// CLUB or CYBERSPACE), stands on every Billiard Table at the venue, and the billiard table under it is hidden. The
/// table nearest the player shows the game on the pool window, played or watched, ball by ball as the window draws
/// it, with the cue following the aim and the stroke; every other table, and that one when there is no game, stands
/// racked, ready to break (the owner's choices, 2026-12-08: the nearest table, not the one whose marker was clicked).
///
/// It is drawn by this deck alone, from this player's own window, so each player sees their own cloth and their own
/// game, and a guest without the deck sees the billiard table. It has no collision of its own: it is built to the
/// billiard table's collision box, which is what players still bump into. The files are built by tools/PropBuilder
/// ("pooltable") into WorldProps/Assets/Pool and embedded here; see <see cref="WorldProp"/> for how they reach the game.
/// </summary>
internal sealed class PoolTables : IDisposable
{
    // Must match tools/PropBuilder/PoolTableModel.cs (Folder, Prefix and the sizes below): the models name their
    // materials by these paths. Bump the prefix with every new look, there and here, or the game keeps the old files.
    private const string Folder = "bgcommon/hou/indoor/general/1426";
    private const string Prefix = "grid_pt4_";

    // The window's table (2.54 by 1.27 of its units) is drawn this much bigger, to the billiard table's footprint.
    private const float Scale = 3.64f / ArcadePoolTable.Length;

    // The cloth's height, and the bed (cushion nose to cushion nose) either side of the middle, in the furnishing's frame.
    private const float ClothY = 0.99f;
    private const float BedX = 1.82f, BedZ = 0.91f;

    // The cue lifts over the cushion behind the ball by at least this much (cushion and rail top, and the cue's own thickness)...
    private const float CueClearance = 0.041f;

    // ...tilted no less and no more than this.
    private static readonly float LeastTilt = 5f * MathF.PI / 180f, MostTilt = 45f * MathF.PI / 180f;

    // The balls the window plays with, in case a module says nothing of them.
    private const float PoolBallRadius = 0.028575f, PyramidBallRadius = 0.034f * (ArcadePoolTable.Length / 3.56f);

    // The models, in this order: a table per cloth, the pool balls, free pyramid's balls, and the two cues.
    private static readonly string[] Cloths = ["GRID", "MIDNIGHT", "CLUB", "CYBERSPACE"];
    private const int FirstBall = 4, FirstPyramidBall = FirstBall + ArcadePoolTable.BallCount, CyanCue = FirstPyramidBall + ArcadePoolTable.BallCount, MagentaCue = CyanCue + 1;
    private const int ModelCount = MagentaCue + 1;

    // On in every build: guests got it with 2.1.0 (the owner, 2026-12-12).
    private const bool OnByDefault = true;

    private readonly WorldProp table;
    private readonly Func<IGridArcadePoolView?> view;

    // This frame's poses: the game on the window, for the table nearest the player, and the rack, for the rest.
    private readonly ArcadePoolTable liveTable = new(), rackTable = new();
    private readonly PartPose[] livePoses = new PartPose[ModelCount], rackPoses = new PartPose[ModelCount];
    private List<FurnitureSpot> spots = [];
    private DateTime posedFor;
    private bool live, racked;
    private string? nearestId;
    private string cloth = Cloths[0];

    /// <param name="wanted">Whether the look is wanted here and now (at the venue, with the pool table). Asked every frame.</param>
    /// <param name="view">The arcade's pool table, to show; null when the module has none, and every table stands racked in GRID.</param>
    public PoolTables(Func<bool> wanted, Func<IGridArcadePoolView?> view)
    {
        this.view = view;

        var models = new List<string>();
        foreach (var name in Cloths)
            models.Add("table_" + name.ToLowerInvariant());
        for (var id = 0; id < ArcadePoolTable.BallCount; id++)
            models.Add($"ball{id:00}");
        for (var id = 0; id < ArcadePoolTable.BallCount; id++)
            models.Add($"pyr{id:00}");
        models.Add("cue_cyan");
        models.Add("cue_magenta");

        var textures = new List<string>();
        var materials = new List<PropMaterial>();
        foreach (var name in Cloths)
        {
            var look = name.ToLowerInvariant();
            textures.Add($"top_{look}_d");
            textures.Add($"top_{look}_s");
            materials.Add(new PropMaterial($"top_{look}", $"top_{look}_d", "flat_n", $"top_{look}_s"));
        }
        textures.AddRange(["kit_d", "kit_s", "balls_d", "balls_s", "cue_d", "cue_s", "flat_n"]);
        materials.Add(new PropMaterial("kit", "kit_d", "flat_n", "kit_s"));
        materials.Add(new PropMaterial("balls", "balls_d", "flat_n", "balls_s"));
        materials.Add(new PropMaterial("cue", "cue_d", "flat_n", "cue_s"));

        table = new WorldProp(
            new PropSpec
            {
                Tag = "GridPoolTables",
                Folder = Folder,
                Prefix = Prefix,
                FurnitureIds = [VenueZones.BilliardTableFurnitureRow],
                Models = [.. models],
                Textures = [.. textures],
                Materials = [.. materials],
                Resource = Embedded,
                ShouldShow = wanted,
                Choose = found => spots = found,
                Poses = PosesAt,
            },
            PluginService.PluginInterface,
            PluginService.Framework,
            PluginService.Condition,
            PluginService.ClientState,
            PluginService.Data,
            PluginService.Log)
        {
            Enabled = OnByDefault,
        };
    }

    /// <summary>Off: every pool table comes down and the billiard tables show again.</summary>
    public bool Enabled
    {
        get => table.Enabled;
        set => table.Enabled = value;
    }

    /// <summary>What the look sees, a line per table, for the debug command.</summary>
    public string Status()
        => table.Status() + $"\n  cloth {cloth}, {(live ? "the window's game on the nearest table" : "no game on the window: every table racked")}"
                          + (view() is null ? " (this arcade module shares no pool table)" : "");

    /// <summary>Where every model of one table stands this frame.</summary>
    private IReadOnlyList<PartPose> PosesAt(FurnitureSpot spot)
    {
        Refresh();
        return live && spot.Id == nearestId ? livePoses : rackPoses;
    }

    /// <summary>Once a frame: the window's game and cloth, and which table is nearest the player.</summary>
    private void Refresh()
    {
        var frame = PluginService.Framework.LastUpdateUTC;
        if (frame == posedFor)
            return;
        posedFor = frame;

        var pool = view();
        var picked = pool?.PoolCloth?.ToUpperInvariant();
        var changed = picked is not null && Array.IndexOf(Cloths, picked) >= 0 && picked != cloth;
        if (changed)
            cloth = picked!;

        if (!racked || changed)
        {
            if (!racked)
            {
                if (pool is not null)
                    pool.ReadRackedTable(rackTable);
                else
                    RackHere(rackTable);
                racked = true;
            }
            Pose(rackPoses, rackTable);
        }

        live = pool is not null && pool.ReadLiveTable(liveTable);
        if (!live)
            return;
        Pose(livePoses, liveTable);

        nearestId = null;
        var player = PluginService.Objects.LocalPlayer;
        if (player is null)
            return;
        var best = float.MaxValue;
        foreach (var spot in spots)
        {
            var distance = Vector3.DistanceSquared(spot.Position, player.Position);
            if (distance < best)
                (best, nearestId) = (distance, spot.Id);
        }
    }

    /// <summary>Every model of a table, from one state of it: the cloth picked, the balls where they are, the cue where it is.</summary>
    private void Pose(PartPose[] into, ArcadePoolTable state)
    {
        var look = Array.IndexOf(Cloths, cloth);
        for (var i = 0; i < Cloths.Length; i++)
            into[i] = i == look ? PartPose.AtFurnishing : PartPose.Hidden;

        var radius = (state.BallRadius > 0f ? state.BallRadius : state.Pyramid ? PyramidBallRadius : PoolBallRadius) * Scale;
        for (var id = 0; id < ArcadePoolTable.BallCount; id++)
        {
            var ball = state.Balls[id];
            var pose = ball.Shown && ball.Sink < 0.98f ? BallPose(ball, radius) : PartPose.Hidden;
            into[FirstBall + id] = state.Pyramid ? PartPose.Hidden : pose;
            into[FirstPyramidBall + id] = state.Pyramid ? pose : PartPose.Hidden;
        }

        into[CyanCue] = into[MagentaCue] = PartPose.Hidden;
        if (state.CueShown)
            into[state.Cue.Opponent ? MagentaCue : CyanCue] = CuePose(state.Cue, radius);
    }

    /// <summary>
    /// A ball on the cloth, rolled as the window rolls it; a falling one sinks through the cloth over its pocket. The
    /// window turns a ball in its own frame (x along, y across, z down into the cloth); the furnishing's frame has y up
    /// and z across, which is that frame turned a quarter about x, so the turn's axis is turned the same way.
    /// </summary>
    private static PartPose BallPose(ArcadePoolBall ball, float radius)
    {
        var at = new Vector3(
            (ball.X - (ArcadePoolTable.Length / 2f)) * Scale,
            ClothY + (radius * (1f - (2.2f * ball.Sink))),
            (ball.Y - (ArcadePoolTable.Width / 2f)) * Scale);
        var q = ball.Turn;
        var turn = q.LengthSquared() < 0.5f ? Quaternion.Identity : Quaternion.Normalize(new Quaternion(q.X, -q.Z, q.Y, q.W));
        return new PartPose(at, turn);
    }

    /// <summary>
    /// The cue behind the cue ball, its tip where the window draws it, along the line of the shot, tilted up just enough
    /// to clear the cushion behind the ball. The model lies along -x from its tip.
    /// </summary>
    private static PartPose CuePose(ArcadePoolCue cue, float radius)
    {
        var ball = new Vector3((cue.X - (ArcadePoolTable.Length / 2f)) * Scale, ClothY + radius, (cue.Y - (ArcadePoolTable.Width / 2f)) * Scale);
        var (dx, dz) = (MathF.Cos(cue.Angle), MathF.Sin(cue.Angle));
        var behind = BackToCushion(ball.X, ball.Z, -dx, -dz);
        var tilt = Math.Clamp(MathF.Atan(CueClearance / behind), LeastTilt, MostTilt);

        var forward = new Vector3(dx * MathF.Cos(tilt), -MathF.Sin(tilt), dz * MathF.Cos(tilt));
        var tip = ball - (forward * (cue.Tip * Scale));
        var turn = Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -tilt), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -cue.Angle));
        return new PartPose(tip, Quaternion.Normalize(turn));
    }

    /// <summary>How far from a point on the bed, going one way along it, to the cushions' noses.</summary>
    private static float BackToCushion(float x, float z, float dx, float dz)
    {
        var reach = float.MaxValue;
        if (MathF.Abs(dx) > 1e-4f)
            reach = MathF.Min(reach, ((dx > 0f ? BedX : -BedX) - x) / dx);
        if (MathF.Abs(dz) > 1e-4f)
            reach = MathF.Min(reach, ((dz > 0f ? BedZ : -BedZ) - z) / dz);
        return MathF.Max(0.04f, reach);
    }

    /// <summary>The eight-ball rack, for an arcade module that shares no pool table: the balls in their triangle, the cue ball on the head string.</summary>
    private static void RackHere(ArcadePoolTable into)
    {
        const float length = ArcadePoolTable.Length, width = ArcadePoolTable.Width;
        into.Pyramid = false;
        into.BallRadius = PoolBallRadius;
        into.CueShown = false;
        var r = PoolBallRadius * 1.002f;
        var (footX, middle) = (length * 0.75f, width / 2f);

        // The usual order, the eight in the middle of the third row, a solid and a stripe in the back corners.
        int[] order = [1, 9, 2, 10, 8, 3, 11, 4, 12, 5, 13, 6, 14, 7, 15];
        var n = 0;
        for (var row = 0; row < 5; row++)
            for (var k = 0; k <= row; k++)
                into.Balls[order[n++]] = new ArcadePoolBall
                {
                    Shown = true,
                    X = footX + (row * r * MathF.Sqrt(3f)),
                    Y = middle + ((k - (row / 2f)) * 2f * r),
                    Turn = Quaternion.Identity,
                };
        into.Balls[0] = new ArcadePoolBall { Shown = true, X = length * 0.25f, Y = middle, Turn = Quaternion.Identity };
    }

    /// <summary>One of the table's files, embedded as pool/name (see the .csproj).</summary>
    private static byte[] Embedded(string name)
    {
        using var stream = typeof(PoolTables).Assembly.GetManifestResourceStream("pool/" + name)
                           ?? throw new InvalidOperationException($"{name} isn't in the deck: build it with tools/PropBuilder (pooltable) into WorldProps/Assets/Pool.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public void Dispose() => table.Dispose();
}
