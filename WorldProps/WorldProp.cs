using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;

namespace GridNrootUpdate.WorldProps;

/// <summary>
/// Stands a custom model on every furnishing of a kind in the house the player is in, on this player's screen.
///
/// The prop's files go into Penumbra as a temporary mod on invented game paths, then one BgObject per model stands
/// at each furnishing, with the furnishing's position and rotation, or placed every frame by
/// <see cref="PropSpec.Poses"/>. Once the prop has loaded, the furnishing's own model is hidden under it, and hidden
/// again every frame because the game shows it again on its own. Everything comes down, and the furnishings show
/// again, on a loading screen, on leaving the house, when switched off, when Penumbra restarts, and on Dispose: the
/// game never clears plugin-made objects itself.
///
/// Framework thread only (it runs from IFramework.Update).
/// </summary>
public sealed unsafe class WorldProp : IDisposable
{
    private const string Pool = "Client.System.Scheduler.Instance.BgObject";

    // What under a prop counts as the furnishing: a model standing where the furnishing stands.
    private const float SpotReach = 0.05f, SpotHeight = 0.1f;

    // A hidden furnishing is also shrunk to nothing, in case the game shows it again before the next frame's hide.
    private static readonly Vector3 Gone = new(0.001f);

    private sealed class Standing
    {
        public required FurnitureSpot Spot;

        /// <summary>The models standing here, by index into the spec's (each object is the model at the same place).</summary>
        public required int[] Uses;

        public required nint[] Objects;

        /// <summary>The pose each object was last given, so an unchanged one isn't written again.</summary>
        public required PartPose?[] Placed;

        public DateTime RetryAt;
        public readonly List<Concealed> Hidden = [];
        public bool Reported;
    }

    private sealed class Concealed
    {
        public nint Object, File;
        public bool BaseVisible;
        public Vector3 BaseScale;
    }

    private readonly PropSpec spec;
    private readonly IDalamudPluginInterface plugins;
    private readonly IFramework framework;
    private readonly ICondition condition;
    private readonly IClientState clientState;
    private readonly IDataManager data;
    private readonly IPluginLog log;
    private readonly FurnitureSpots spots;
    private readonly string folder, marker;

    private readonly ICallGateSubscriber<string, Dictionary<string, string>, string, int, int> addMod;
    private readonly ICallGateSubscriber<string, int, int> removeMod;
    private readonly ICallGateSubscriber<bool> enabledState;
    private readonly ICallGateSubscriber<object> penumbraInitialized;
    private readonly ICallGateSubscriber<object> penumbraDisposed;

    private readonly Dictionary<string, Standing> standing = new();

    // Pieces gone from the spots, hidden, waiting to be taken down a few a frame (MostGonePerFrame); objects made this frame.
    private readonly Queue<Standing> going = new();
    private int madeThisFrame;
    private readonly List<nint> scene = [];
    private Dictionary<string, string>? files;
    private Task<Dictionary<string, string>>? writing;
    private bool active, penumbraReady;
    private volatile bool penumbraRestarted;
    private DateTime nextPenumbraCheck, nextScan, nextTry, nextErrorLog;
    private int failures;
    private uint territory;
    private readonly int costSlot;

    public WorldProp(PropSpec spec, IDalamudPluginInterface plugins, IFramework framework, ICondition condition, IClientState clientState,
        IDataManager data, IPluginLog log)
    {
        this.spec = spec;
        this.plugins = plugins;
        this.framework = framework;
        this.condition = condition;
        this.clientState = clientState;
        this.data = data;
        this.log = log;
        spots = new FurnitureSpots(data, log);
        folder = Path.Combine(plugins.GetPluginConfigDirectory(), "props", spec.Tag);
        marker = $"/props/{spec.Tag}/";
        costSlot = FrameCost.Slot("Models: " + spec.Tag);

        addMod = plugins.GetIpcSubscriber<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5");
        removeMod = plugins.GetIpcSubscriber<string, int, int>("Penumbra.RemoveTemporaryModAll.V5");
        enabledState = plugins.GetIpcSubscriber<bool>("Penumbra.GetEnabledState");
        penumbraInitialized = plugins.GetIpcSubscriber<object>("Penumbra.Initialized");
        penumbraDisposed = plugins.GetIpcSubscriber<object>("Penumbra.Disposed");

        territory = clientState.TerritoryType;
        framework.Update += OnUpdate;
        try
        {
            penumbraInitialized.Subscribe(OnPenumbraRestarted);
            penumbraDisposed.Subscribe(OnPenumbraRestarted);
        }
        catch (Exception ex)
        {
            log.Debug(ex, $"[{spec.Tag}] Couldn't listen for Penumbra restarting");
        }
    }

    /// <summary>Off: everything comes down and the furnishings show again.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>What stops the prop standing (empty when it stands, or isn't wanted here).</summary>
    public string LastError { get; private set; } = string.Empty;

    /// <summary>Whether the spot's objects stand loaded from the prop's own files (a kit swapping pieces shows the new ones once they are).</summary>
    public bool IsLoaded(string spotId)
        => standing.TryGetValue(spotId, out var s) && s.Objects.All(o => o != 0 && Loaded(o));

    /// <summary>How many of the prop's objects stand in the scene now (Stage Control's PERFORMANCE section).</summary>
    public int StandingObjects
    {
        get
        {
            var n = 0;
            foreach (var s in standing.Values)
                foreach (var o in s.Objects)
                    if (o != 0)
                        n++;
            foreach (var s in going)
                foreach (var o in s.Objects)
                    if (o != 0)
                        n++;
            return n;
        }
    }

    /// <summary>Reads the spots again on the next frame, not at the next second's look.</summary>
    public void ScanSoon() => nextScan = DateTime.MinValue;

    /// <summary>One line per furnishing, for a diagnostics command.</summary>
    public string Status()
    {
        var lines = new List<string>
        {
            $"{spec.Tag}: enabled {Enabled}, in a house {FurnitureSpots.InHouse()}, Penumbra ready {penumbraReady}, files installed {active}, furnishings {standing.Count}"
            + (LastError.Length > 0 ? $", last error: {LastError}" : string.Empty),
        };
        foreach (var s in standing.Values)
            lines.Add($"  #{s.Spot.Number} {s.Spot.Id} at {s.Spot.Position:0.00} turned {s.Spot.Rotation:0.00}: objects {s.Objects.Count(o => o != 0)}/{s.Objects.Length},"
                      + $" loaded {Loaded(s.Objects[0])}, furnishing models hidden {s.Hidden.Count}");
        return string.Join("\n", lines);
    }

    private void OnPenumbraRestarted() => penumbraRestarted = true;

    private void OnUpdate(IFramework _)
    {
        // Each prop's time a frame, for Stage Control's PERFORMANCE section.
        using var cost = FrameCost.Measure(costSlot);
        try
        {
            Update();
        }
        catch (Exception ex)
        {
            // Logged once a minute at most; everything comes down and is tried again a little later.
            if (DateTime.UtcNow >= nextErrorLog)
            {
                nextErrorLog = DateTime.UtcNow.AddMinutes(1);
                log.Error(ex, $"[{spec.Tag}] Update failed.");
            }
            LastError = ex.Message;
            try
            {
                Leave(!BetweenAreas());
            }
            catch (Exception inner)
            {
                log.Debug(inner, $"[{spec.Tag}] Couldn't take the prop down");
            }
            nextTry = DateTime.UtcNow.AddSeconds(30);
        }
    }

    private bool BetweenAreas() => condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51];

    private void Update()
    {
        // A loading screen: down now, while the objects still exist. The furnishings go with the scene: nothing to show again.
        if (BetweenAreas())
        {
            Leave(false);
            return;
        }
        if (clientState.TerritoryType != territory)
        {
            territory = clientState.TerritoryType;
            Leave(true);
        }
        if (penumbraRestarted)
        {
            // Penumbra dropped every temporary mod: everything goes back in.
            penumbraRestarted = false;
            Leave(true);
            nextPenumbraCheck = DateTime.MinValue;
        }
        if (!Enabled || !FurnitureSpots.InHouse() || spec.ShouldShow?.Invoke() == false)
        {
            Leave(true);
            return;
        }
        var now = DateTime.UtcNow;
        if (now >= nextPenumbraCheck)
        {
            nextPenumbraCheck = now.AddSeconds(5);
            penumbraReady = PenumbraReady();
        }
        if (!penumbraReady)
        {
            Leave(true);
            return;
        }
        if (!active)
        {
            if (now < nextTry)
                return;
            Install();
            if (!active)
                return;
        }

        // In housing edit the owner sees the real furnishing (to move it); hidden again once they're done.
        var editing = condition[ConditionFlag.UsingHousingFunctions];
        if (now >= nextScan)
        {
            nextScan = now.AddSeconds(1);
            var found = spec.Places?.Invoke() ?? spots.Find(spec.FurnitureIds);
            Rescan(spec.Choose?.Invoke(found) ?? found);
            if (editing || !spec.HideFurnishing)
                ShowFurnishings(standing.Values);
            else
                HideFurnishings();
        }
        if (!editing && spec.HideFurnishing)
            KeepHidden();
        madeThisFrame = 0;
        foreach (var s in standing.Values)
            Move(s, now);
        for (var i = 0; going.Count > 0 && (spec.MostGonePerFrame <= 0 || i < spec.MostGonePerFrame); i++)
            TakeDown(going.Dequeue());
    }

    private bool PenumbraReady()
    {
        if (!plugins.InstalledPlugins.Any(p => p.InternalName == "Penumbra" && p.IsLoaded))
        {
            LastError = "Penumbra isn't running.";
            return false;
        }
        try
        {
            if (!enabledState.InvokeFunc())
            {
                LastError = "Penumbra's mods are switched off.";
                return false;
            }
        }
        catch (Exception ex)
        {
            // An older Penumbra without the question: taken as on.
            log.Verbose($"[{spec.Tag}] Couldn't ask Penumbra whether mods are on: {ex.Message}");
        }
        return true;
    }

    /// <summary>
    /// Writes the files (once a session, off the framework thread, so arriving doesn't stutter: this is called again
    /// every frame until they're written) and hands them to Penumbra, for every collection.
    /// </summary>
    private void Install()
    {
        try
        {
            if (files is null)
            {
                if (writing is null)
                {
                    // The template is read here, on the framework thread; the task only unpacks and writes.
                    var template = data.GetFile(spec.MaterialTemplate)?.Data
                                   ?? throw new InvalidOperationException($"The material template {spec.MaterialTemplate} isn't in the game.");
                    writing = Task.Run(() => WriteFiles(template));
                }
                if (!writing.IsCompleted)
                    return;
                var written = writing;
                writing = null;
                files = written.GetAwaiter().GetResult();
            }
            var result = addMod.InvokeFunc(spec.Tag, files, string.Empty, spec.Priority);
            active = result is 0 or 1; // Success, NothingChanged
            LastError = active ? string.Empty : $"Penumbra refused the files (error {result}).";
        }
        catch (Exception ex)
        {
            active = false;
            LastError = ex.Message;
            log.Warning(ex, $"[{spec.Tag}] Couldn't install the prop's files");
        }
        if (active)
        {
            failures = 0;
            return;
        }
        failures++;
        nextTry = DateTime.UtcNow + TimeSpan.FromSeconds(failures switch { 1 => 3, 2 => 10, _ => 60 });
    }

    /// <summary>The models and textures out of the plugin into its config folder, the materials made from the template: game path -> file.</summary>
    private Dictionary<string, string> WriteFiles(byte[] template)
    {
        Directory.CreateDirectory(folder);
        var map = new Dictionary<string, string>();
        string Texture(string name) => $"{spec.Folder}/texture/{spec.Prefix}{name}.tex";

        foreach (var name in spec.Models)
        {
            var file = Path.Combine(folder, $"{spec.Prefix}{name}.mdl");
            File.WriteAllBytes(file, spec.Resource($"{name}.mdl"));
            map[ModelPath(name)] = file;
        }
        foreach (var name in spec.Textures)
        {
            var file = Path.Combine(folder, $"{spec.Prefix}{name}.tex");
            using (var zipped = new MemoryStream(spec.Resource($"{name}.tex.gz")))
            using (var unzip = new GZipStream(zipped, CompressionMode.Decompress))
            using (var output = File.Create(file))
                unzip.CopyTo(output);
            map[Texture(name)] = file;
        }
        foreach (var m in spec.Materials)
        {
            var material = MaterialPatch.WithTextures(template, [Texture(m.Diffuse), Texture(m.Normal), Texture(m.Specular)]);
            if (spec.BothSides)
                MaterialPatch.BothSides(material);
            var glow = m.Glow > 0f ? m.Glow : spec.Glow;
            MaterialPatch.SetConstant(material, spec.EmissiveConstant, glow, glow, glow);
            var file = Path.Combine(folder, $"{spec.Prefix}{m.Name}.mtrl");
            File.WriteAllBytes(file, material);
            map[$"{spec.Folder}/material/{spec.Prefix}{m.Name}.mtrl"] = file;
        }
        return map;
    }

    private string ModelPath(string name) => $"{spec.Folder}/bgparts/{spec.Prefix}{name}.mdl";

    /// <summary>Furnishings that went (or turned) lose their prop; new ones get one.</summary>
    private void Rescan(List<FurnitureSpot> found)
    {
        var here = found.ToDictionary(f => f.Id);
        foreach (var (id, s) in standing.ToList())
        {
            if (here.TryGetValue(id, out var now) && MathF.Abs(now.Rotation - s.Spot.Rotation) < 0.001f)
                continue;
            if (spec.MostGonePerFrame > 0)
            {
                // Hidden now, taken down over the next frames.
                for (var i = 0; i < s.Objects.Length; i++)
                {
                    if (s.Objects[i] != 0)
                        Place(s.Objects[i], s.Spot, PartPose.Hidden);
                }
                going.Enqueue(s);
            }
            else
            {
                TakeDown(s);
            }
            ShowFurnishings([s]);
            standing.Remove(id);
        }
        foreach (var spot in found)
        {
            if (standing.ContainsKey(spot.Id))
                continue;
            var uses = spec.ModelsAt?.Invoke(spot).Where(i => i >= 0 && i < spec.Models.Length).Distinct().ToArray()
                       ?? Enumerable.Range(0, spec.Models.Length).ToArray();
            if (uses.Length > 0)
                standing[spot.Id] = new Standing { Spot = spot, Uses = uses, Objects = new nint[uses.Length], Placed = new PartPose?[uses.Length] };
        }
    }

    /// <summary>
    /// Hides each furnishing's own models once its prop has loaded from the plugin's files (until then the furnishing
    /// stays, so a prop that can't load never leaves an empty spot).
    /// </summary>
    private void HideFurnishings()
    {
        var ready = standing.Values.Where(s => Loaded(s.Objects[0])).ToList();
        if (ready.Count == 0)
            return;
        var ours = new HashSet<nint>(standing.Values.SelectMany(s => s.Objects));
        Walk();
        foreach (var pointer in scene)
        {
            if (ours.Contains(pointer))
                continue;
            var bg = (BgObject*)pointer;
            var file = (nint)bg->ModelResourceHandle;
            if (file == 0 || FileName(file).Contains(marker, StringComparison.OrdinalIgnoreCase))
                continue;
            Vector3 at = bg->Position;
            foreach (var s in ready)
            {
                var d = at - s.Spot.Position;
                if (MathF.Abs(d.Y) > SpotHeight || (d.X * d.X) + (d.Z * d.Z) > SpotReach * SpotReach)
                    continue;
                if (!s.Hidden.Any(h => h.Object == pointer))
                    s.Hidden.Add(new Concealed { Object = pointer, File = file, BaseVisible = bg->IsVisible, BaseScale = bg->Scale });
                Conceal(bg);
                break;
            }
        }
        foreach (var s in ready.Where(s => !s.Reported && s.Hidden.Count > 0))
        {
            s.Reported = true;
            var names = string.Join(", ", s.Hidden.Select(h => FileName(h.File).Split('/')[^1]).Distinct());
            log.Information($"[{spec.Tag}] Prop up on furnishing #{s.Spot.Number}: hid {s.Hidden.Count} model(s) ({names}).");
        }
    }

    /// <summary>
    /// Every frame: hidden furnishings stay hidden. Each is written only while it's certainly still there: it's the
    /// draw object of the furniture at that spot right now, or it's in the scene this frame (walked only when needed).
    /// </summary>
    private void KeepHidden()
    {
        HashSet<nint>? present = null;
        foreach (var s in standing.Values)
        {
            if (s.Hidden.Count == 0)
                continue;
            var draws = FurnitureDrawObjects(s.Spot.Position);
            foreach (var h in s.Hidden)
            {
                if (!draws.Contains(h.Object))
                {
                    if (present is null)
                    {
                        Walk();
                        present = new HashSet<nint>(scene);
                    }
                    if (!present.Contains(h.Object))
                        continue;
                }
                var bg = (BgObject*)h.Object;
                if ((nint)bg->ModelResourceHandle != h.File)
                    continue;
                Conceal(bg);
            }
        }
    }

    private static void Conceal(BgObject* bg)
    {
        if (bg->IsVisible)
            bg->IsVisible = false;
        if ((Vector3)bg->Scale != Gone)
        {
            bg->Scale = Gone;
            bg->NotifyTransformChanged();
        }
    }

    /// <summary>The draw objects of the furniture standing at this spot right now (read fresh from the house).</summary>
    private static List<nint> FurnitureDrawObjects(Vector3 at)
    {
        var found = new List<nint>(1);
        var housing = HousingManager.Instance();
        if (housing == null || housing->IndoorTerritory == null)
            return found;
        var objects = housing->IndoorTerritory->FurnitureManager.ObjectManager.ObjectArray.Objects;
        for (var i = 0; i < objects.Length; i++)
        {
            var obj = objects[i].Value;
            if (obj == null || obj->DrawObject == null)
                continue;
            Vector3 p = obj->Position;
            if (Vector3.DistanceSquared(p, at) < SpotReach * SpotReach)
                found.Add((nint)obj->DrawObject);
        }
        return found;
    }

    /// <summary>Shows these furnishings again: only models still in the scene with the file they had.</summary>
    private void ShowFurnishings(IReadOnlyCollection<Standing> props)
    {
        if (props.All(s => s.Hidden.Count == 0))
            return;
        Walk();
        var present = new HashSet<nint>(scene);
        foreach (var s in props)
        {
            foreach (var h in s.Hidden)
            {
                if (!present.Contains(h.Object) || (nint)((BgObject*)h.Object)->ModelResourceHandle != h.File)
                    continue;
                var bg = (BgObject*)h.Object;
                bg->IsVisible = h.BaseVisible;
                bg->Scale = h.BaseScale;
                bg->NotifyTransformChanged();
            }
            s.Hidden.Clear();
            s.Reported = false;
        }
    }

    /// <summary>Every BgObject in the scene now. The tree is walked by pointers only; types are read safely (SceneTypes).</summary>
    private void Walk()
    {
        scene.Clear();
        var world = World.Instance();
        if (world != null)
            Collect((SceneObject*)world, 0);
    }

    private void Collect(SceneObject* parent, int depth)
    {
        var first = parent->ChildObject;
        if (first == null || depth > 4)
            return;
        var obj = first;
        var guard = 0;
        do
        {
            if (SceneTypes.Is(obj, ObjectType.BgObject))
                scene.Add((nint)obj);
            Collect(obj, depth + 1);
            obj = obj->NextSiblingObject;
        }
        while (obj != null && obj != first && ++guard < 20000);
    }

    // A resource's file, with forward slashes (a redirected one is the plugin's own file on disk).
    private static string FileName(nint handle) => ((ResourceHandle*)handle)->FileName.ToString().Replace('\\', '/');

    /// <summary>Whether a model stands loaded from the plugin's own files (Penumbra redirected it), with its materials.</summary>
    private bool Loaded(nint pointer)
    {
        if (pointer == 0)
            return false;
        var model = (ModelResourceHandle*)((BgObject*)pointer)->ModelResourceHandle;
        return model != null
               && FileName((nint)model).Contains(marker, StringComparison.OrdinalIgnoreCase)
               && model->MaterialResourceHandles != null && model->MaterialResourceHandles[0] != null;
    }

    /// <summary>Stands a furnishing's objects (if they aren't yet) and places each where its pose says, when that changed.</summary>
    private void Move(Standing s, DateTime now)
    {
        if (s.Objects.Any(o => o == 0))
        {
            if (now < s.RetryAt || (spec.MostNewPerFrame > 0 && madeThisFrame >= spec.MostNewPerFrame))
                return;
            for (var i = 0; i < s.Objects.Length; i++)
            {
                if (s.Objects[i] != 0)
                    continue;
                s.Objects[i] = (nint)BgObject.Create(ModelPath(spec.Models[s.Uses[i]]), Pool);
                s.Placed[i] = null;
                madeThisFrame++;
            }
            if (s.Objects.Any(o => o == 0))
            {
                s.RetryAt = now.AddSeconds(5);
                LastError = "The game wouldn't create the prop (tried again every few seconds).";
                return;
            }
        }
        var poses = spec.Poses?.Invoke(s.Spot);
        for (var i = 0; i < s.Objects.Length; i++)
        {
            var at = spec.PosesByUse ? i : s.Uses[i];
            var pose = poses is not null && at < poses.Count ? poses[at] : PartPose.AtFurnishing;
            if (s.Placed[i] == pose)
                continue;
            s.Placed[i] = pose;
            Place(s.Objects[i], s.Spot, pose);
        }
    }

    private static void Place(nint pointer, FurnitureSpot spot, PartPose pose)
    {
        var bg = (BgObject*)pointer;
        bg->Position = spot.At(pose.Local);
        bg->Rotation = Quaternion.Normalize(Quaternion.Concatenate(pose.Turn, Quaternion.CreateFromAxisAngle(Vector3.UnitY, spot.Rotation)));
        bg->Scale = pose.Shown ? pose.Scale ?? Vector3.One : Gone;
        bg->IsVisible = pose.Shown;
        bg->NotifyTransformChanged();
    }

    /// <summary>Out of the scene and the renderer first, then freed. Freeing alone leaves a dead scene node that crashes the game later.</summary>
    private static void Destroy(nint pointer)
    {
        var obj = (SceneObject*)pointer;
        obj->CleanupRender();
        obj->Dtor(1);
    }

    private void TakeDown(Standing s)
    {
        for (var i = 0; i < s.Objects.Length; i++)
        {
            if (s.Objects[i] == 0)
                continue;
            try
            {
                Destroy(s.Objects[i]);
            }
            catch (Exception ex)
            {
                log.Warning(ex, $"[{spec.Tag}] Couldn't remove a placed object");
            }
            s.Objects[i] = 0;
        }
    }

    /// <summary>
    /// Everything down and out of Penumbra, and the furnishings shown again (<paramref name="showFurnishings"/>: not on
    /// a loading screen, where the scene goes with them). The next frame that wants the prop starts again.
    /// </summary>
    private void Leave(bool showFurnishings)
    {
        foreach (var s in standing.Values)
            TakeDown(s);
        while (going.Count > 0)
            TakeDown(going.Dequeue());
        if (showFurnishings)
            ShowFurnishings(standing.Values);
        standing.Clear();
        if (active)
        {
            try
            {
                removeMod.InvokeFunc(spec.Tag, spec.Priority);
            }
            catch (Exception ex)
            {
                log.Debug(ex, $"[{spec.Tag}] Couldn't remove the temporary mod");
            }
        }
        active = false;
        failures = 0;
        nextTry = DateTime.MinValue;
        nextScan = DateTime.MinValue;
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        try
        {
            penumbraInitialized.Unsubscribe(OnPenumbraRestarted);
            penumbraDisposed.Unsubscribe(OnPenumbraRestarted);
        }
        catch (Exception ex)
        {
            log.Debug(ex, $"[{spec.Tag}] Couldn't stop listening for Penumbra restarting");
        }
        Leave(!BetweenAreas());
    }
}
