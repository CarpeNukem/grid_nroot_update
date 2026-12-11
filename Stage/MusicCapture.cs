using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace GridNrootUpdate.Stage;

/// <summary>What the stage listens to.</summary>
internal enum MusicSource
{
    /// <summary>The game's own sound alone (its music, and its effects and voices with it), through Windows'
    /// per-process loopback (Windows 10 2004 and later).</summary>
    Game,

    /// <summary>Everything the PC plays on its default output: a music player, a stream, voice chat, the game.</summary>
    WholePc,
}

/// <summary>
/// Listens to what the player hears, through Windows' own audio (WASAPI loopback: nothing extra ships with the deck),
/// and hands it on as mono samples. It reads, never plays or changes anything, on a thread of its own, from
/// <see cref="Start"/> until <see cref="Dispose"/>.
///
/// Windows' audio interfaces are COM. Dalamud loads plugins so that they can be unloaded, and .NET's built-in COM
/// interop refuses types from such assemblies, so this calls the interfaces through their function tables itself, and
/// builds the one object Windows calls back (the activation's completion handler) by hand.
/// </summary>
internal sealed unsafe class MusicCapture : IDisposable
{
    // The format asked of the game's loopback, which has no format of its own to offer (Microsoft's sample uses the same).
    private const int GameRate = 44100, GameChannels = 2, GameBits = 16;

    // REFERENCE_TIME is in 100 ns: the buffer Windows keeps for us, and how long to wait for its signal before looking anyway.
    private const long BufferDuration = 1_000_000;
    private const int WaitMilliseconds = 20;

    private readonly MusicSource source;
    private readonly Action<ReadOnlySpan<float>, int> onSamples;
    private readonly Action<string> log;
    private readonly Thread thread;
    private volatile bool stopping;
    private volatile string state = "starting";
    private volatile bool failed;

    /// <param name="onSamples">Mono samples, -1 to 1, and their sample rate; called on the capture thread.</param>
    /// <param name="log">Where to note what happened.</param>
    public MusicCapture(MusicSource source, Action<ReadOnlySpan<float>, int> onSamples, Action<string> log)
    {
        this.source = source;
        this.onSamples = onSamples;
        this.log = log;
        thread = new Thread(Run) { IsBackground = true, Name = "Grid stage music" };
        thread.SetApartmentState(ApartmentState.MTA);
    }

    public MusicSource Source => source;

    /// <summary>What it is doing, for the window: the format it hears, or why it can't.</summary>
    public string State => state;

    public bool Failed => failed;

    public void Start() => thread.Start();

    public void Dispose()
    {
        stopping = true;
        if (thread.IsAlive && !thread.Join(1000))
            log("The capture thread didn't stop within a second.");
    }

    private void Run()
    {
        var comResult = CoInitializeEx(IntPtr.Zero, CoinitMultithreaded);
        IntPtr client = IntPtr.Zero, capture = IntPtr.Zero, format = IntPtr.Zero;
        var ownFormat = false;
        using var signal = new AutoResetEvent(false);
        try
        {
            if (source == MusicSource.Game)
            {
                client = ActivateGameLoopback();
                format = GameFormat();
                ownFormat = true;
            }
            else
            {
                client = ActivateDefaultOutput();
                Check(AudioClient.GetMixFormat(client, out format), "read the output's format");
            }

            var (rate, channels, kind, bits, blockAlign) = Describe(format);
            if (kind == SampleKind.Unknown)
                throw new InvalidOperationException($"the output's samples are a format this doesn't read ({bits}-bit).");

            var flags = StreamFlagsLoopback | StreamFlagsEventCallback | (source == MusicSource.Game ? StreamFlagsAutoConvertPcm : 0);
            Check(AudioClient.Initialize(client, ShareModeShared, flags, BufferDuration, 0, format, IntPtr.Zero), "start listening");
            Check(AudioClient.SetEventHandle(client, signal.SafeWaitHandle.DangerousGetHandle()), "set up the signal");
            var captureId = IidAudioCaptureClient;
            Check(AudioClient.GetService(client, &captureId, out capture), "open the capture");
            Check(AudioClient.Start(client), "start the capture");

            state = $"listening to {(source == MusicSource.Game ? "the game" : "the whole PC")}: {rate} Hz, {channels} channel(s), " +
                    $"{bits}-bit {(kind == SampleKind.Float ? "float" : "PCM")}";
            log(state);

            var mono = new float[rate / 2];
            while (!stopping)
            {
                signal.WaitOne(WaitMilliseconds);
                while (!stopping)
                {
                    Check(CaptureClient.GetNextPacketSize(capture, out var waiting), "read the next packet's size");
                    if (waiting == 0)
                        break;
                    Check(CaptureClient.GetBuffer(capture, out var data, out var frames, out var bufferFlags), "read a packet");
                    try
                    {
                        var count = (int)Math.Min(frames, (uint)mono.Length);
                        if ((bufferFlags & BufferFlagsSilent) != 0 || data == IntPtr.Zero)
                            Array.Clear(mono, 0, count);
                        else
                            ToMono(data, count, channels, kind, bits, blockAlign, mono);
                        onSamples(mono.AsSpan(0, count), rate);
                    }
                    finally
                    {
                        CaptureClient.ReleaseBuffer(capture, frames);
                    }
                }
            }

            AudioClient.Stop(client);
            state = "stopped";
        }
        catch (Exception ex)
        {
            failed = true;
            state = "can't listen: " + ex.Message;
            log($"Capture failed: {ex}");
        }
        finally
        {
            Release(capture);
            Release(client);
            if (format != IntPtr.Zero)
            {
                if (ownFormat)
                    Marshal.FreeHGlobal(format);
                else
                    Marshal.FreeCoTaskMem(format);
            }
            if (comResult >= 0)
                CoUninitialize();
        }
    }

    private enum SampleKind { Unknown, Pcm, Float }

    private static (int Rate, int Channels, SampleKind Kind, int Bits, int BlockAlign) Describe(IntPtr format)
    {
        var tag = (ushort)Marshal.ReadInt16(format, 0);
        var channels = (ushort)Marshal.ReadInt16(format, 2);
        var rate = Marshal.ReadInt32(format, 4);
        var blockAlign = (ushort)Marshal.ReadInt16(format, 12);
        var bits = (ushort)Marshal.ReadInt16(format, 14);

        // WAVE_FORMAT_EXTENSIBLE names the real format in its SubFormat GUID (offset 24), whose first field is the tag.
        if (tag == 0xFFFE)
            tag = (ushort)Marshal.ReadInt32(format, 24);

        var kind = tag switch
        {
            1 when bits is 16 or 24 or 32 => SampleKind.Pcm,
            3 when bits == 32 => SampleKind.Float,
            _ => SampleKind.Unknown,
        };
        return (rate, channels, kind, bits, blockAlign);
    }

    private static void ToMono(IntPtr data, int frames, int channels, SampleKind kind, int bits, int blockAlign, float[] mono)
    {
        var bytes = (byte*)data;
        var share = 1f / channels;
        for (var frame = 0; frame < frames; frame++)
        {
            var at = bytes + frame * blockAlign;
            var sum = 0f;
            for (var channel = 0; channel < channels; channel++)
            {
                sum += kind == SampleKind.Float
                    ? ((float*)at)[channel]
                    : bits switch
                    {
                        16 => ((short*)at)[channel] / 32768f,
                        24 => ((at[channel * 3] << 8) | (at[channel * 3 + 1] << 16) | (at[channel * 3 + 2] << 24)) / 2147483648f,
                        _ => ((int*)at)[channel] / 2147483648f,
                    };
            }
            mono[frame] = sum * share;
        }
    }

    private static IntPtr GameFormat()
    {
        // WAVEFORMATEX: tag, channels, rate, bytes a second, block align, bits, extra size.
        var format = Marshal.AllocHGlobal(18);
        Marshal.WriteInt16(format, 0, 1);
        Marshal.WriteInt16(format, 2, GameChannels);
        Marshal.WriteInt32(format, 4, GameRate);
        Marshal.WriteInt32(format, 8, GameRate * GameChannels * GameBits / 8);
        Marshal.WriteInt16(format, 12, GameChannels * GameBits / 8);
        Marshal.WriteInt16(format, 14, GameBits);
        Marshal.WriteInt16(format, 16, 0);
        return format;
    }

    private static IntPtr ActivateDefaultOutput()
    {
        var enumeratorClass = ClsidMMDeviceEnumerator;
        var enumeratorId = IidMMDeviceEnumerator;
        Check(CoCreateInstance(&enumeratorClass, IntPtr.Zero, ClsctxAll, &enumeratorId, out var enumerator), "open Windows' audio devices");
        IntPtr device = IntPtr.Zero;
        try
        {
            var getDefault = (delegate* unmanaged[Stdcall]<IntPtr, int, int, IntPtr*, int>)Slot(enumerator, 4);
            Check(getDefault(enumerator, DataFlowRender, RoleConsole, &device), "find the default output");
            var clientId = IidAudioClient;
            IntPtr client;
            var activate = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, int, IntPtr, IntPtr*, int>)Slot(device, 3);
            Check(activate(device, &clientId, ClsctxAll, IntPtr.Zero, &client), "open the default output");
            return client;
        }
        finally
        {
            Release(device);
            Release(enumerator);
        }
    }

    private static IntPtr ActivateGameLoopback()
    {
        // AUDIOCLIENT_ACTIVATION_PARAMS: process loopback (1), of this process (the game) and every process it starts (0).
        var parameters = stackalloc int[3] { 1, Environment.ProcessId, 0 };
        // PROPVARIANT holding them as a blob: vt VT_BLOB (65), then the blob's size and pointer at offset 8.
        var variant = stackalloc byte[24];
        new Span<byte>(variant, 24).Clear();
        *(ushort*)variant = 65;
        *(int*)(variant + 8) = 12;
        *(IntPtr*)(variant + 16) = (IntPtr)parameters;

        using var handler = new CompletionHandler();
        var clientId = IidAudioClient;
        IntPtr operation;
        fixed (char* path = ProcessLoopbackDevice)
            Check(ActivateAudioInterfaceAsync(path, &clientId, (IntPtr)variant, handler.Pointer, &operation), "ask Windows for the game's sound");
        try
        {
            if (!handler.Done.Wait(5000))
                throw new TimeoutException("Windows didn't answer within five seconds.");
            int result;
            IntPtr activated;
            var getResult = (delegate* unmanaged[Stdcall]<IntPtr, int*, IntPtr*, int>)Slot(operation, 3);
            Check(getResult(operation, &result, &activated), "read Windows' answer");
            Check(result, "open the game's sound (it needs Windows 10 2004 or later)");
            return activated;
        }
        finally
        {
            Release(operation);
        }
    }

    private static void Check(int result, string doing)
    {
        if (result < 0)
            throw new InvalidOperationException($"couldn't {doing} (0x{result:X8}).");
    }

    // ---- COM by hand ----

    private static void* Slot(IntPtr comObject, int index) => (*(void***)comObject)[index];

    private static void Release(IntPtr comObject)
    {
        if (comObject != IntPtr.Zero)
            ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(comObject, 2))(comObject);
    }

    /// <summary>IAudioClient (audioclient.h), by its function table.</summary>
    private static class AudioClient
    {
        public static int Initialize(IntPtr client, int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr session)
            => ((delegate* unmanaged[Stdcall]<IntPtr, int, int, long, long, IntPtr, IntPtr, int>)Slot(client, 3))(
                client, shareMode, streamFlags, bufferDuration, periodicity, format, session);

        public static int GetMixFormat(IntPtr client, out IntPtr format)
        {
            IntPtr found;
            var result = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(client, 8))(client, &found);
            format = found;
            return result;
        }

        public static int Start(IntPtr client) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(client, 10))(client);

        public static int Stop(IntPtr client) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(client, 11))(client);

        public static int SetEventHandle(IntPtr client, IntPtr handle)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(client, 13))(client, handle);

        public static int GetService(IntPtr client, Guid* id, out IntPtr service)
        {
            IntPtr found;
            var result = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Slot(client, 14))(client, id, &found);
            service = found;
            return result;
        }
    }

    /// <summary>IAudioCaptureClient (audioclient.h), by its function table.</summary>
    private static class CaptureClient
    {
        public static int GetBuffer(IntPtr capture, out IntPtr data, out uint frames, out int flags)
        {
            IntPtr d;
            uint f;
            int fl;
            ulong position, qpc;
            var result = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, uint*, int*, ulong*, ulong*, int>)Slot(capture, 3))(
                capture, &d, &f, &fl, &position, &qpc);
            (data, frames, flags) = (d, f, fl);
            return result;
        }

        public static int ReleaseBuffer(IntPtr capture, uint frames)
            => ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Slot(capture, 4))(capture, frames);

        public static int GetNextPacketSize(IntPtr capture, out uint frames)
        {
            uint f;
            var result = ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Slot(capture, 5))(capture, &f);
            frames = f;
            return result;
        }
    }

    /// <summary>
    /// The IActivateAudioInterfaceCompletionHandler Windows calls when the game's sound is ready: a COM object made by
    /// hand (a function table of delegates, a reference count, and a handle back to this), which also answers for
    /// IAgileObject, as Windows asks. It frees itself when Windows and we have both let go.
    /// </summary>
    private sealed class CompletionHandler : IDisposable
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int QueryInterfaceFn(IntPtr self, Guid* id, IntPtr* found);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint CountFn(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CompletedFn(IntPtr self, IntPtr operation);

        // Kept for as long as the deck is loaded: Windows holds pointers to them.
        private static readonly QueryInterfaceFn QueryInterface = OnQueryInterface;
        private static readonly CountFn AddRef = OnAddRef, ReleaseRef = OnRelease;
        private static readonly CompletedFn Completed = OnCompleted;
        private static readonly IntPtr Table = MakeTable();

        public readonly ManualResetEventSlim Done = new(false);

        public CompletionHandler()
        {
            // The object: its function table, its reference count (ours: 1), and a handle back to this.
            Pointer = Marshal.AllocHGlobal(3 * sizeof(long));
            ((IntPtr*)Pointer)[0] = Table;
            ((long*)Pointer)[1] = 1;
            ((IntPtr*)Pointer)[2] = GCHandle.ToIntPtr(GCHandle.Alloc(this));
        }

        public IntPtr Pointer { get; }

        public void Dispose() => OnRelease(Pointer);

        private static IntPtr MakeTable()
        {
            var table = Marshal.AllocHGlobal(4 * IntPtr.Size);
            ((IntPtr*)table)[0] = Marshal.GetFunctionPointerForDelegate(QueryInterface);
            ((IntPtr*)table)[1] = Marshal.GetFunctionPointerForDelegate(AddRef);
            ((IntPtr*)table)[2] = Marshal.GetFunctionPointerForDelegate(ReleaseRef);
            ((IntPtr*)table)[3] = Marshal.GetFunctionPointerForDelegate(Completed);
            return table;
        }

        private static int OnQueryInterface(IntPtr self, Guid* id, IntPtr* found)
        {
            if (*id == IidUnknown || *id == IidCompletionHandler || *id == IidAgileObject)
            {
                *found = self;
                OnAddRef(self);
                return 0;
            }
            *found = IntPtr.Zero;
            return unchecked((int)0x80004002); // E_NOINTERFACE
        }

        private static uint OnAddRef(IntPtr self) => (uint)Interlocked.Increment(ref ((long*)self)[1]);

        private static uint OnRelease(IntPtr self)
        {
            var left = Interlocked.Decrement(ref ((long*)self)[1]);
            if (left == 0)
            {
                GCHandle.FromIntPtr(((IntPtr*)self)[2]).Free();
                Marshal.FreeHGlobal(self);
            }
            return (uint)left;
        }

        private static int OnCompleted(IntPtr self, IntPtr operation)
        {
            if (GCHandle.FromIntPtr(((IntPtr*)self)[2]).Target is CompletionHandler handler)
                handler.Done.Set();
            return 0;
        }
    }

    // ---- Windows' audio (mmdeviceapi.h, audioclient.h, audioclientactivationparams.h, combaseapi.h) ----

    private const string ProcessLoopbackDevice = "VAD\\Process_Loopback";
    private static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidMMDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid IidAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid IidAudioCaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    private static readonly Guid IidUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IidCompletionHandler = new("41D949AB-9862-444A-80F6-C261334DA5EB");
    private static readonly Guid IidAgileObject = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
    private const int DataFlowRender = 0, RoleConsole = 0, ClsctxAll = 0x17, ShareModeShared = 0, CoinitMultithreaded = 0;
    private const int StreamFlagsLoopback = 0x00020000, StreamFlagsEventCallback = 0x00040000;
    private const int StreamFlagsAutoConvertPcm = unchecked((int)0x80000000);
    private const int BufferFlagsSilent = 0x2;

    [DllImport("Mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync(char* deviceInterfacePath, Guid* riid, IntPtr activationParams,
        IntPtr completionHandler, IntPtr* activationOperation);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(Guid* classId, IntPtr outer, int context, Guid* interfaceId, out IntPtr created);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(IntPtr reserved, int coInit);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();
}
