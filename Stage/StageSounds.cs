using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Dalamud.Game.Config;

namespace GridNrootUpdate.Stage;

/// <summary>
/// The stage's own sounds: the fireworks' volley and the countdown's pips (tools/FireworkSound). An effect the deck
/// stands in the world played the sound emitter in its file to nobody (the owner, 2026-12-11, of the fireworks: "still
/// no sound on fireworks explosions", "or whistling on launch"), so the deck plays them itself, through Windows'
/// wave output, alike wherever the player stands (the owner: "sounds should not have distance, should be heard
/// everywhere"). Each sound is a stream of its own, so they overlap; each at the game's own volume for sound effects
/// (master x sound effects, nothing when either is muted, nothing in the background unless the game plays sound
/// there). Framework thread.
/// </summary>
internal sealed class StageSounds : IDisposable
{
    public const string Volley = "stage_volley", Countdown = "stage_countdown";

    private const uint WaveMapper = 0xFFFFFFFF, CallbackNull = 0, HeaderDone = 0x1;

    private readonly Dictionary<string, (short[] Samples, int Rate)?> loaded = new();
    private readonly List<Playing> playing = [];

    private sealed class Playing
    {
        public IntPtr Device, Header, Data;
        public bool Prepared;
    }

    /// <summary>Plays one of the embedded sounds now, at the game's volume; nothing if it's missing or muted.</summary>
    public void Play(string name)
    {
        try
        {
            var gain = GameVolume();
            if (gain <= 0f || Load(name) is not { } sound)
                return;
            Start(sound.Samples, sound.Rate, gain);
        }
        catch (Exception exception)
        {
            PluginService.Log.Warning(exception, $"[stage sounds] Couldn't play {name}.");
        }
    }

    /// <summary>Closes the sounds that have finished.</summary>
    public void Update()
    {
        for (var i = playing.Count - 1; i >= 0; i--)
        {
            var sound = playing[i];
            if ((Marshal.ReadInt32(sound.Header, FlagsAt) & HeaderDone) == 0)
                continue;
            Close(sound);
            playing.RemoveAt(i);
        }
    }

    public void Dispose()
    {
        foreach (var sound in playing)
        {
            waveOutReset(sound.Device);
            Close(sound);
        }
        playing.Clear();
    }

    private static readonly int FlagsAt = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags));

    private void Start(short[] samples, int rate, float gain)
    {
        var format = new WaveFormat
        {
            FormatTag = 1,
            Channels = 1,
            SamplesPerSec = (uint)rate,
            AvgBytesPerSec = (uint)rate * 2,
            BlockAlign = 2,
            BitsPerSample = 16,
        };
        if (waveOutOpen(out var device, WaveMapper, ref format, IntPtr.Zero, IntPtr.Zero, CallbackNull) != 0)
        {
            PluginService.Log.Warning("[stage sounds] Windows gave no wave output.");
            return;
        }

        var sound = new Playing { Device = device };
        try
        {
            // The samples at the game's volume, in memory Windows reads until it's done.
            var scaled = new short[samples.Length];
            for (var i = 0; i < samples.Length; i++)
                scaled[i] = (short)Math.Clamp(samples[i] * gain, short.MinValue, short.MaxValue);
            sound.Data = Marshal.AllocHGlobal(scaled.Length * 2);
            Marshal.Copy(scaled, 0, sound.Data, scaled.Length);
            var header = new WaveHeader { Data = sound.Data, BufferLength = (uint)(scaled.Length * 2) };
            sound.Header = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHeader>());
            Marshal.StructureToPtr(header, sound.Header, false);
            if (waveOutPrepareHeader(device, sound.Header, Marshal.SizeOf<WaveHeader>()) != 0)
                throw new InvalidOperationException("waveOutPrepareHeader failed");
            sound.Prepared = true;
            if (waveOutWrite(device, sound.Header, Marshal.SizeOf<WaveHeader>()) != 0)
                throw new InvalidOperationException("waveOutWrite failed");
            playing.Add(sound);
        }
        catch
        {
            Close(sound);
            throw;
        }
    }

    private static void Close(Playing sound)
    {
        if (sound.Prepared)
            waveOutUnprepareHeader(sound.Device, sound.Header, Marshal.SizeOf<WaveHeader>());
        if (sound.Device != IntPtr.Zero)
            waveOutClose(sound.Device);
        if (sound.Header != IntPtr.Zero)
            Marshal.FreeHGlobal(sound.Header);
        if (sound.Data != IntPtr.Zero)
            Marshal.FreeHGlobal(sound.Data);
        sound.Device = sound.Header = sound.Data = IntPtr.Zero;
        sound.Prepared = false;
    }

    /// <summary>The game's sound-effect volume, 0 to 1: master x sound effects, 0 when muted or (unless it plays there) in the background.</summary>
    private static float GameVolume()
    {
        var config = PluginService.GameConfig;
        if (config.TryGet(SystemConfigOption.IsSndMaster, out uint masterMuted) && masterMuted != 0)
            return 0f;
        if (config.TryGet(SystemConfigOption.IsSndSe, out uint effectsMuted) && effectsMuted != 0)
            return 0f;
        if (config.TryGet(SystemConfigOption.IsSoundAlways, out uint always) && always == 0 && !GameInFront())
            return 0f;
        var master = config.TryGet(SystemConfigOption.SoundMaster, out uint m) ? m : 100u;
        var effects = config.TryGet(SystemConfigOption.SoundSe, out uint s) ? s : 100u;
        return Math.Clamp(master / 100f, 0f, 1f) * Math.Clamp(effects / 100f, 0f, 1f);
    }

    private static bool GameInFront()
    {
        var window = GetForegroundWindow();
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out var process) != 0 && process == (uint)Environment.ProcessId;
    }

    /// <summary>An embedded 16-bit mono .wav (stagesounds/&lt;name&gt;.wav.gz), read once.</summary>
    private (short[] Samples, int Rate)? Load(string name)
    {
        if (loaded.TryGetValue(name, out var known))
            return known;
        (short[] Samples, int Rate)? sound = null;
        using (var stream = typeof(StageSounds).Assembly.GetManifestResourceStream($"stagesounds/{name}.wav.gz"))
        {
            if (stream is null)
                PluginService.Log.Warning($"[stage sounds] {name} isn't in this deck.");
            else
            {
                using var unzipped = new GZipStream(stream, CompressionMode.Decompress);
                using var copy = new MemoryStream();
                unzipped.CopyTo(copy);
                sound = ReadWave(copy.ToArray(), name);
            }
        }
        loaded[name] = sound;
        return sound;
    }

    /// <summary>A RIFF wave's samples: 16-bit PCM, one channel, as tools/FireworkSound writes them.</summary>
    private static (short[] Samples, int Rate)? ReadWave(byte[] file, string name)
    {
        if (file.Length < 12 || BitConverter.ToUInt32(file, 0) != 0x46464952 || BitConverter.ToUInt32(file, 8) != 0x45564157)
        {
            PluginService.Log.Warning($"[stage sounds] {name} isn't a wave file.");
            return null;
        }
        int rate = 0, channels = 0, bits = 0;
        for (var at = 12; at + 8 <= file.Length;)
        {
            var id = BitConverter.ToUInt32(file, at);
            // A size past the file's end (a stream's 0xFFFFFFFF): what the file holds.
            var size = (int)Math.Min(BitConverter.ToUInt32(file, at + 4), (uint)(file.Length - at - 8));
            var body = at + 8;
            if (id == 0x20746D66 && size >= 16)
            {
                channels = BitConverter.ToUInt16(file, body + 2);
                rate = (int)BitConverter.ToUInt32(file, body + 4);
                bits = BitConverter.ToUInt16(file, body + 14);
            }
            else if (id == 0x61746164)
            {
                if (channels != 1 || bits != 16 || rate <= 0)
                {
                    PluginService.Log.Warning($"[stage sounds] {name} is {channels} channel(s) of {bits} bits; the deck plays one of 16.");
                    return null;
                }
                var count = size / 2;
                var samples = new short[count];
                Buffer.BlockCopy(file, body, samples, 0, count * 2);
                return (samples, rate);
            }
            at = body + size + (size & 1);
        }
        PluginService.Log.Warning($"[stage sounds] {name} has no samples.");
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormat
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public IntPtr User;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out IntPtr device, uint deviceId, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);

    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr device, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr device);

    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr device);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
}
