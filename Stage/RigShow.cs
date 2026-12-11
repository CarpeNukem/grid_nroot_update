using System;
using System.Numerics;

namespace GridNrootUpdate.Stage;

/// <summary>What the moving heads do.</summary>
internal enum RigProgram
{
    /// <summary>Straight down onto the stage, barely moving.</summary>
    Down,

    /// <summary>Fanned out over the crowd, swaying together.</summary>
    Fan,

    /// <summary>Each draws a circle on the crowd's floor, one after another.</summary>
    Circles,

    /// <summary>Neighbours sweep the crowd in opposite directions, crossing in the middle.</summary>
    Crossfire,

    /// <summary>A new spot on every beat, each head jumping there as fast as it turns.</summary>
    Jump,

    /// <summary>All on the DJ, breathing in and out.</summary>
    OnTheDj,

    /// <summary>Big figure eights over the whole room.</summary>
    Ballyhoo,

    /// <summary>
    /// Each head pointing away from the stage's middle, through itself: the beams a star's rays, opening out and closing
    /// in, the star turning a little either way (the owner, 2026-12-11: "a pattern where all lights look outside of
    /// middle of stage"). Last, so the shared show's and the presets' programs keep their places.
    /// </summary>
    Burst,
}

/// <summary>What the lasers do.</summary>
internal enum LaserProgram
{
    Off,

    /// <summary>Each laser's beams fanned out, the fan opening and closing and swinging slowly.</summary>
    Fan,

    /// <summary>The beams close together, scanning side to side, neighbouring lasers the opposite way.</summary>
    Scan,

    /// <summary>The beams round a cone that turns, a tunnel of light out over the crowd.</summary>
    Tunnel,

    /// <summary>The fan's beams rising and falling one after another, a ripple running across them.</summary>
    Wave,

    /// <summary>The beams spread wide into a sheet of light, the sheet tilting slowly up and down over the crowd's heads.</summary>
    Sheet,
}

/// <summary>
/// A laser as hung: its window (<paramref name="At"/>), the way its beams point at rest (+z turned by
/// <paramref name="Yaw"/>, <paramref name="Tilt"/> radians below level: on the crowd's floor, not far past the room), the
/// most its beams may point down (so the one behind the DJ never sweeps through their head), and how far its programs
/// may turn its beams either way from rest (so the side ones never sweep across the DJ: infinity, as far as they like).
/// </summary>
internal readonly record struct LaserMount(string Id, Vector3 At, float Yaw, float Tilt, float MostTilt, float PanLeast, float PanMost)
{
    /// <summary>A program's turn from rest, squeezed smoothly to fit between <see cref="PanLeast"/> and <see cref="PanMost"/>.</summary>
    public float Pan(float pan)
        => pan < 0f && float.IsFinite(PanLeast) ? PanLeast * MathF.Tanh(pan / PanLeast)
            : pan > 0f && float.IsFinite(PanMost) ? PanMost * MathF.Tanh(pan / PanMost)
            : pan;
}

/// <summary>A box beams stop at (a truss tower, a span, a speaker): its middle, half its size along its own axes, and its turn about +y.</summary>
internal readonly record struct Solid(Vector3 Centre, Vector3 Half, float Yaw)
{
    /// <summary>The box moved by <paramref name="shift"/>.</summary>
    public Solid Moved(Vector3 shift) => this with { Centre = Centre + shift };

    /// <summary>How far along a ray it enters the box grown by <paramref name="grow"/> all round: infinity when it misses, or starts inside.</summary>
    public float Enter(Vector3 from, Vector3 direction, float grow = 0f)
    {
        var back = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -Yaw);
        var half = Half + new Vector3(grow);
        return RigPlace.Enter(Vector3.Transform(from - Centre, back), Vector3.Transform(direction, back), -half, half);
    }
}

/// <summary>Where a rig hangs and what its lights can aim at, in the world (yalms).</summary>
internal sealed class RigPlace
{
    public required string Name { get; init; }

    /// <summary>Each fixture's clamp under the truss, and its base's turn about the vertical (its display faces +z turned by it).</summary>
    public required (string Id, Vector3 At, float Yaw)[] Mounts { get; init; }

    /// <summary>The lasers: where each one's beams start and where they rest.</summary>
    public LaserMount[] Lasers { get; init; } = [];

    /// <summary>Where a haze sits: the middle of the stage's floor (or the floor's, with no stage).</summary>
    public Vector3 HazeAt { get; init; }

    /// <summary>Where the DJ stands, on the stage's floor.</summary>
    public required Vector3 Dj { get; init; }

    /// <summary>The middle of the crowd, on its floor, and how far it spreads from there.</summary>
    public required Vector3 Crowd { get; init; }

    public required float CrowdRadius { get; init; }

    /// <summary>The stage's top, a rectangle (x and z) at a height, that beams pointing down land on; empty when there is none.</summary>
    public Vector3 StageMin { get; init; }

    public Vector3 StageMax { get; init; }

    /// <summary>The floor everything else lands on.</summary>
    public required float FloorY { get; init; }

    /// <summary>What beams stop at: the truss's towers and spans, and its speakers.</summary>
    public Solid[] Blockers { get; init; } = [];

    /// <summary>The speaker wall's stacks' boxes, which beams stop at only while <see cref="Stands"/> says that stack stands.</summary>
    public (string Id, Solid Box)[] Walls { get; init; } = [];

    public Func<string, bool>? Stands { get; init; }

    /// <summary>The stage's front edge, for the spectrum along it (the venue's stage only).</summary>
    public StageEdge? Edge { get; init; }

    /// <summary>Where the moments and atmosphere stand (the venue's stage only).</summary>
    public StageMomentSpots? Moments { get; init; }

    /// <summary>
    /// How far from <paramref name="from"/> along <paramref name="direction"/> to the stage, the floor or anything in
    /// <see cref="Blockers"/> (at most <paramref name="most"/>).
    /// </summary>
    public float Throw(Vector3 from, Vector3 direction, float most = 40f)
    {
        var reach = most;
        if (direction.Y < -1e-3f)
        {
            reach = MathF.Min(reach, MathF.Max(0f, (from.Y - FloorY) / -direction.Y));
            if (StageMax.X > StageMin.X)
            {
                var down = (from.Y - StageMax.Y) / -direction.Y;
                if (down > 0f)
                {
                    var at = from + direction * down;
                    if (at.X >= StageMin.X && at.X <= StageMax.X && at.Z >= StageMin.Z && at.Z <= StageMax.Z)
                        reach = MathF.Min(reach, down);
                }
            }
        }
        foreach (var solid in Blockers)
            reach = MathF.Min(reach, solid.Enter(from, direction));
        foreach (var (id, box) in Walls)
            if (Stands?.Invoke(id) == true)
                reach = MathF.Min(reach, box.Enter(from, direction));
        return reach;
    }

    /// <summary>How far along a ray it enters a box: infinity when it misses it, or starts inside it.</summary>
    public static float Enter(Vector3 from, Vector3 direction, Vector3 min, Vector3 max)
    {
        float near = 0f, far = float.PositiveInfinity;
        for (var axis = 0; axis < 3; axis++)
        {
            float o = from[axis], d = direction[axis], lo = min[axis], hi = max[axis];
            if (MathF.Abs(d) < 1e-7f)
            {
                if (o < lo || o > hi)
                    return float.PositiveInfinity;
                continue;
            }
            var t1 = (lo - o) / d;
            var t2 = (hi - o) / d;
            if (t1 > t2)
                (t1, t2) = (t2, t1);
            near = MathF.Max(near, t1);
            far = MathF.Min(far, t2);
            if (near > far)
                return float.PositiveInfinity;
        }
        return near > 0f ? near : float.PositiveInfinity;
    }
}

/// <summary>
/// The moving heads' show: where each head aims, as a point in the world, from the beat. Every head is driven from the
/// same beat count, so the rig moves together and on the music; the heads themselves turn no faster than their motors
/// (<see cref="HeadMotion"/>).
/// </summary>
internal static class RigShow
{
    /// <summary>The point fixture <paramref name="index"/> of <paramref name="count"/> aims at, <paramref name="beats"/> into the music.</summary>
    public static Vector3 Aim(RigProgram program, RigPlace place, int index, int count, double beats)
    {
        var crowd = place.Crowd;
        var r = place.CrowdRadius;
        var spread = count > 1 ? (index / (float)(count - 1)) * 2f - 1f : 0f;   // -1 .. 1 along the rig
        var side = CrowdSide(place);
        var deep = Vector3.Normalize(new Vector3(crowd.X - place.Dj.X, 0f, crowd.Z - place.Dj.Z) + new Vector3(1e-4f, 0f, 0f));
        var phase = index / (float)Math.Max(1, count);
        var b = (float)(beats % 4096.0);

        switch (program)
        {
            case RigProgram.Down:
            {
                // Straight down from the mount, a hand's breadth of drift.
                var mount = place.Mounts[index % place.Mounts.Length].At;
                var drift = 0.25f * new Vector3(MathF.Sin(Tau(b, 16f) + phase * 6f), 0f, MathF.Cos(Tau(b, 16f) + phase * 6f));
                return new Vector3(mount.X, mount.Y - place.Throw(mount, -Vector3.UnitY), mount.Z) + drift;
            }
            case RigProgram.Fan:
            {
                var sway = 0.35f * r * MathF.Sin(Tau(b, 16f));
                return crowd + side * (spread * r * 0.9f + sway) + deep * (0.25f * r * MathF.Sin(Tau(b, 8f)));
            }
            case RigProgram.Circles:
            {
                var home = crowd + side * (spread * r * 0.6f);
                var a = Tau(b, 8f) + phase * MathF.Tau;
                return home + (side * MathF.Cos(a) + deep * MathF.Sin(a)) * (0.35f * r);
            }
            case RigProgram.Crossfire:
            {
                var way = index % 2 == 0 ? 1f : -1f;
                return crowd + side * (way * 0.9f * r * MathF.Sin(Tau(b, 8f))) + deep * (spread * 0.4f * r);
            }
            case RigProgram.Jump:
            {
                // A spot of its own on every beat, from the beat's number and the head's (no random state to keep).
                var beat = (long)Math.Floor(beats);
                var u = Hash(beat, index, 1) * 2f - 1f;
                var v = Hash(beat, index, 2) * 2f - 1f;
                return crowd + side * (u * r) + deep * (v * r * 0.7f);
            }
            case RigProgram.Burst:
            {
                // Out from the middle of the heads (the stage's, as hung) through this one; one at the middle faces the crowd.
                var mount = place.Mounts[index % place.Mounts.Length].At;
                var middle = Vector3.Zero;
                foreach (var m in place.Mounts)
                    middle += m.At;
                middle /= place.Mounts.Length;
                var outward = new Vector3(mount.X - middle.X, 0f, mount.Z - middle.Z);
                outward = outward.LengthSquared() > 0.01f ? Vector3.Normalize(outward) : deep;
                // The star turns up to 20° either way over 16 beats, and opens (from 50° below level to 15°) and closes over 8.
                var twist = 20f * MathF.PI / 180f * MathF.Sin(Tau(b, 16f));
                outward = Vector3.Transform(outward, Quaternion.CreateFromAxisAngle(Vector3.UnitY, twist));
                var open = 0.5f + 0.5f * MathF.Sin(Tau(b, 8f));
                var tilt = (50f - 35f * open) * MathF.PI / 180f;
                return mount + (outward * MathF.Cos(tilt) - Vector3.UnitY * MathF.Sin(tilt)) * 10f;
            }
            case RigProgram.OnTheDj:
            {
                var breathe = 0.5f + 0.5f * MathF.Sin(Tau(b, 8f));
                var a = phase * MathF.Tau;
                return place.Dj + new Vector3(MathF.Cos(a), 0f, MathF.Sin(a)) * (0.3f + 1.8f * breathe);
            }
            default: // Ballyhoo
            {
                // Two bars round: in one, the heads lag well behind (their motors can't keep up at 128 BPM).
                var a = Tau(b, 8f) + phase * MathF.Tau;
                return crowd + side * (1.1f * r * MathF.Sin(a)) + deep * (0.8f * r * MathF.Sin(2f * a) / 2f + 0.2f * r * spread);
            }
        }
    }

    /// <summary>The yaw (+z turned by it) and the tilt below level that point from <paramref name="from"/> at <paramref name="to"/>.</summary>
    public static (float Yaw, float Tilt) AimAt(Vector3 from, Vector3 to)
    {
        var d = to - from;
        return (MathF.Atan2(d.X, d.Z), MathF.Atan2(-d.Y, MathF.Sqrt(d.X * d.X + d.Z * d.Z)));
    }

    /// <summary>The most <see cref="Laser"/> tilts a beam down from its rest (Tunnel's 9°).</summary>
    public const float LaserTiltSwing = 9f * MathF.PI / 180f;

    /// <summary>
    /// Beam <paramref name="beam"/> of <paramref name="beams"/> of laser <paramref name="laser"/>: its turn from the
    /// laser's facing (pan, about the vertical) and how far below level it points (tilt), both radians, in the same sense
    /// as <see cref="HeadMotion.Direction"/>, round the laser's resting tilt <paramref name="rest"/>. Lasers turn
    /// instantly (mirrors), so these are used as they are.
    /// </summary>
    public static (float Pan, float Tilt) Laser(LaserProgram program, int laser, int beam, int beams, float rest, double beats)
    {
        var b = (float)(beats % 4096.0);
        var spread = beams > 1 ? beam / (float)(beams - 1) * 2f - 1f : 0f;
        var way = laser % 2 == 0 ? 1f : -1f;
        const float Degree = MathF.PI / 180f;
        switch (program)
        {
            case LaserProgram.Scan:
                return (way * 40f * Degree * MathF.Sin(Tau(b, 4f)) + spread * 3f * Degree, rest + spread * 2f * Degree);
            case LaserProgram.Tunnel:
            {
                var a = Tau(b, 8f) * way + beam * MathF.Tau / Math.Max(1, beams);
                return (14f * Degree * MathF.Cos(a), rest + 9f * Degree * MathF.Sin(a));
            }
            case LaserProgram.Wave:
                return (spread * 24f * Degree, rest + 7f * Degree * MathF.Sin(Tau(b, 4f) * way + spread * MathF.PI));
            case LaserProgram.Sheet:
                return (spread * 38f * Degree + 6f * Degree * MathF.Sin(Tau(b, 16f) + laser), rest + 8f * Degree * MathF.Sin(Tau(b, 8f)));
            default: // Fan
            {
                var width = (18f + 14f * MathF.Sin(Tau(b, 8f))) * Degree;
                var swing = 15f * Degree * MathF.Sin(Tau(b, 16f) + laser * 1.3f);
                return (swing + spread * width, rest + 5f * Degree * MathF.Sin(Tau(b, 8f) + laser));
            }
        }
    }

    /// <summary>The crowd's width: across the line from the DJ to the crowd, flat.</summary>
    private static Vector3 CrowdSide(RigPlace place)
    {
        var toCrowd = new Vector3(place.Crowd.X - place.Dj.X, 0f, place.Crowd.Z - place.Dj.Z);
        if (toCrowd.LengthSquared() < 1e-6f)
            return Vector3.UnitX;
        toCrowd = Vector3.Normalize(toCrowd);
        return new Vector3(-toCrowd.Z, 0f, toCrowd.X);
    }

    /// <summary>An angle that goes once round every <paramref name="period"/> beats.</summary>
    private static float Tau(float beats, float period) => MathF.Tau * (beats % period) / period;

    /// <summary>0 to 1 from a few whole numbers, the same everywhere.</summary>
    private static float Hash(long a, int b, int c)
    {
        unchecked
        {
            var h = (ulong)a * 0x9E3779B97F4A7C15UL ^ (ulong)(b + 1) * 0xC2B2AE3D27D4EB4FUL ^ (ulong)(c + 7) * 0x165667B19E3779F9UL;
            h ^= h >> 33;
            h *= 0xFF51AFD7ED558CCDUL;
            h ^= h >> 33;
            return (h >> 40) / (float)(1UL << 24);
        }
    }
}

/// <summary>
/// One hung moving head's pan and tilt, turned towards where it should aim no faster than a real one's motors.
///
/// The head's beam, in its mount's frame (y up, the base's front +z): turned by the tilt about x, then by the pan about
/// y, the beam (+z) points along (cos t sin p, -sin t, cos t cos p). Tilt 0 is level, towards the base's front at pan 0;
/// a quarter turn is straight down; half a turn is level the other way. Every aim has two ways to reach it (pan half a
/// turn round, tilt mirrored), and the one nearer where the head is now is taken, so the head never spins round to pass
/// under itself, as a real one doesn't.
/// </summary>
internal sealed class HeadMotion
{
    // Pan ±270° and tilt a little past level either side, as hung heads go.
    public const float PanLimit = 1.5f * MathF.PI, TiltLeast = -0.35f, TiltMost = MathF.PI + 0.35f;

    // How fast the motors turn, in radians a second, and how quickly they settle on a target (the spring's rate).
    public const float PanSpeed = 4.2f, TiltSpeed = 4.6f, Settle = 14f;

    private float panSpeed, tiltSpeed;

    public float Pan { get; private set; }

    /// <summary>Straight down to start with.</summary>
    public float Tilt { get; private set; } = MathF.PI / 2f;

    /// <summary>Where the beam points now, in the mount's frame.</summary>
    public Vector3 Beam => Direction(Pan, Tilt);

    public static Vector3 Direction(float pan, float tilt)
        => new(MathF.Cos(tilt) * MathF.Sin(pan), -MathF.Sin(tilt), MathF.Cos(tilt) * MathF.Cos(pan));

    /// <summary>The pan and tilt that point the beam along <paramref name="direction"/> (mount frame), nearest these.</summary>
    public static (float Pan, float Tilt) Solve(Vector3 direction, float pan, float tilt)
    {
        if (direction.LengthSquared() < 1e-8f)
            return (pan, tilt);
        direction = Vector3.Normalize(direction);
        var level = MathF.Sqrt(direction.X * direction.X + direction.Z * direction.Z);
        var tiltA = MathF.Atan2(-direction.Y, level);
        // Straight down (or up), any pan will do: keep this one.
        var panA = level < 1e-4f ? pan : MathF.Atan2(direction.X, direction.Z);
        var best = (Pan: pan, Tilt: tilt);
        var bestCost = float.MaxValue;
        foreach (var (p0, t) in new[] { (panA, tiltA), (panA + MathF.PI, MathF.PI - tiltA) })
        {
            if (t < TiltLeast || t > TiltMost)
                continue;
            // The pan's turns nearest the head's own, within its limit.
            var p = p0 + MathF.Tau * MathF.Round((pan - p0) / MathF.Tau);
            foreach (var candidate in new[] { p, p - MathF.Tau, p + MathF.Tau })
            {
                if (MathF.Abs(candidate) > PanLimit)
                    continue;
                var cost = MathF.Abs(candidate - pan) / PanSpeed + MathF.Abs(t - tilt) / TiltSpeed;
                if (cost < bestCost)
                    (bestCost, best) = (cost, (candidate, t));
            }
        }
        return best;
    }

    /// <summary>Turns towards <paramref name="direction"/> (mount frame) for <paramref name="dt"/> seconds.</summary>
    public void Step(Vector3 direction, float dt)
    {
        var (pan, tilt) = Solve(direction, Pan, Tilt);
        // In small steps, so a slow frame doesn't overshoot.
        var left = Math.Clamp(dt, 0f, 0.25f);
        while (left > 0f)
        {
            var h = MathF.Min(left, 1f / 120f);
            left -= h;
            Pan = Follow(Pan, pan, ref panSpeed, PanSpeed, h);
            Tilt = Follow(Tilt, tilt, ref tiltSpeed, TiltSpeed, h);
        }
    }

    /// <summary>Puts it there at once (on hanging).</summary>
    public void Snap(Vector3 direction)
    {
        (Pan, Tilt) = Solve(direction, Pan, Tilt);
        panSpeed = tiltSpeed = 0f;
    }

    /// <summary>A spring that settles without overshooting, its speed capped at the motor's.</summary>
    private static float Follow(float at, float target, ref float speed, float most, float h)
    {
        var accel = Settle * Settle * (target - at) - 2f * Settle * speed;
        speed = Math.Clamp(speed + accel * h, -most, most);
        return at + speed * h;
    }
}
