using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace NuGetDesktop.Markdown;

// libmpv's software render API writes directly into an Avalonia bitmap.
// No child window or platform-specific graphics context is required.
internal sealed unsafe class MpvPlayer : IDisposable
{
    const string Lib = "mpv";
    const int DoubleFormat = 5;
    const int BlockForTargetTime = 12;
    const ulong RenderUpdateFrame = 1;

    static readonly Lazy<nint> Windows = new(VideoRuntime.Load, LazyThreadSafetyMode.PublicationOnly);
    static MpvPlayer()
    {
        NativeLibrary.SetDllImportResolver(typeof(MpvPlayer).Assembly, (name, _, _) =>
        {
            if (name != Lib) return 0;
            if (OperatingSystem.IsWindows()) return Windows.Value;
            string[] paths = OperatingSystem.IsMacOS() ? ["libmpv.2.dylib", "/opt/homebrew/lib/libmpv.dylib", "/usr/local/lib/libmpv.dylib"]
                : ["libmpv.so.2"];
            foreach (var path in paths)
                if (NativeLibrary.TryLoad(path, out var library)) return library;
            throw new DllNotFoundException();
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Param(int type, void* data)
    {
        public int Type = type;
        public void* Data = data;
    }

    [DllImport(Lib)] static extern nint mpv_create();
    [DllImport(Lib)] static extern int mpv_initialize(nint handle);
    [DllImport(Lib)] static extern int mpv_set_option_string(nint handle, string name, string value);
    [DllImport(Lib)] static extern int mpv_command(nint handle, nint* args);
    [DllImport(Lib)] static extern int mpv_get_property(nint handle, string name, int format, void* value);
    [DllImport(Lib)] static extern int mpv_set_property(nint handle, string name, int format, double* value);
    [DllImport(Lib)] static extern int mpv_set_property_string(nint handle, string key, string value);
    [DllImport(Lib)] static extern int* mpv_wait_event(nint handle, double timeout);
    [DllImport(Lib)] static extern void mpv_set_wakeup_callback(nint handle, delegate* unmanaged<nint, void> callback, nint callbackContext);
    [DllImport(Lib)] static extern int mpv_render_context_create(out nint context, nint handle, Param* args);
    [DllImport(Lib)] static extern void mpv_render_context_set_update_callback(nint context, delegate* unmanaged<nint, void> callback, nint callbackContext);
    [DllImport(Lib)] static extern ulong mpv_render_context_update(nint context);
    [DllImport(Lib)] static extern int mpv_render_context_render(nint context, Param* args);
    [DllImport(Lib)] static extern void mpv_render_context_free(nint context);
    [DllImport(Lib)] static extern void mpv_terminate_destroy(nint handle);

    nint handle, context;
    readonly string file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.video");
    readonly Action<MpvPlayer>? onActivity;
    GCHandle callbackHandle;
    int disposed;
    int renderPending;
    int notifyScheduled;

    public WriteableBitmap Frame { get; private set; } = null!;
    internal int RenderedFrameCount { get; private set; }

    static void Check(int result)
    {
        if (result < 0) throw new InvalidDataException($"mpv error {result}");
    }

    readonly VideoStream? remote, audio;
    public MpvPlayer(byte[]? bytes, string format, Uri? url = null, HttpClient? transport = null, VideoSource? choice = null, double start = 0, bool paused = false, Action<MpvPlayer>? onActivity = null)
    {
        this.onActivity = onActivity;
        try
        {
            if (url != null) remote = new VideoStream(url, transport, choice?.Agent);
            else File.WriteAllBytes(file, bytes!);
            if (choice?.Audio != null) audio = new VideoStream(choice.Audio, transport, choice.Agent);
            handle = mpv_create();
            if (handle == 0) throw new InvalidOperationException();
            void Option(string key, string value) => Check(mpv_set_option_string(handle, key, value));
            Option("vo", "libmpv");
            if (audio != null) Option("aid", "1");
            Option("config", "no");
            Option("load-scripts", "no");
            Option("ytdl", "no");
            Option("sub-auto", "no");
            Option("ordered-chapters", "no");
            Option("autoload-files", "no");
            Option("audio-file-auto", "no");
            Option("keep-open", "yes");
            Option("demuxer", "lavf");
            Option("demuxer-lavf-format", format);
            Option("demuxer-lavf-o", "protocol_whitelist=none");
            if (start > 0) Option("start", start.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (paused) Option("pause", "yes");
            if (audio != null) Option("audio-files", "readmeaudio://track");
            Check(mpv_initialize(handle));
            fixed (byte* sw = "sw"u8)
            {
                Param* args = stackalloc Param[] { new(1, sw), default };
                Check(mpv_render_context_create(out context, handle, args));
            }
            int height = choice?.Height ?? 540;
            Frame = new WriteableBitmap(new PixelSize((height * 16 / 9 + 1) & ~1, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            callbackHandle = GCHandle.Alloc(this);
            var cookie = GCHandle.ToIntPtr(callbackHandle);
            mpv_render_context_set_update_callback(context, &OnRenderUpdate, cookie);
            mpv_set_wakeup_callback(handle, &OnWakeup, cookie);
            remote?.Register(handle);
            audio?.Register(handle, "readmeaudio");
            Command("loadfile", remote == null ? file : "readme://video");
        }
        catch { Dispose(); throw; }
    }

    [UnmanagedCallersOnly]
    static void OnRenderUpdate(nint cookie)
    {
        try
        {
            if (GCHandle.FromIntPtr(cookie).Target is MpvPlayer self && Volatile.Read(ref self.disposed) == 0)
            {
                Volatile.Write(ref self.renderPending, 1);
                self.SignalActivity();
            }
        }
        catch { }
    }

    [UnmanagedCallersOnly]
    static void OnWakeup(nint cookie)
    {
        try
        {
            if (GCHandle.FromIntPtr(cookie).Target is MpvPlayer self && Volatile.Read(ref self.disposed) == 0)
                self.SignalActivity();
        }
        catch { }
    }

    void SignalActivity()
    {
        if (onActivity != null && Interlocked.Exchange(ref notifyScheduled, 1) == 0)
            onActivity(this);
    }

    public void ClearPendingNotification() => Volatile.Write(ref notifyScheduled, 0);

    void Command(string name, string value)
    {
        nint* args = stackalloc nint[] { Marshal.StringToCoTaskMemUTF8(name), Marshal.StringToCoTaskMemUTF8(value), 0 };
        try { Check(mpv_command(handle, args)); }
        finally { Marshal.FreeCoTaskMem(args[0]); Marshal.FreeCoTaskMem(args[1]); }
    }

    public void Pause(bool pause) => Check(mpv_set_property_string(handle, "pause", pause ? "yes" : "no"));
    public bool Ended
    {
        get
        {
            int flag = 0;
            return mpv_get_property(handle, "eof-reached", 3, &flag) >= 0 && flag != 0;
        }
    }

    public double Get(string key)
    {
        double value = 0;
        return mpv_get_property(handle, key, DoubleFormat, &value) < 0 ? 0 : value;
    }
    public void Set(string key, double value) => Check(mpv_set_property(handle, key, DoubleFormat, &value));

    public void PumpEvents()
    {
        if (Volatile.Read(ref disposed) != 0 || handle == 0) return;
        int* ev;
        while (*(ev = mpv_wait_event(handle, 0)) != 0)
            if (*ev == 7) throw new InvalidDataException("Playback ended unexpectedly.");
    }

    public bool Draw()
    {
        if (Volatile.Read(ref disposed) != 0 || handle == 0 || context == 0) return false;
        PumpEvents();

        if (Interlocked.Exchange(ref renderPending, 0) == 0 && RenderedFrameCount > 0)
            return false;

        if ((mpv_render_context_update(context) & RenderUpdateFrame) == 0)
            return false;

        using var buffer = Frame.Lock();
        int* size = stackalloc int[] { buffer.Size.Width, buffer.Size.Height };
        nint stride = buffer.RowBytes;
        int block = 0;
        fixed (byte* format = "bgr0"u8)
        {
            Param* args = stackalloc Param[]
            {
                new(17, size),
                new(18, format),
                new(19, &stride),
                new(20, (void*)buffer.Address),
                new(BlockForTargetTime, &block),
                default
            };
            Check(mpv_render_context_render(context, args));
        }
        RenderedFrameCount++;
        return true;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        remote?.Stop();
        audio?.Stop();
        if (context != 0)
        {
            mpv_render_context_set_update_callback(context, null, 0);
            mpv_render_context_free(context);
        }
        if (handle != 0)
        {
            mpv_set_wakeup_callback(handle, null, 0);
            mpv_terminate_destroy(handle);
        }
        context = handle = 0;
        if (callbackHandle.IsAllocated) callbackHandle.Free();
        Frame?.Dispose();
        remote?.Dispose();
        audio?.Dispose();
        try { File.Delete(file); } catch (IOException) { }
    }
}
