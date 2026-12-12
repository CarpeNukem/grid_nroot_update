using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using GridNrootUpdate.WorldProps;

namespace GridNrootUpdate;

/// <summary>
/// The club's lift doors that open for whoever walks up (the owner, 2026-12-12: "when character goes to elevator door -
/// it opens", "only for ones that go UP from bottom and DOWN from rooftop"): the ground floor's way up and the club's
/// way down. The two arrival doors have the same look and never open ("all elevator doors to look like that but keep
/// only those two openable").
///
/// Drawn by this deck alone, over the doors the pack has there: a guest without the deck sees the pack's own, the two
/// ways on open and the two arrivals shut, as before. The doors stop nobody. Each deck opens them for everyone it can see, so they move at about the same time
/// on every screen with nothing sent. The models are built by tools/PropBuilder ("liftdoors") into
/// WorldProps/Assets/Lift; where the leaves are is <see cref="LiftDoorway"/>'s.
/// </summary>
internal sealed class LiftDoors : IDisposable
{
    // Must match tools/PropBuilder/LiftDoorModel.cs (Folder and Prefix).
    private const string Folder = "bgcommon/hou/indoor/general/1388";
    private const string Prefix = "grid_lift2_";

    // The cyan line over the club's doors: the pack's own glows 1.2 in its shader, not seen side by side yet.
    private const float LineGlow = 1f;

    private const float LookEvery = 0.1f;

    private static readonly PartPose[] Still = [PartPose.AtFurnishing];

    private readonly LiftDoorway[] doors = [LiftDoorway.Up(), LiftDoorway.Down()];
    private readonly ShutDoorway[] shut = [ShutDoorway.Ground, ShutDoorway.Club];
    private readonly string[] models;
    private readonly List<FurnitureSpot> spots = [];
    private readonly Dictionary<string, Leaf> leaves = [];
    private readonly List<Vector3> people = [];
    private readonly WorldProp prop;
    private float sinceLook;

    /// <summary>One leaf: its door, which way it reaches from its jamb, and its two models' places this frame.</summary>
    private sealed record Leaf(LiftDoorway Door, int FirstModel, float Towards, PartPose[] Poses);

    /// <param name="wanted">Whether the doors are wanted here and now (at the venue). Asked every frame.</param>
    public LiftDoors(Func<bool> wanted)
    {
        models = doors.SelectMany(door => new[] { door.Id + "_a", door.Id + "_b" }).Concat(shut.Select(door => door.Id)).ToArray();
        for (var d = 0; d < doors.Length; d++)
        {
            var door = doors[d];
            // The leaf at the lower z reaches towards +z as built; the far one is turned half round.
            Add(door, d * 2, 1f, "lift_" + door.Id + "_1", door.Z0, 0f);
            Add(door, d * 2, -1f, "lift_" + door.Id + "_2", door.Z1, MathF.PI);
        }
        foreach (var door in shut)
            spots.Add(new FurnitureSpot("lift_" + door.Id, spots.Count + 1, new Vector3(door.X, door.Foot, door.Middle), 0f));

        // Before the prop's own, so this frame's places are ready when it asks.
        PluginService.Framework.Update += OnUpdate;
        prop = new WorldProp(
            new PropSpec
            {
                Tag = "GridLiftDoors",
                Folder = Folder,
                Prefix = Prefix,
                FurnitureIds = [],
                Models = models,
                Textures = ["steel_d", "steel_n", "steel_s", "trim_d", "trim_s", "flat_n"],
                Materials =
                [
                    new PropMaterial("steel", "steel_d", "steel_n", "steel_s"),
                    new PropMaterial("trim", "trim_d", "flat_n", "trim_s", LineGlow),
                ],
                Resource = Embedded,
                HideFurnishing = false,
                ShouldShow = () => wanted() && VenueHouse.OnItsFloors,
                Places = () => spots,
                ModelsAt = spot => leaves.TryGetValue(spot.Id, out var leaf) ? [leaf.FirstModel, leaf.FirstModel + 1] : [Array.IndexOf(models, spot.Id["lift_".Length..])],
                PosesByUse = true,
                Poses = spot => leaves.TryGetValue(spot.Id, out var leaf) ? leaf.Poses : Still,
            },
            PluginService.PluginInterface,
            PluginService.Framework,
            PluginService.Condition,
            PluginService.ClientState,
            PluginService.Data,
            PluginService.Log);
    }

    /// <summary>Off: the deck's doors go, and the pack's own show again.</summary>
    public bool Enabled
    {
        get => prop.Enabled;
        set => prop.Enabled = value;
    }

    /// <summary>What the doors are doing, a line each, for the debug command.</summary>
    public string Status()
        => prop.Status() + "\n" + string.Join("\n", doors.Select(door => $"  way {door.Id}: {door.Progress:P0} open, {people.Count(door.Opens)} of {people.Count} people at it"));

    private void Add(LiftDoorway door, int firstModel, float towards, string id, float jamb, float turn)
    {
        spots.Add(new FurnitureSpot(id, spots.Count + 1, new Vector3(door.X, door.Foot, jamb), turn));
        var leaf = new Leaf(door, firstModel, towards, new PartPose[2]);
        leaves[id] = leaf;
        Place(leaf);
    }

    /// <summary>A leaf's two sections where its door has them, in the leaf's own frame (its x turns round with it).</summary>
    private static void Place(Leaf leaf)
    {
        var (a, b) = leaf.Door.Reach();
        leaf.Poses[0] = new PartPose(new Vector3((leaf.Door.FrontX - leaf.Door.X) * leaf.Towards, 0f, a), Quaternion.Identity);
        leaf.Poses[1] = new PartPose(new Vector3((leaf.Door.BackX - leaf.Door.X) * leaf.Towards, 0f, b), Quaternion.Identity);
    }

    private void OnUpdate(IFramework framework)
    {
        // Nothing stands (elsewhere, switched off, a loading screen): shut, ready for the next time.
        if (!prop.Enabled || prop.StandingObjects == 0 || VenueHouse.Loading)
        {
            people.Clear();
            sinceLook = LookEvery;
            foreach (var door in doors)
                door.Shut();
        }
        else
        {
            // No more than a slow frame's worth, so a hitch never throws a door open or shut.
            var seconds = Math.Clamp((float)framework.UpdateDelta.TotalSeconds, 0f, 0.1f);
            sinceLook += seconds;
            if (sinceLook >= LookEvery)
            {
                sinceLook = 0f;
                people.Clear();
                foreach (var obj in PluginService.Objects)
                {
                    if (obj is IPlayerCharacter)
                        people.Add(obj.Position);
                }
                foreach (var door in doors)
                    door.Look(people);
            }
            foreach (var door in doors)
                door.Step(seconds);
        }
        foreach (var leaf in leaves.Values)
            Place(leaf);
    }

    /// <summary>One of the doors' files, embedded as lift/name (see the .csproj).</summary>
    private static byte[] Embedded(string name)
    {
        using var stream = typeof(LiftDoors).Assembly.GetManifestResourceStream("lift/" + name)
                           ?? throw new InvalidOperationException($"{name} isn't in the deck: build it with tools/PropBuilder (liftdoors) into WorldProps/Assets/Lift.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public void Dispose()
    {
        PluginService.Framework.Update -= OnUpdate;
        prop.Dispose();
    }
}
