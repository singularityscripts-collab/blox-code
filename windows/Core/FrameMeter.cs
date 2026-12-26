using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BloxCode.Core;

/// <summary>
/// Counts the frames a window shows, from outside it: Windows.Graphics.Capture, the documented way
/// screen recorders use, hands over each new picture with its time. Only the times are looked at; the
/// pictures are thrown away unread (and cut to a tiny corner, so counting them costs next to
/// nothing). Nothing is opened, read or changed in Roblox, and no administrator rights are needed.
/// It can't count above the screen's own rate, and a minimized window shows no frames.
/// The interfaces are called by hand: the .NET projection of them would add some 25 MB to the app.
/// </summary>
public static unsafe class FrameMeter
{
    /// <summary>The frame times over a stretch of time (100 ns ticks); null when Windows can't capture that window.</summary>
    public static Task<List<long>?> MeasureAsync(IntPtr window, TimeSpan duration, CancellationToken ct = default) => Task.Factory.StartNew(() =>
    {
        try
        {
            return Measure(window, duration, ct);
        }
        catch (Exception ex) when (ex is COMException or DllNotFoundException or EntryPointNotFoundException or InvalidCastException)
        {
            // Before Windows 10 1903, or a window that refuses to be captured.
            Logger.Warn("FrameMeter", ex.Message);
            return null;
        }
    }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static List<long> Measure(IntPtr window, TimeSpan duration, CancellationToken ct)
    {
        IntPtr d3d = 0, context = 0, dxgi = 0, inspectable = 0, device = 0, items = 0, item = 0, pools = 0, pool = 0, session = 0;
        bool com = RoInitialize(1) >= 0;   // Multithreaded: this thread is ours alone.
        try
        {
            Check(D3D11CreateDevice(0, DriverHardware, 0, BgraSupport, 0, 0, SdkVersion, out d3d, out _, out context));
            dxgi = Query(d3d, DxgiDevice);
            Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable));
            device = Query(inspectable, Direct3DDevice);

            items = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", ItemInterop);
            var itemId = CaptureItem;
            IntPtr created;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)Method(items, 3))(items, window, &itemId, &created));
            item = created;

            // The picture itself isn't wanted, so its corner will do.
            pools = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", FramePoolStatics2);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int, Size, IntPtr*, int>)Method(pools, 6))(pools, device, Bgra8, 4, new Size { Width = 16, Height = 16 }, &created));
            pool = created;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Method(pool, 10))(pool, item, &created));
            session = created;
            // Nice to have, refused by older Windows: no mouse pointer in the count, no coloured border.
            Turn(session, Session2, off: 7);
            Turn(session, Session3, off: 7);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(session, 6))(session));

            var times = new List<long>(1024);
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < duration)
            {
                ct.ThrowIfCancellationRequested();
                while (true)
                {
                    IntPtr frame;
                    Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Method(pool, 7))(pool, &frame));
                    if (frame == 0)
                        break;
                    long time;
                    int got = ((delegate* unmanaged[Stdcall]<IntPtr, long*, int>)Method(frame, 7))(frame, &time);
                    Close(ref frame);
                    Check(got);
                    times.Add(time);
                }
                Thread.Sleep(5);
            }
            return times;
        }
        finally
        {
            Close(ref session);
            Close(ref pool);
            foreach (IntPtr pointer in new[] { pools, item, items, device, inspectable, dxgi, context, d3d })
                if (pointer != 0)
                    Marshal.Release(pointer);
            if (com)
                RoUninitialize();
        }
    }

    private static void* Method(IntPtr instance, int slot) => (*(void***)instance)[slot];

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    private static IntPtr Query(IntPtr instance, Guid id)
    {
        Check(Marshal.QueryInterface(instance, in id, out IntPtr result));
        return result;
    }

    private static IntPtr Factory(string name, Guid id)
    {
        Check(WindowsCreateString(name, name.Length, out IntPtr text));
        try
        {
            Check(RoGetActivationFactory(text, in id, out IntPtr factory));
            return factory;
        }
        finally { WindowsDeleteString(text); }
    }

    private static void Turn(IntPtr session, Guid id, int off)
    {
        if (Marshal.QueryInterface(session, in id, out IntPtr option) != 0)
            return;
        ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)Method(option, off))(option, 0);
        Marshal.Release(option);
    }

    /// <summary>IClosable.Close, then the reference: a frame not closed keeps its buffer busy.</summary>
    private static void Close(ref IntPtr instance)
    {
        if (instance == 0)
            return;
        var id = Closable;
        if (Marshal.QueryInterface(instance, in id, out IntPtr closable) == 0)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(closable, 6))(closable);
            Marshal.Release(closable);
        }
        Marshal.Release(instance);
        instance = 0;
    }

    private const int DriverHardware = 1, SdkVersion = 7, Bgra8 = 87;
    private const uint BgraSupport = 0x20;

    private static readonly Guid
        DxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"),
        Direct3DDevice = new("a37624ab-8d5f-4650-9d3e-9eae3d9bc670"),
        ItemInterop = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"),
        CaptureItem = new("79c3f95b-31f7-4ec2-a464-632ef5d30760"),
        FramePoolStatics2 = new("589b103f-6bbc-5df5-a991-02e28b3b66d5"),
        Session2 = new("2c39ae40-7d2e-5044-804e-8b6799d4cf9e"),
        Session3 = new("f2cdd966-22ae-5ea1-9596-3a289344c3be"),
        Closable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");

    [StructLayout(LayoutKind.Sequential)]
    private struct Size { public int Width, Height; }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags, IntPtr levels, uint levelCount, uint sdk, out IntPtr device, out int level, out IntPtr context);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr device);

    [DllImport("combase.dll")]
    private static extern int RoInitialize(int type);

    [DllImport("combase.dll")]
    private static extern void RoUninitialize();

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr name, in Guid id, out IntPtr factory);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string text, int length, out IntPtr result);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr text);
}
