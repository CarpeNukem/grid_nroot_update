using System;
using System.Collections.Generic;
using System.Numerics;

namespace GridNrootUpdate;

/// <summary>
/// One of the club's two lift doors that never open, where people arrive: the same steel as the moving ones, drawn round
/// the flat sheet the venue pack has there. The opening's walls were measured in the house; the models
/// (tools/PropBuilder/LiftDoorModel.cs, Shut) are made to <see cref="Half"/>.
/// </summary>
public sealed record ShutDoorway(string Id, float X, float Foot, float Z0, float Z1)
{
    /// <summary>The ground floor's arrival, left of the way up: the pack's sheet at x -16.06.</summary>
    public static readonly ShutDoorway Ground = new("arrive_ground", X: -16.06f, Foot: -0.02f, Z0: -0.36f, Z1: 1.81f);

    /// <summary>The club's arrival, beside the way down: the pack's sheet at x -20.396, its cyan line at -20.392.</summary>
    public static readonly ShutDoorway Club = new("arrive_club", X: -20.40f, Foot: 22.81f, Z0: -3.247f, Z1: -0.745f);

    public float Middle => (Z0 + Z1) / 2;

    public float Half => (Z1 - Z0) / 2;
}

/// <summary>
/// One of the club's moving lift doors: where it stands, when it opens and where its leaves are. No game types in it,
/// so tests/StageShareTests runs it as it is; <see cref="LiftDoors"/> draws it.
///
/// The opening faces east (+x). Its two leaves meet in the middle, each in two sections: a, at the jamb and in front;
/// b, behind it, leading. Open, both stand in the jamb's hollow wall with <see cref="Parked"/> still showing, over the
/// parked leaf the venue pack draws there, so an open door looks as it did before there were moving ones.
/// </summary>
public sealed class LiftDoorway
{
    /// <summary>How much of a leaf still shows at its jamb when open: a hair over the pack's own parked leaf (0.34), to cover it.</summary>
    public const float Parked = 0.345f;

    /// <summary>The front section reaches this far into its jamb when closed, so no light shows there.</summary>
    public const float InJamb = 0.02f;

    /// <summary>The wall beside each opening is hollow this deep: a leaf may reach no further into it.</summary>
    public const float WallDeep = 0.5f;

    /// <summary>Someone this near opens it: in front of the door, inside the lift, and past either jamb, in yalms.</summary>
    public const float Front = 3f, Inside = 1.5f, Beside = 0.6f;

    /// <summary>And on its floor: from a little under it to a little over a jump, so nobody on the way down the shaft or on another floor does.</summary>
    public const float Under = 0.8f, Over = 2.5f;

    public const float OpenSeconds = 0.6f, CloseSeconds = 1.1f;

    /// <summary>It stays open this long after the last one has gone.</summary>
    public const float StayOpen = 1.5f;

    /// <summary>The ground floor's way up (the bay with the stepping star): the pack's parked leaves at x -16.06.</summary>
    public static LiftDoorway Up() => new("up", x: -16.06f, floor: 0f, z0: -3.17f, z1: -0.86f, foot: -0.02f, width: 0.6025f,
        frontX: -16.041f, backX: -16.079f);

    /// <summary>The club's way down (the bay with the EXIT sign): the pack's parked leaves at x -20.396, its cyan line at -20.392.</summary>
    public static LiftDoorway Down() => new("down", x: -20.40f, floor: 22.87f, z0: -0.24f, z1: 2.317f, foot: 22.81f, width: 0.66425f,
        frontX: -20.373f, backX: -20.417f);

    private bool wanted;
    private float stay;

    private LiftDoorway(string id, float x, float floor, float z0, float z1, float foot, float width, float frontX, float backX)
        => (Id, X, Floor, Z0, Z1, Foot, Width, FrontX, BackX) = (id, x, floor, z0, z1, foot, width, frontX, backX);

    /// <summary>"up" or "down": the models' prefix too.</summary>
    public string Id { get; }

    /// <summary>The door's plane, the floor before it, and the opening's two jambs.</summary>
    public float X { get; }
    public float Floor { get; }
    public float Z0 { get; }
    public float Z1 { get; }

    /// <summary>The leaves' foot, under the floor.</summary>
    public float Foot { get; }

    /// <summary>A section's width. Must match tools/PropBuilder/LiftDoorModel.cs.</summary>
    public float Width { get; }

    /// <summary>The middle of each section's thickness: a's in front of the pack's parked leaf, b's behind it.</summary>
    public float FrontX { get; }
    public float BackX { get; }

    /// <summary>Half the opening: how far each leaf has to reach.</summary>
    public float Half => (Z1 - Z0) / 2;

    /// <summary>How far open, 0 to 1, at an even pace; the leaves ease in and out of it.</summary>
    public float Progress { get; private set; }

    /// <summary>Whether someone standing here opens it.</summary>
    public bool Opens(Vector3 at)
        => at.X >= X - Inside && at.X <= X + Front
           && at.Z >= Z0 - Beside && at.Z <= Z1 + Beside
           && at.Y >= Floor - Under && at.Y <= Floor + Over;

    /// <summary>Who is about, looked at a few times a second.</summary>
    public void Look(IReadOnlyList<Vector3> people)
    {
        wanted = false;
        for (var i = 0; i < people.Count && !wanted; i++)
            wanted = Opens(people[i]);
    }

    /// <summary>A frame's move.</summary>
    public void Step(float seconds)
    {
        if (seconds <= 0f)
            return;
        if (wanted)
            stay = StayOpen;
        else
            stay = MathF.Max(0f, stay - seconds);
        Progress = wanted || stay > 0f
            ? MathF.Min(1f, Progress + (seconds / OpenSeconds))
            : MathF.Max(0f, Progress - (seconds / CloseSeconds));
    }

    /// <summary>Shut at once, with nobody about: the doors of a house just entered.</summary>
    public void Shut() => (wanted, stay, Progress) = (false, 0f, 0f);

    /// <summary>How far each section's leading edge stands from its jamb, towards the middle.</summary>
    public (float A, float B) Reach()
    {
        var e = Progress * Progress * (3f - (2f * Progress));
        return (Lerp(Width - InJamb, Parked, e), Lerp(Half, Parked - 0.005f, e));
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);
}
