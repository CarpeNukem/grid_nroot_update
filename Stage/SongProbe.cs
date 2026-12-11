using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using NativeCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GridNrootUpdate.Stage;

/// <summary>
/// A test that only writes to the log (the owner, 2026-12-11: "Yes, build the test"): whether this deck can tell, from
/// Penumbra on its own PC, when a song starts and stops for a character. A DJ's music mod puts a song on a sound path
/// their dance's effect plays, and PlayerSync gives guests that mod, so each guest's game loads the song when it plays
/// the DJ's dance. Nothing here changes the stage, and nothing is sent anywhere. Its lines start "[stage music test]":
/// <list type="bullet">
/// <item>a long modded sound file (a song) loading for a character: the first, the same again, or a different one;</item>
/// <item>a sound path that neither the game nor a mod has (a music mod set to Off);</item>
/// <item>for each character a song loaded for: their pose (emote) changing, Penumbra redrawing them, their mods changing
/// what is on the song's path, their modded effects and animations loading, and their leaving;</item>
/// <item>whose mods put a song on the venue's music path, as that changes;</item>
/// <item>this deck starting and stopping hearing music, and how long after the last of those.</item>
/// </list>
/// </summary>
internal sealed unsafe class SongProbe : IDisposable
{
    private const string Prefix = "[stage music test]";

    // The venue's music path: each song option of the venue's music mod replaces it, and its "Off" replaces nothing.
    private const string VenueMusic = "sound/music.scd";

    // A modded sound file this big or bigger is a song (half a minute and more of Ogg Vorbis); effects' sounds are smaller.
    private const long SongBytes = 512 * 1024;

    // How often the mods behind the songs' paths are asked about; the same line isn't written again within QuietSeconds.
    private const double MapEverySeconds = 2.0, QuietSeconds = 10.0;

    // How far back "N s after ..." reaches; the most file events waiting for the framework thread.
    private const double AfterSeconds = 30.0;
    private const int MostWaiting = 4096;

    private readonly MusicAnalyser analyser;
    private readonly Func<bool> listening;
    private readonly ICallGateSubscriber<nint, string, string, object> resolved;
    private readonly ICallGateSubscriber<nint, int, object> redrawn;
    private readonly ICallGateSubscriber<string, int, string> resolveObject;
    private readonly ICallGateSubscriber<string, string> resolveDefault;
    private readonly Action<nint, string, string> onResolved;
    private readonly Action<nint, int> onRedrawn;

    // Filled on Penumbra's threads, emptied on the framework thread.
    private readonly ConcurrentQueue<FileEvent> files = new();
    private readonly ConcurrentQueue<(nint Address, long At)> redraws = new();
    private readonly ConcurrentDictionary<string, long> sizes = new(StringComparer.OrdinalIgnoreCase);
    private int dropped;

    // The framework thread's own.
    private readonly HashSet<string> sizeAsked = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(FileEvent File, Who Who, string Local)> waitingForSize = [];
    private readonly Dictionary<string, bool> inGame = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<nint, Song> songs = [];
    private readonly Dictionary<nint, long> lastRedraw = [];
    private readonly Dictionary<nint, string> venueMusic = [];
    private readonly Dictionary<string, long> written = [];
    private readonly MusicFrame frame = new();
    private uint territory;
    private long nextMap, nextHear;
    private bool listened, hearing, onThreadSaid, offThreadSaid, penumbraAnswers = true;
    private int songLoads, shortSounds, droppedSaid;
    private string? standardMusic, lastSongOf;
    private long lastSongAt;
    private (long At, string? What) lastEvent;

    private readonly record struct FileEvent(nint Address, string GamePath, string LocalPath, long At, bool OnFramework, int Thread);

    // A character as the log names them, read on the framework thread once their file event is handled.
    private readonly record struct Who(bool Found, string Name, int Index, bool You, float Distance, Pose Pose);

    private readonly record struct Pose(CharacterModes Mode, byte Param, ushort Emote)
    {
        public override string ToString() => Emote != 0 ? $"mode {Mode} {Param}, emote {Emote}" : $"mode {Mode} {Param}, no emote";
    }

    // A character a song loaded for.
    private sealed class Song
    {
        public required string Name;
        public int Index;
        public string GamePath = "", File = "";
        public long LoadedAt;
        public int Loads;
        public Pose Pose;
        public string? Mapped;
        public bool MappedKnown;
    }

    public SongProbe(MusicAnalyser analyser, Func<bool> listening)
    {
        this.analyser = analyser;
        this.listening = listening;
        var plugins = PluginService.PluginInterface;
        resolved = plugins.GetIpcSubscriber<nint, string, string, object>("Penumbra.GameObjectResourcePathResolved");
        redrawn = plugins.GetIpcSubscriber<nint, int, object>("Penumbra.GameObjectRedrawn");
        resolveObject = plugins.GetIpcSubscriber<string, int, string>("Penumbra.ResolveGameObjectPath");
        resolveDefault = plugins.GetIpcSubscriber<string, string>("Penumbra.ResolveDefaultPath");
        onResolved = OnResolved;
        onRedrawn = OnRedrawn;
        resolved.Subscribe(onResolved);
        redrawn.Subscribe(onRedrawn);
        territory = PluginService.ClientState.TerritoryType;
        PluginService.Framework.Update += OnUpdate;
        Write("On: logging songs that load for characters, as this PC's Penumbra shows them, and this deck hearing music. It changes nothing on the stage.");
    }

    /// <summary>One line for the Stage Control window: what the test has seen.</summary>
    public string Status()
    {
        var penumbra = penumbraAnswers ? "" : " Penumbra doesn't answer.";
        if (songLoads == 0)
            return $"Song test: no song has loaded for anyone yet{(shortSounds > 0 ? $" ({shortSounds} short modded sounds)" : "")}.{penumbra}";
        return $"Song test: {songLoads} song load{(songLoads == 1 ? "" : "s")}, the last for {lastSongOf} {Ago(Seconds(lastSongAt, Stopwatch.GetTimestamp()))} ago; " +
               $"following {songs.Count}.{penumbra}";
    }

    // Penumbra calls this for every file any character loads, perhaps off the framework thread: only a look at the path
    // and a note for the framework thread. Sounds always; effects and animations only when a mod changed them.
    private void OnResolved(nint address, string gamePath, string localPath)
    {
        using var cost = FrameCost.Measure(CostHook);
        if (gamePath is null)
            return;
        if (!gamePath.EndsWith(".scd", StringComparison.OrdinalIgnoreCase) &&
            (localPath is null || string.Equals(localPath, gamePath, StringComparison.OrdinalIgnoreCase) ||
             !(gamePath.EndsWith(".avfx", StringComparison.OrdinalIgnoreCase) || gamePath.EndsWith(".pap", StringComparison.OrdinalIgnoreCase))))
            return;
        if (files.Count >= MostWaiting)
        {
            Interlocked.Increment(ref dropped);
            return;
        }
        files.Enqueue(new FileEvent(address, gamePath, localPath ?? gamePath, Stopwatch.GetTimestamp(),
            PluginService.Framework.IsInFrameworkUpdateThread, Environment.CurrentManagedThreadId));
    }

    private void OnRedrawn(nint address, int index) => redraws.Enqueue((address, Stopwatch.GetTimestamp()));

    // Its time, for Stage Control's PERFORMANCE section (FrameCost): the step a frame, and the look at every file loaded.
    private static readonly int CostStep = FrameCost.Slot("Song test: step"), CostHook = FrameCost.Slot("Song test: file hook");

    private void OnUpdate(IFramework framework)
    {
        using var cost = FrameCost.Measure(CostStep);
        try
        {
            Step();
        }
        catch (Exception exception)
        {
            PluginService.Log.Debug(exception, $"{Prefix} A step failed.");
        }
    }

    private void Step()
    {
        var now = Stopwatch.GetTimestamp();
        if (PluginService.ClientState.TerritoryType != territory)
        {
            territory = PluginService.ClientState.TerritoryType;
            if (songs.Count > 0)
                Write($"Zone changed: no longer following {songs.Count} character{(songs.Count == 1 ? "" : "s")}.");
            songs.Clear();
            lastRedraw.Clear();
            venueMusic.Clear();
            waitingForSize.Clear();
            written.Clear();
        }

        while (redraws.TryDequeue(out var redraw))
        {
            lastRedraw[redraw.Address] = redraw.At;
            if (songs.TryGetValue(redraw.Address, out var song))
                Note(redraw.At, $"Penumbra redrew {song.Name}", SinceSong(song, redraw.At));
        }

        if (!files.IsEmpty)
        {
            var present = Present();
            while (files.TryDequeue(out var file))
                Handle(file, Describe(file.Address, present));
        }
        for (var i = waitingForSize.Count - 1; i >= 0; i--)
        {
            var (file, who, local) = waitingForSize[i];
            if (!sizes.TryGetValue(local, out var size))
                continue;
            waitingForSize.RemoveAt(i);
            Sound(file, who, local, size);
        }
        var lost = Volatile.Read(ref dropped);
        if (lost > droppedSaid)
        {
            Write($"{lost - droppedSaid} file events were dropped: too many waiting.");
            droppedSaid = lost;
        }

        var between = PluginService.Condition[ConditionFlag.BetweenAreas] || PluginService.Condition[ConditionFlag.BetweenAreas51];
        if (!between)
        {
            Follow(now);
            if (now >= nextMap)
            {
                nextMap = now + (long)(MapEverySeconds * Stopwatch.Frequency);
                WatchMods(now);
            }
        }

        if (now >= nextHear)
        {
            nextHear = now + Stopwatch.Frequency / 10;
            Hear(now);
        }
    }

    private void Handle(FileEvent file, Who who)
    {
        if (file.OnFramework ? !onThreadSaid : !offThreadSaid)
        {
            Write(file.OnFramework
                ? "Penumbra's file events come on the framework thread."
                : $"Penumbra sent a file event off the framework thread (thread {file.Thread}).");
            if (file.OnFramework)
                onThreadSaid = true;
            else
                offThreadSaid = true;
        }

        var local = FileOf(file.LocalPath);
        var modded = !string.Equals(local, file.GamePath, StringComparison.OrdinalIgnoreCase);
        if (!file.GamePath.EndsWith(".scd", StringComparison.OrdinalIgnoreCase))
        {
            // A modded effect or animation: only for the characters a song loaded for.
            if (songs.TryGetValue(file.Address, out var song))
            {
                var kind = file.GamePath.EndsWith(".pap", StringComparison.OrdinalIgnoreCase) ? "Animation" : "Effect";
                Once($"{file.Address} {file.GamePath}", file.At,
                    $"{kind} loaded for {Text(who)}: {file.GamePath} -> {local}{SinceSong(song, file.At)}.");
            }
            return;
        }

        if (!modded)
        {
            if (!InGame(file.GamePath))
            {
                if (Once($"{file.Address} {file.GamePath}", file.At,
                        $"{Text(who)} asked for {file.GamePath}, which neither the game nor a mod has (a music mod set to Off?){RedrawBefore(file)}."))
                    lastEvent = (file.At, $"{Short(who)} asked for {file.GamePath}");
            }
            return;
        }

        if (!Path.IsPathRooted(local))
        {
            PluginService.Log.Debug($"{Prefix} {Text(who)}: {file.GamePath} swapped to the game's {local}.");
            return;
        }

        if (sizes.TryGetValue(local, out var size))
        {
            Sound(file, who, local, size);
            return;
        }
        waitingForSize.Add((file, who, local));
        if (sizeAsked.Add(local))
            Task.Run(() => sizes[local] = SizeOf(local));
    }

    // A modded sound file loaded, its size known.
    private void Sound(FileEvent file, Who who, string local, long size)
    {
        if (size < 0)
        {
            Once($"{file.Address} {local}", file.At, $"{Text(who)} loaded {file.GamePath} -> {local}, which this deck can't read.");
            return;
        }
        if (size < SongBytes)
        {
            shortSounds++;
            if (Once($"short {file.Address} {local}", file.At, null))
                PluginService.Log.Debug($"{Prefix} A short modded sound for {Text(who)}: {file.GamePath} -> {local} ({size / 1024} KB).");
            return;
        }

        songLoads++;
        var name = Short(who);
        lastSongOf = name;
        lastSongAt = file.At;
        string which;
        if (!songs.TryGetValue(file.Address, out var song))
        {
            song = new Song { Name = name };
            songs[file.Address] = song;
            which = "the first song seen for them";
        }
        else if (string.Equals(song.File, local, StringComparison.OrdinalIgnoreCase))
        {
            which = $"the same song again, {Seconds(song.LoadedAt, file.At):0.00} s after it last loaded (load {song.Loads + 1})";
        }
        else
        {
            which = $"a different song: it was {song.File}, loaded {Seconds(song.LoadedAt, file.At):0.00} s before";
            song.Loads = 0;
        }

        Write($"Song loaded for {Text(who)}: {file.GamePath} -> {local} ({size / 1048576.0:0.0} MB); {which}{RedrawBefore(file)}. {HearingNow()}");
        song.Name = name;
        song.Index = who.Index;
        song.GamePath = file.GamePath;
        song.File = local;
        song.LoadedAt = file.At;
        song.Loads++;
        song.Pose = who.Pose;
        song.MappedKnown = false;
        lastEvent = (file.At, $"{name}'s song loaded");
    }

    // Each followed character: still here, and their pose (a dance ending or changing shows here).
    private void Follow(long now)
    {
        List<nint>? gone = null;
        foreach (var (address, song) in songs)
        {
            var obj = song.Index >= 0 && song.Index < PluginService.Objects.Length ? PluginService.Objects[song.Index] : null;
            if (obj is null || obj.Address != address)
            {
                (gone ??= []).Add(address);
                Note(now, $"{song.Name} left (no longer in the object table)", SinceSong(song, now));
                continue;
            }
            if (obj is not ICharacter)
                continue;
            var pose = PoseOf(address);
            if (pose == song.Pose)
                continue;
            Note(now, $"{song.Name}'s pose changed: {song.Pose} -> {pose}", SinceSong(song, now));
            song.Pose = pose;
        }
        if (gone is not null)
            foreach (var address in gone)
                songs.Remove(address);
    }

    // What each player's mods put on the venue's music path, and each followed character's on their own song's path.
    private void WatchMods(long now)
    {
        try
        {
            var standard = FileOf(resolveDefault.InvokeFunc(VenueMusic));
            var standardSong = string.Equals(standard, VenueMusic, StringComparison.OrdinalIgnoreCase) ? null : standard;
            if (!string.Equals(standardSong, standardMusic, StringComparison.OrdinalIgnoreCase))
            {
                Write(standardSong is null
                    ? $"Your default collection puts nothing on {VenueMusic} now."
                    : $"Your default collection puts a song on {VenueMusic}: {standardSong}. Characters with that are left out below.");
                standardMusic = standardSong;
            }

            var you = PluginService.Objects.LocalPlayer?.Address ?? nint.Zero;
            var seen = new HashSet<nint>();
            foreach (var obj in PluginService.Objects)
            {
                if (obj is not IPlayerCharacter)
                    continue;
                seen.Add(obj.Address);
                var mapped = FileOf(resolveObject.InvokeFunc(VenueMusic, obj.ObjectIndex));
                var song = string.Equals(mapped, VenueMusic, StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(mapped, standard, StringComparison.OrdinalIgnoreCase)
                    ? null
                    : mapped;
                venueMusic.TryGetValue(obj.Address, out var before);
                if (string.Equals(before, song, StringComparison.OrdinalIgnoreCase))
                    continue;
                var whose = obj.Address == you ? "Your" : $"{obj.Name.TextValue}'s";
                if (song is null)
                {
                    venueMusic.Remove(obj.Address);
                    Note(now, $"{whose} mods no longer put a song on {VenueMusic} (it was {before})", "");
                }
                else
                {
                    venueMusic[obj.Address] = song;
                    Note(now, before is null
                        ? $"{whose} mods put a song on {VenueMusic}: {song}"
                        : $"{whose} mods changed the song on {VenueMusic}: {before} -> {song}", "");
                }
            }
            List<nint>? left = null;
            foreach (var address in venueMusic.Keys)
                if (!seen.Contains(address))
                    (left ??= []).Add(address);
            if (left is not null)
                foreach (var address in left)
                    venueMusic.Remove(address);

            // A followed character's song on another path (another music mod): what their mods put there now.
            foreach (var (_, song) in songs)
            {
                if (string.Equals(song.GamePath, VenueMusic, StringComparison.OrdinalIgnoreCase))
                    continue;
                var mapped = FileOf(resolveObject.InvokeFunc(song.GamePath, song.Index));
                var file = string.Equals(mapped, song.GamePath, StringComparison.OrdinalIgnoreCase) ? null : mapped;
                if (song.MappedKnown && string.Equals(file, song.Mapped, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (song.MappedKnown || !string.Equals(file, song.File, StringComparison.OrdinalIgnoreCase))
                    Note(now, file is null
                        ? $"{song.Name}'s mods no longer put a song on {song.GamePath}"
                        : $"{song.Name}'s mods put {file} on {song.GamePath}", SinceSong(song, now));
                song.Mapped = file;
                song.MappedKnown = true;
            }

            if (!penumbraAnswers)
                Write("Penumbra answers again.");
            penumbraAnswers = true;
        }
        catch (Exception exception)
        {
            if (penumbraAnswers)
                Write($"Penumbra doesn't answer ({exception.GetType().Name}: {exception.Message}).");
            penumbraAnswers = false;
        }
    }

    // This deck hearing music, as the stage reads it, when that changes.
    private void Hear(long now)
    {
        var on = listening();
        if (on != listened)
        {
            listened = on;
            hearing = false;
        }
        if (!on)
            return;
        analyser.Read(frame);
        if (frame.Hearing == hearing)
            return;
        hearing = frame.Hearing;
        Write($"This deck {(hearing ? "started" : "stopped")} hearing music{After(now)} ({frame.LevelDb:0} dB; it takes about " +
              $"{(hearing ? "0.8" : "1")} s to tell).");
    }

    private string HearingNow()
    {
        if (!listening())
            return "This deck isn't listening (the stage lights aren't up).";
        return hearing ? "This deck hears music now." : $"This deck doesn't hear music now ({frame.LevelDb:0} dB).";
    }

    private static Dictionary<nint, IGameObject> Present()
    {
        var present = new Dictionary<nint, IGameObject>();
        foreach (var obj in PluginService.Objects)
            present.TryAdd(obj.Address, obj);
        return present;
    }

    private static Who Describe(nint address, Dictionary<nint, IGameObject> present)
    {
        if (!present.TryGetValue(address, out var obj))
            return new Who(false, $"an object not in the object table (0x{address:X})", -1, false, -1f, default);
        var local = PluginService.Objects.LocalPlayer;
        var you = local is not null && local.Address == address;
        var distance = local is null ? -1f : Vector3.Distance(local.Position, obj.Position);
        var name = obj.Name.TextValue;
        return new Who(true, name.Length > 0 ? name : $"{obj.ObjectKind} #{obj.ObjectIndex}", obj.ObjectIndex, you, distance,
            obj is ICharacter ? PoseOf(address) : default);
    }

    private static Pose PoseOf(nint address)
    {
        var character = (NativeCharacter*)address;
        return new Pose(character->Mode, character->ModeParam, character->EmoteController.EmoteId);
    }

    private static string Short(Who who) => who.You ? "you" : who.Name;

    private static string Text(Who who)
    {
        if (!who.Found)
            return who.Name;
        var where = who.You || who.Distance < 0f ? "" : $", {who.Distance:0} y away";
        return $"{Short(who)} (#{who.Index}{where}, {who.Pose})";
    }

    private string SinceSong(Song song, long at) => $", {Seconds(song.LoadedAt, at):0.00} s after their song loaded";

    private string RedrawBefore(FileEvent file)
        => lastRedraw.TryGetValue(file.Address, out var redraw) && redraw <= file.At && Seconds(redraw, file.At) <= AfterSeconds
            ? $"; {Seconds(redraw, file.At):0.00} s after Penumbra redrew them"
            : "";

    private string After(long now)
        => lastEvent.What is not null && Seconds(lastEvent.At, now) <= AfterSeconds
            ? $", {Seconds(lastEvent.At, now):0.00} s after {lastEvent.What}"
            : "";

    private void Note(long at, string what, string detail)
    {
        Write($"{what}{detail}.");
        lastEvent = (at, char.ToLowerInvariant(what[0]) + what[1..]);
    }

    // Writes the line unless the same key was written within QuietSeconds; whether it counted as new.
    private bool Once(string key, long at, string? line)
    {
        if (written.TryGetValue(key, out var last) && Seconds(last, at) < QuietSeconds)
            return false;
        if (written.Count > 2000)
            written.Clear();
        written[key] = at;
        if (line is not null)
            Write(line);
        return true;
    }

    private bool InGame(string gamePath)
    {
        if (!inGame.TryGetValue(gamePath, out var has))
        {
            try
            {
                has = PluginService.Data.FileExists(gamePath);
            }
            catch
            {
                has = true;
            }
            inGame[gamePath] = has;
        }
        return has;
    }

    // Penumbra may put "|...|" before a file it redirects, to keep it apart per collection.
    private static string FileOf(string? local)
    {
        if (string.IsNullOrEmpty(local))
            return string.Empty;
        if (local[0] == '|')
        {
            var end = local.IndexOf('|', 1);
            if (end > 0)
                return local[(end + 1)..];
        }
        return local;
    }

    private static long SizeOf(string file)
    {
        try
        {
            return new FileInfo(file).Length;
        }
        catch
        {
            return -1;
        }
    }

    private static double Seconds(long from, long to) => (to - from) / (double)Stopwatch.Frequency;

    private static string Ago(double seconds)
        => seconds < 60 ? $"{seconds:0} s" : $"{(int)(seconds / 60)}:{(int)(seconds % 60):00}";

    private static void Write(string line) => PluginService.Log.Information($"{Prefix} {line}");

    public void Dispose()
    {
        PluginService.Framework.Update -= OnUpdate;
        resolved.Unsubscribe(onResolved);
        redrawn.Unsubscribe(onRedrawn);
        Write("Off.");
    }
}
