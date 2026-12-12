using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using GridNrootUpdate.Stage;
using GridNrootUpdate.WorldProps;

namespace GridNrootUpdate;

/// <summary>
/// The entrance's laser scanner (the owner, 2026-12-12: "while you stand on the entrance, laser scanner from wall scanning
/// you"): a slim unit on the wall either side of the door, each throwing a fan of red laser light that runs up and down
/// whoever stands there, for as long as they do.
///
/// This deck alone draws it, over an empty wall: nothing in the venue mod changes. Each deck scans everyone it can see,
/// so people with the deck see each other scanned, at about the same time, with nothing sent. Who is scanned and where the
/// light is are <see cref="EntranceScan"/>'s. The units are built by tools/PropBuilder ("scanner"), their light by
/// tools/Scanner, both into WorldProps/Assets/Scanner.
/// </summary>
internal sealed class EntranceScanner : IDisposable
{
    // Must match tools/PropBuilder/ScannerModel.cs (Folder and Prefix).
    private const string Folder = "bgcommon/hou/indoor/general/1388";
    private const string Prefix = "grid_scan1_";

    // Must match WorldProps/Assets/Scanner/scanner.json.
    private const string FanEffect = "vfx/gridstage/scan_fan2.avfx", RingEffect = "vfx/gridstage/scan_ring2.avfx", LensEffect = "vfx/gridstage/stage_lens.avfx";

    // The light's colour; the effects are white. The fans are 2.6 bright at 1, as the stage's lasers are.
    private static readonly Vector3 Red = new(1f, 0.05f, 0.06f);
    private const float FanLight = 0.85f, RingLight = 0.9f;

    // A unit's lens: how large its glow is (of the stage's 0.3 lens), and how bright, waiting and scanning.
    private const float LensSize = 0.28f, LensWaiting = 0.25f, LensScanning = 1f;

    private const float LookEvery = 0.1f;

    // Characters in the world are the object table's first 200; after them come the copies group pose makes of them.
    private const int WorldObjects = 200;

    private sealed class Light
    {
        public readonly StageRig.Spawned[] Fans = EntranceScan.Units.Select(_ => new StageRig.Spawned()).ToArray();
        public readonly StageRig.Spawned Ring = new();

        public void Remove()
        {
            foreach (var fan in Fans)
                fan.Remove();
            Ring.Remove();
        }
    }

    private readonly EntranceScan scan = new();
    private readonly List<EntranceScan.Person> people = [];
    private readonly Dictionary<EntranceScan.Scan, Light> lights = [];
    private readonly StageRig.Spawned[] lenses = EntranceScan.Units.Select(_ => new StageRig.Spawned()).ToArray();
    private readonly StageEffectFiles files = new("GridScanner", ["stageeffects/scanner.json"], probes: false, inBackground: true);
    private readonly Func<bool> wanted;
    private readonly WorldProp units;
    private float sinceLook = LookEvery;
    private bool broken;

    /// <param name="wanted">Whether it is wanted here and now (at the venue). Asked every frame.</param>
    public EntranceScanner(Func<bool> wanted)
    {
        this.wanted = wanted;
        // On the wall, turned to face the room.
        var spots = EntranceScan.Units.Select((at, i) => new FurnitureSpot($"scanner_{i + 1}", i + 1, at, MathF.PI)).ToList();
        units = new WorldProp(
            new PropSpec
            {
                Tag = "GridScannerUnits",
                Folder = Folder,
                Prefix = Prefix,
                FurnitureIds = [],
                Models = ["unit"],
                Textures = ["unit_d", "unit_n", "unit_s"],
                Materials = [new PropMaterial("unit", "unit_d", "unit_n", "unit_s")],
                Resource = Embedded,
                HideFurnishing = false,
                BothSides = false,
                ShouldShow = () => wanted() && VenueHouse.OnItsFloors,
                Places = () => spots,
            },
            PluginService.PluginInterface,
            PluginService.Framework,
            PluginService.Condition,
            PluginService.ClientState,
            PluginService.Data,
            PluginService.Log);
        PluginService.Framework.Update += OnUpdate;
    }

    /// <summary>Off: the units go from the wall, and their light.</summary>
    public bool Enabled
    {
        get => units.Enabled;
        set
        {
            units.Enabled = value;
            broken = false;
        }
    }

    /// <summary>What it is doing, a line each, for the debug command.</summary>
    public string Status()
        => $"{units.Status()}\nlight: {files.State}\n" +
           (scan.Scans.Count == 0 ? "nobody at the entrance." : string.Join("\n", scan.Scans.Select(s => $"scanning someone {s.Who.Height:0.00} tall, the line at {s.Line:0.00}, {s.Level:P0} lit")));

    private void OnUpdate(IFramework framework)
    {
        if (broken)
            return;
        try
        {
            Update(Math.Clamp((float)framework.UpdateDelta.TotalSeconds, 0f, 0.1f));
        }
        catch (Exception exception)
        {
            // Not tried again every frame: off until it is switched on again.
            broken = true;
            PluginService.Log.Warning(exception, "[scanner] The entrance's scanner failed; its light is off.");
            Dark();
        }
    }

    private void Update(float seconds)
    {
        // With the units up, so the light always has something to come from; down on a loading screen, while the scene
        // still holds it.
        if (!units.Enabled || units.StandingObjects == 0 || VenueHouse.Loading || !wanted() || !VenueHouse.OnItsFloors)
        {
            Dark();
            return;
        }

        // Penumbra restarted: served again, and the light made again from it.
        if (files.TakeRestart())
            RemoveLight();
        if (!files.Ensure())
            return;

        // Often enough to catch someone coming in; every frame while anyone is scanned, so the light stays on them.
        sinceLook += seconds;
        if (sinceLook >= LookEvery || scan.Scans.Count > 0)
        {
            sinceLook = 0f;
            Look();
        }
        scan.Step(seconds);
        Draw();
    }

    private void Look()
    {
        people.Clear();
        var own = PluginService.Objects.LocalPlayer?.GameObjectId;
        foreach (var obj in PluginService.Objects)
        {
            if (obj.ObjectIndex >= WorldObjects || obj is not IPlayerCharacter player || !EntranceScan.AtEntrance(player.Position))
                continue;
            var build = player.CustomizeData;
            people.Add(new EntranceScan.Person(
                player.GameObjectId, player.Position,
                EntranceScan.HeightOf((int)build.Tribe, (int)build.Sex == 1, build.Height), player.GameObjectId == own));
        }
        scan.Look(people);
    }

    private void Draw()
    {
        foreach (var gone in lights.Keys.Where(s => !scan.Scans.Contains(s)).ToList())
        {
            lights[gone].Remove();
            lights.Remove(gone);
        }

        var brightest = 0f;
        foreach (var one in scan.Scans)
        {
            brightest = MathF.Max(brightest, one.Level);
            if (!lights.TryGetValue(one, out var light))
                lights[one] = light = new Light();
            for (var i = 0; i < light.Fans.Length; i++)
            {
                if (!light.Fans[i].Ensure(FanEffect))
                    continue;
                var fan = one.FanFrom(EntranceScan.Units[i]);
                light.Fans[i].Place(fan.From, fan.Turn, new Vector3(fan.Width, 1f, fan.Length), Lit(FanLight * one.Level));
            }
            if (light.Ring.Ensure(RingEffect))
            {
                // Its trace hangs under it; on the way down it's turned over, and hangs above.
                var turn = one.Trace < 0f ? Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI) : Quaternion.Identity;
                light.Ring.Place(one.Who.At + new Vector3(0f, one.Line, 0f), turn, new Vector3(one.Round, MathF.Abs(one.Trace), one.Round), Lit(RingLight * one.Level));
            }
        }

        for (var i = 0; i < lenses.Length; i++)
        {
            if (lenses[i].Ensure(LensEffect))
                lenses[i].Place(EntranceScan.Units[i] - new Vector3(0f, 0f, EntranceScan.Aperture + 0.002f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI),
                    new Vector3(LensSize), Lit(LensWaiting + ((LensScanning - LensWaiting) * brightest)));
        }
    }

    private static Vector4 Lit(float light) => new(Red * light, 1f);

    private void Dark()
    {
        scan.Clear();
        sinceLook = LookEvery;
        RemoveLight();
    }

    private void RemoveLight()
    {
        foreach (var light in lights.Values)
            light.Remove();
        lights.Clear();
        foreach (var lens in lenses)
            lens.Remove();
    }

    /// <summary>One of the units' files, embedded as scanner/name (see the .csproj).</summary>
    private static byte[] Embedded(string name)
    {
        using var stream = typeof(EntranceScanner).Assembly.GetManifestResourceStream("scanner/" + name)
                           ?? throw new InvalidOperationException($"{name} isn't in the deck: build it with tools/PropBuilder (scanner) into WorldProps/Assets/Scanner.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public void Dispose()
    {
        PluginService.Framework.Update -= OnUpdate;
        RemoveLight();
        files.Dispose();
        units.Dispose();
    }
}
