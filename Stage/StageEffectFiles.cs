using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Dalamud.Plugin.Ipc;

namespace GridNrootUpdate.Stage;

/// <summary>
/// The stage effects the VFX project hands over (beams and lasers the deck tints and aims), served to the game through a
/// Penumbra temporary mod, so a <c>VfxObject</c> can be made from their invented paths ("vfx/gridstage/...").
///
/// The beam, laser, lens and haze effects ship inside the deck: tools/embed-stage-effects.ps1 copies the VFX project's
/// hand-off (VFX/build/stage_rig/handoff) into WorldProps/Assets/Stage/Effects, embedded as stageeffects/... (Debug
/// builds, like Stage/), and they are written to the plugin's config folder to be served. The probe beams, a test tool,
/// aren't shipped: they are read from the VFX project's build folder when it is beside this repository.
///
/// The game keeps a file it has loaded by its path until it restarts, so a rebuilt effect needs a new name (or a
/// restart) before it shows. Framework thread only.
/// </summary>
internal sealed class StageEffectFiles : IDisposable
{
    private const string Tag = "GridStageEffects";
    private const int Priority = 97;

    // The embedded effects' lists (game path -> embedded file, each embedded gzipped as stageeffects/<file>.gz): the
    // VFX project's (tools/embed-stage-effects.ps1) and the deck's own (the fireworks, tools/FireworkSound).
    private static readonly string[] EmbeddedLists = ["stageeffects/effects.json", "stageeffects/deck_effects.json"];

    // The test probes, from the VFX project's build/stage_rig when it is there: the folder and the file listing them.
    private const string ProbeFolder = "probe", ProbeList = "probe.json";

    private readonly ICallGateSubscriber<string, Dictionary<string, string>, string, int, int> addMod;
    private readonly ICallGateSubscriber<string, int, int> removeMod;
    private readonly ICallGateSubscriber<object> penumbraInitialized;
    private readonly ICallGateSubscriber<object> penumbraDisposed;
    private volatile bool penumbraRestarted;
    private DateTime nextTry;

    public StageEffectFiles()
    {
        var plugins = PluginService.PluginInterface;
        addMod = plugins.GetIpcSubscriber<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5");
        removeMod = plugins.GetIpcSubscriber<string, int, int>("Penumbra.RemoveTemporaryModAll.V5");
        penumbraInitialized = plugins.GetIpcSubscriber<object>("Penumbra.Initialized");
        penumbraDisposed = plugins.GetIpcSubscriber<object>("Penumbra.Disposed");
        try
        {
            penumbraInitialized.Subscribe(OnPenumbraRestarted);
            penumbraDisposed.Subscribe(OnPenumbraRestarted);
        }
        catch (Exception ex)
        {
            PluginService.Log.Debug(ex, "[stage effects] Couldn't listen for Penumbra restarting");
        }
    }

    /// <summary>Whether Penumbra serves the files now.</summary>
    public bool Ready { get; private set; }

    /// <summary>The game paths served, for the status line and to know which effects there are.</summary>
    public IReadOnlyCollection<string> Paths => files?.Keys ?? (IReadOnlyCollection<string>)[];

    /// <summary>What happened last, for the window.</summary>
    public string State { get; private set; } = "not asked for yet.";

    private Dictionary<string, string>? files;

    /// <summary>Whether Penumbra restarted since the last check (it drops every temporary mod: effects made from them should be remade).</summary>
    public bool TakeRestart()
    {
        if (!penumbraRestarted)
            return false;
        penumbraRestarted = false;
        Ready = false;
        return true;
    }

    /// <summary>Serves the files if they aren't served yet (tried again every few seconds after a failure).</summary>
    public bool Ensure()
    {
        if (Ready)
            return true;
        if (DateTime.UtcNow < nextTry)
            return false;
        nextTry = DateTime.UtcNow.AddSeconds(5);
        try
        {
            files = Unpack();
            var shipped = files.Count;
            AddProbes(files);
            if (files.Count == 0)
            {
                State = "the deck has no stage effects in it (run tools/embed-stage-effects.ps1 and build).";
                return false;
            }
            var result = addMod.InvokeFunc(Tag, files, string.Empty, Priority);
            Ready = result is 0 or 1; // Success, NothingChanged
            var probes = files.Count - shipped;
            State = Ready
                ? $"{shipped} effect file(s) from the deck{(probes > 0 ? $", {probes} probe file(s) from the VFX project" : string.Empty)}."
                : $"Penumbra refused them (error {result}).";
            if (Ready)
                PluginService.Log.Information($"[stage effects] Served {string.Join(", ", files.Keys)}");
        }
        catch (Exception ex)
        {
            Ready = false;
            State = $"couldn't serve them: {ex.Message}";
            PluginService.Log.Warning(ex, "[stage effects] Couldn't serve the effect files");
        }
        return Ready;
    }

    /// <summary>Whether a game path is one of the served effects'.</summary>
    public bool Has(string gamePath) => files?.ContainsKey(gamePath) == true;

    /// <summary>The deck's own effects, written to its config folder: game path -> file on disk.</summary>
    private static Dictionary<string, string> Unpack()
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var assembly = typeof(StageEffectFiles).Assembly;
        var folder = Path.Combine(PluginService.PluginInterface.GetPluginConfigDirectory(), "stage_effects");
        Directory.CreateDirectory(folder);
        foreach (var list in EmbeddedLists)
            UnpackList(assembly, list, folder, found);
        return found;
    }

    private static void UnpackList(System.Reflection.Assembly assembly, string list, string folder, Dictionary<string, string> found)
    {
        using var listStream = assembly.GetManifestResourceStream(list);
        if (listStream is null)
            return;
        using var json = JsonDocument.Parse(listStream);
        if (!json.RootElement.TryGetProperty("files", out var map) || map.ValueKind != JsonValueKind.Object)
            return;

        foreach (var entry in map.EnumerateObject())
        {
            var name = Path.GetFileName(entry.Value.GetString() ?? string.Empty);
            using var zipped = assembly.GetManifestResourceStream($"stageeffects/{name}.gz");
            if (name.Length == 0 || zipped is null)
            {
                PluginService.Log.Warning($"[stage effects] {entry.Name} is listed but not in the deck.");
                continue;
            }
            using var unzip = new GZipStream(zipped, CompressionMode.Decompress);
            using var bytes = new MemoryStream();
            unzip.CopyTo(bytes);
            var file = Path.Combine(folder, name);
            // Left alone when unchanged: the game may still have it open.
            if (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes.ToArray()))
                File.WriteAllBytes(file, bytes.ToArray());
            found[entry.Name.Replace('\\', '/')] = file;
        }
    }

    /// <summary>The VFX project's probe beams, when its build folder is beside this repository (never over the deck's own).</summary>
    private static void AddProbes(Dictionary<string, string> found)
    {
        var root = StageRigFolder();
        var listFile = root is null ? null : Path.Combine(root, ProbeFolder, ProbeList);
        if (listFile is null || !File.Exists(listFile))
            return;
        using var json = JsonDocument.Parse(File.ReadAllText(listFile));
        if (!json.RootElement.TryGetProperty("files", out var map) || map.ValueKind != JsonValueKind.Object)
            return;
        foreach (var entry in map.EnumerateObject())
        {
            var file = Path.GetFullPath(Path.Combine(root!, ProbeFolder, entry.Value.GetString() ?? string.Empty));
            if (File.Exists(file))
                found.TryAdd(entry.Name.Replace('\\', '/'), file);
        }
    }

    /// <summary>VFX/build/stage_rig in a folder over the deck's own (the dev plugin runs from grid_nroot_update/bin/Debug).</summary>
    public static string? StageRigFolder()
    {
        var at = PluginService.PluginInterface.AssemblyLocation.Directory;
        for (var up = 0; at is not null && up < 6; up++, at = at.Parent)
        {
            var candidate = Path.Combine(at.FullName, "VFX", "build", "stage_rig");
            if (Directory.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private void OnPenumbraRestarted() => penumbraRestarted = true;

    /// <summary>Stops serving them.</summary>
    public void Remove()
    {
        if (Ready)
        {
            try
            {
                removeMod.InvokeFunc(Tag, Priority);
            }
            catch (Exception ex)
            {
                PluginService.Log.Debug(ex, "[stage effects] Couldn't remove the temporary mod");
            }
        }
        Ready = false;
        nextTry = DateTime.MinValue;
    }

    public void Dispose()
    {
        try
        {
            penumbraInitialized.Unsubscribe(OnPenumbraRestarted);
            penumbraDisposed.Unsubscribe(OnPenumbraRestarted);
        }
        catch (Exception ex)
        {
            PluginService.Log.Debug(ex, "[stage effects] Couldn't stop listening for Penumbra restarting");
        }
        Remove();
    }
}
