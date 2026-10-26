using System.Runtime.InteropServices;

namespace League.UIHelpers;

/// <summary>
/// Stops a control and everything in it from painting until disposed, then repaints it all in one pass. A page switch
/// moves, hides and shows hundreds of child windows in several steps; <see cref="Control.SuspendLayout"/> only defers
/// the layout, so each step used to be painted on its own and the old and new page showed through each other.
/// Does nothing for a control without a window yet.
/// </summary>
public sealed class RedrawSuspension : IDisposable
{
    private const int SetRedraw = 0x000B;
    private const uint Erase = 0x0004;
    private const uint Invalidate = 0x0001;
    private const uint AllChildren = 0x0080;
    private const uint UpdateNow = 0x0100;
    private const uint Frame = 0x0400;

    private readonly Control _control;
    private readonly bool _suspended;

    public RedrawSuspension(Control control)
    {
        _control = control;
        if (control.IsHandleCreated && !control.IsDisposed)
        {
            SendMessage(control.Handle, SetRedraw, IntPtr.Zero, IntPtr.Zero);
            _suspended = true;
        }
    }

    public void Dispose()
    {
        if (!_suspended || _control.IsDisposed || !_control.IsHandleCreated)
        {
            return;
        }

        SendMessage(_control.Handle, SetRedraw, 1, IntPtr.Zero);
        // Turning painting back on does not repaint what changed meanwhile; the whole tree is drawn now, at once.
        RedrawWindow(_control.Handle, IntPtr.Zero, IntPtr.Zero, Erase | Frame | Invalidate | AllChildren | UpdateNow);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RedrawWindow(IntPtr window, IntPtr updateRect, IntPtr updateRegion, uint flags);
}
