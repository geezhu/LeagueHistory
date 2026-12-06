using System.Runtime.InteropServices;

namespace League.Services;

/// <summary>
/// Tracks a target top-level window's client-area bounds using Win32 WinEvent hooks so overlays
/// move synchronously with the League client without high-frequency polling.
/// </summary>
public sealed class ClientWindowTracker : IDisposable
{
    private const uint EventSystemMinimizeStart = 0x0016;
    private const uint EventSystemMinimizeEnd = 0x0017;
    private const uint EventObjectLocationChange = 0x800B;
    private const uint WinEventOutOfContext = 0x0000;
    private const uint WinEventSkipOwnProcess = 0x0002;
    private const int ObjIdWindow = 0;

    private readonly WinEventDelegate _callback;
    private IntPtr _target;
    private IntPtr _locationHook;
    private IntPtr _minimizeHook;
    private bool _disposed;

    public ClientWindowTracker()
    {
        _callback = OnWinEvent;
    }

    public event EventHandler? Changed;

    public IntPtr Target => _target;

    public void Attach(IntPtr window)
    {
        if (_disposed)
        {
            return;
        }

        if (window == IntPtr.Zero || !IsWindow(window))
        {
            Detach();
            return;
        }

        if (_target == window && _locationHook != IntPtr.Zero)
        {
            return;
        }

        Detach();
        uint threadId = GetWindowThreadProcessId(window, out uint processId);
        if (processId == 0)
        {
            return;
        }

        _target = window;
        _locationHook = SetWinEventHook(
            EventObjectLocationChange,
            EventObjectLocationChange,
            IntPtr.Zero,
            _callback,
            processId,
            threadId,
            WinEventOutOfContext | WinEventSkipOwnProcess
        );
        _minimizeHook = SetWinEventHook(
            EventSystemMinimizeStart,
            EventSystemMinimizeEnd,
            IntPtr.Zero,
            _callback,
            processId,
            threadId,
            WinEventOutOfContext | WinEventSkipOwnProcess
        );
    }

    public void Detach()
    {
        if (_locationHook != IntPtr.Zero)
        {
            UnhookWinEvent(_locationHook);
            _locationHook = IntPtr.Zero;
        }

        if (_minimizeHook != IntPtr.Zero)
        {
            UnhookWinEvent(_minimizeHook);
            _minimizeHook = IntPtr.Zero;
        }

        _target = IntPtr.Zero;
    }

    /// <summary>
    /// Returns the screen-space client area of the window (excluding invisible DWM shadow borders).
    /// </summary>
    public static bool TryGetClientArea(IntPtr window, out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        if (window == IntPtr.Zero || !IsWindow(window) || IsIconic(window) || !IsWindowVisible(window))
        {
            return false;
        }

        if (GetClientRect(window, out var client) && client.Right > client.Left && client.Bottom > client.Top)
        {
            var topLeft = new POINT { X = client.Left, Y = client.Top };
            var bottomRight = new POINT { X = client.Right, Y = client.Bottom };
            if (ClientToScreen(window, ref topLeft) && ClientToScreen(window, ref bottomRight))
            {
                int width = bottomRight.X - topLeft.X;
                int height = bottomRight.Y - topLeft.Y;
                if (width > 0 && height > 0)
                {
                    bounds = new Rectangle(topLeft.X, topLeft.Y, width, height);
                    return true;
                }
            }
        }

        if (GetWindowRect(window, out var rect) && rect.Right > rect.Left && rect.Bottom > rect.Top)
        {
            bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            return true;
        }

        return false;
    }

    private void OnWinEvent(
        IntPtr hook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint eventThread,
        uint eventTime
    )
    {
        if (_disposed || hwnd == IntPtr.Zero || hwnd != _target)
        {
            return;
        }

        if (eventType == EventObjectLocationChange && idObject != ObjIdWindow)
        {
            return;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
    }

    private delegate void WinEventDelegate(
        IntPtr hook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint eventThread,
        uint eventTime
    );

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr module,
        WinEventDelegate callback,
        uint processId,
        uint threadId,
        uint flags
    );

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref POINT point);
}
