using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GridNrootUpdate;

/// <summary>
/// Who is being scanned at the entrance, and where the light is on them: the rule and the motion, no game types in it, so
/// tests/StageShareTests runs it as it is; <see cref="EntranceScanner"/> draws it.
///
/// The house's door is in the ground floor's south wall (z 11.6, its flat panels), and people come in four metres before
/// it: the game stands them at <see cref="Arrival"/>.
/// A unit hangs on the wall either side of it. While someone stands there, each throws a flat fan of laser light that runs
/// up and down them, feet to head and back, at the one height, with a band of light round them there.
/// </summary>
public sealed class EntranceScan
{
    /// <summary>The wall by the door, and the units on it: either side of the opening (x -1.44 to 1.45), facing the room (-z).</summary>
    public const float WallZ = 11.60f;
    public static readonly Vector3[] Units = [new(-1.80f, 2.00f, WallZ), new(1.80f, 2.00f, WallZ)];

    /// <summary>How far off the wall a unit's laser leaves it (tools/PropBuilder/ScannerModel.cs, Aperture).</summary>
    public const float Aperture = 0.092f;

    /// <summary>Where the game stands whoever comes in, facing the room (its own map of the large house: h2i3, planmap.lgb, LVD_entrance_01).</summary>
    public static readonly Vector3 Arrival = new(0f, 0f, 7.58f);

    /// <summary>The entrance, from the wall to a step past <see cref="Arrival"/>: this far either side of the door's middle and this far into the room, on the ground floor.</summary>
    public const float HalfWide = 1.9f, Deep = 5f, Under = 0.8f, Over = 2f;

    /// <summary>Up and down once takes this long: slow and even, never a flicker.</summary>
    public const float SweepSeconds = 3.4f;

    /// <summary>The light comes and goes over this long.</summary>
    public const float FadeSeconds = 0.35f;

    /// <summary>At most this many scanned at once (a full house arriving), the deck's own player always among them.</summary>
    public const int MostPeople = 4;

    // The line runs from just over the floor to just over the head; the fans reach past the person, this far or this share of the way to
    // them if that's more: their light is full until that last share (tools/Scanner, ROWS).
    private const float Lowest = 0.05f, OverHead = 0.04f, Past = 0.45f, PastShare = 0.16f;

    // The trace behind the band: as long as it moves fast, and never quite gone, so turning over at the ends doesn't show.
    private const float LeastTrace = 0.2f;

    /// <summary>Someone in the house: their place on the floor and how tall they stand.</summary>
    public readonly record struct Person(ulong Id, Vector3 At, float Height, bool Own);

    /// <summary>Where a fan stands: from its unit, turned to its person, this wide at its end and this long.</summary>
    public readonly record struct Fan(Vector3 From, Quaternion Turn, float Width, float Length);

    /// <summary>One person being scanned.</summary>
    public sealed class Scan
    {
        internal Scan(Person person) => Who = person;

        public Person Who { get; internal set; }

        internal bool Here { get; set; } = true;

        internal float Seconds { get; set; }

        /// <summary>How lit it is, 0 to 1.</summary>
        public float Level { get; internal set; }

        private float Turn => MathF.Tau * Seconds / SweepSeconds;

        /// <summary>The line's height over the person's floor.</summary>
        public float Line => Lowest + ((Who.Height + OverHead - Lowest) * (0.5f - (0.5f * MathF.Cos(Turn))));

        /// <summary>How long the trace behind the band is, of its full length; negative on the way down, when it hangs over it.</summary>
        public float Trace
        {
            get
            {
                var speed = MathF.Sin(Turn);
                return MathF.CopySign(MathF.Max(MathF.Abs(speed), LeastTrace), speed);
            }
        }

        /// <summary>The band's radius round them.</summary>
        public float Round => 0.16f + (0.16f * Who.Height);

        /// <summary>The fan from a unit to the line on them.</summary>
        public Fan FanFrom(Vector3 unit)
        {
            var from = unit - new Vector3(0f, 0f, Aperture);
            var to = Who.At + new Vector3(0f, Line, 0f) - from;
            // Right against the wall under a unit, the fan still has somewhere to go.
            var far = MathF.Max(to.Length(), 0.3f);
            var along = to.LengthSquared() > 1e-4f ? Vector3.Normalize(to) : -Vector3.UnitZ;
            var turn = Quaternion.Concatenate(
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.Asin(Math.Clamp(along.Y, -1f, 1f))),
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(along.X, along.Z)));
            var length = far + MathF.Max(Past, PastShare * far);
            return new Fan(from, Quaternion.Normalize(turn), ((2f * Round) + 0.25f) * length / far, length);
        }
    }

    private readonly List<Scan> scans = [];

    /// <summary>Everyone being scanned, and those whose light is still fading.</summary>
    public IReadOnlyList<Scan> Scans => scans;

    /// <summary>Whether someone standing here is at the entrance.</summary>
    public static bool AtEntrance(Vector3 at)
        => MathF.Abs(at.X) <= HalfWide && at.Z <= WallZ + 0.5f && at.Z >= WallZ - Deep && at.Y >= -Under && at.Y <= Over;

    /// <summary>Who is where now: those at the entrance are scanned, the rest let go.</summary>
    public void Look(IEnumerable<Person> people)
    {
        foreach (var scan in scans)
            scan.Here = false;
        foreach (var person in people.Where(p => AtEntrance(p.At)).OrderByDescending(p => p.Own).ThenBy(p => p.Id))
        {
            if (scans.FirstOrDefault(s => s.Who.Id == person.Id) is { } known)
            {
                known.Who = person;
                known.Here = true;
            }
            else if (scans.Count < MostPeople || (person.Own && scans.Count <= MostPeople))
            {
                scans.Add(new Scan(person));
            }
        }
    }

    /// <summary>The light moved on by a frame.</summary>
    public void Step(float seconds)
    {
        for (var i = scans.Count - 1; i >= 0; i--)
        {
            var scan = scans[i];
            scan.Seconds = (scan.Seconds + seconds) % SweepSeconds;
            scan.Level = Math.Clamp(scan.Level + ((scan.Here ? seconds : -seconds) / FadeSeconds), 0f, 1f);
            if (!scan.Here && scan.Level <= 0f)
                scans.RemoveAt(i);
        }
    }

    /// <summary>Nobody: elsewhere, switched off, a loading screen.</summary>
    public void Clear() => scans.Clear();

    // Each tribe's shortest and tallest, men then women, in yalms (the game's own character-creation heights, rounded).
    private static readonly (float Least, float Most, float LeastWoman, float MostWoman)[] Tribes =
    [
        (1.68f, 1.82f, 1.57f, 1.70f), (1.85f, 2.00f, 1.73f, 1.88f), // Midlander, Highlander
        (1.94f, 2.10f, 1.84f, 1.98f), (1.94f, 2.10f, 1.84f, 1.98f), // Elezen
        (0.87f, 0.97f, 0.87f, 0.97f), (0.87f, 0.97f, 0.87f, 0.97f), // Lalafell
        (1.59f, 1.73f, 1.50f, 1.62f), (1.59f, 1.73f, 1.50f, 1.62f), // Miqo'te
        (2.14f, 2.30f, 1.92f, 2.23f), (2.14f, 2.30f, 1.92f, 2.23f), // Roegadyn
        (2.03f, 2.17f, 1.46f, 1.59f), (2.03f, 2.17f, 1.46f, 1.59f), // Au Ra
        (1.96f, 2.12f, 1.84f, 1.99f), (1.96f, 2.12f, 1.84f, 1.99f), // Hrothgar
        (1.74f, 1.88f, 1.79f, 1.91f), (1.74f, 1.88f, 1.79f, 1.91f), // Viera
    ];

    /// <summary>How tall a character stands, from their tribe (1 to 16), sex and height setting (0 to 100); a Midlander's for any other.</summary>
    public static float HeightOf(int tribe, bool woman, int setting)
    {
        var (least, most, leastWoman, mostWoman) = Tribes[tribe >= 1 && tribe <= Tribes.Length ? tribe - 1 : 0];
        var share = Math.Clamp(setting, 0, 100) / 100f;
        return woman ? leastWoman + ((mostWoman - leastWoman) * share) : least + ((most - least) * share);
    }
}
