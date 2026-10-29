using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using WinRT;

namespace League.Services;

/// <summary>
/// One frame of a window through Windows.Graphics.Capture. It captures the window itself, so Game Bar, pinned widgets
/// and the mouse pointer over the game are not in the frame. In exclusive fullscreen the frame may come back black,
/// which reads as no cards. Windows 11 outlines the window in yellow while the capture runs, for a moment.
/// </summary>
public static class GameWindowCapture
{
    private const int HardwareDriver = 1,
        WarpDriver = 5;
    private const uint BgraSupport = 0x20,
        SdkVersion = 7;
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(2);

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow([In] IntPtr window, [In] ref Guid iid);

        IntPtr CreateForMonitor([In] IntPtr monitor, [In] ref Guid iid);
    }

    /// <summary>The game's window, or zero when the game is not running.</summary>
    public static IntPtr FindGameWindow() => FindWindow("RiotWindowClass", null);

    /// <summary>Null when the window is missing, minimized or has no size, or capture is not supported.</summary>
    /// <exception cref="TimeoutException">The window produced no frame within two seconds.</exception>
    public static async Task<Bitmap?> CaptureAsync(IntPtr window, CancellationToken token)
    {
        if (window == IntPtr.Zero || IsIconic(window) || !GraphicsCaptureSession.IsSupported())
        {
            return null;
        }

        var item = CreateItem(window);
        if (item.Size.Width <= 0 || item.Size.Height <= 0)
        {
            return null;
        }

        using var device = CreateDevice();
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            device,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            1,
            item.Size
        );
        using var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        var arrived = new TaskCompletionSource<Direct3D11CaptureFrame>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        void OnFrame(Direct3D11CaptureFramePool sender, object _)
        {
            try
            {
                var frame = sender.TryGetNextFrame();
                if (frame != null && !arrived.TrySetResult(frame))
                {
                    frame.Dispose();
                }
            }
            catch (ObjectDisposedException)
            {
                // A frame raced the end of the capture; the pool is already closed and nothing waits for it.
            }
        }

        pool.FrameArrived += OnFrame;
        try
        {
            session.StartCapture();
            using var frame = await arrived.Task.WaitAsync(FrameTimeout, token);
            using var copy = await SoftwareBitmap
                .CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore)
                .AsTask(token);
            return ToBitmap(copy);
        }
        finally
        {
            pool.FrameArrived -= OnFrame;
        }
    }

    private static GraphicsCaptureItem CreateItem(IntPtr window)
    {
        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        // IGraphicsCaptureItem's interface id.
        var id = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        IntPtr pointer = interop.CreateForWindow(window, ref id);
        try
        {
            return GraphicsCaptureItem.FromAbi(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    // A hardware device, or the software rasterizer on a machine without one.
    private static IDirect3DDevice CreateDevice()
    {
        IntPtr d3d = IntPtr.Zero,
            context = IntPtr.Zero,
            dxgi = IntPtr.Zero,
            inspectable = IntPtr.Zero;
        try
        {
            int result = D3D11CreateDevice(
                IntPtr.Zero,
                HardwareDriver,
                IntPtr.Zero,
                BgraSupport,
                IntPtr.Zero,
                0,
                SdkVersion,
                out d3d,
                out _,
                out context
            );
            if (result < 0)
            {
                Marshal.ThrowExceptionForHR(
                    D3D11CreateDevice(
                        IntPtr.Zero,
                        WarpDriver,
                        IntPtr.Zero,
                        BgraSupport,
                        IntPtr.Zero,
                        0,
                        SdkVersion,
                        out d3d,
                        out _,
                        out context
                    )
                );
            }

            // IDXGIDevice's interface id.
            var id = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, ref id, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable));
            return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            foreach (var pointer in new[] { inspectable, dxgi, context, d3d })
            {
                if (pointer != IntPtr.Zero)
                {
                    Marshal.Release(pointer);
                }
            }
        }
    }

    // The game's alpha is not meaningful, so the copy is opaque.
    private static Bitmap ToBitmap(SoftwareBitmap source)
    {
        var buffer = new Windows.Storage.Streams.Buffer((uint)(source.PixelWidth * source.PixelHeight * 4));
        source.CopyToBuffer(buffer);
        byte[] pixels = buffer.ToArray();
        int sourceStride = pixels.Length / source.PixelHeight;
        int rowBytes = source.PixelWidth * 4;
        var bitmap = new Bitmap(source.PixelWidth, source.PixelHeight, PixelFormat.Format32bppRgb);
        var data = bitmap.LockBits(
            new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppRgb
        );
        try
        {
            for (int y = 0; y < bitmap.Height; y++)
            {
                Marshal.Copy(pixels, y * sourceStride, data.Scan0 + y * data.Stride, rowBytes);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return bitmap;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(
        IntPtr adapter,
        int driverType,
        IntPtr software,
        uint flags,
        IntPtr featureLevels,
        uint featureLevelCount,
        uint sdkVersion,
        out IntPtr device,
        out int featureLevel,
        out IntPtr context
    );

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);
}
