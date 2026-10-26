using System.Runtime.InteropServices;
using League.Tests.Support;
using League.UIHelpers;

namespace League.Tests.UIHelpers;

/// <summary>
/// Freezing a page's painting during a switch. Windows implements WM_SETREDRAW FALSE by taking the window's visible
/// style away while keeping it on screen, so that style is what tells a frozen window from one that paints.
/// </summary>
[Trait("Category", "UI")]
public class RedrawSuspensionTests
{
    [Fact]
    public void New_AShownControl_StopsItsPainting()
    {
        UiHost.Run(host =>
        {
            var panel = Panel(host);

            using var redraw = new RedrawSuspension(panel);

            Assert.False(IsWindowVisible(panel.Handle));
        });
    }

    [Fact]
    public void Dispose_AfterFreezing_PaintsAgain()
    {
        UiHost.Run(host =>
        {
            var panel = Panel(host);

            new RedrawSuspension(panel).Dispose();

            Assert.True(IsWindowVisible(panel.Handle));
        });
    }

    [Fact]
    public void Dispose_ChildShownWhileFrozen_IsShownAfterwards()
    {
        UiHost.Run(host =>
        {
            var panel = Panel(host);
            var child = new Panel { Visible = false };
            panel.Controls.Add(child);

            using (new RedrawSuspension(panel))
            {
                child.Visible = true;
            }

            Assert.True(IsWindowVisible(child.Handle));
        });
    }

    [Fact]
    public void New_AControlWithoutAWindow_DoesNothing()
    {
        UiHost.Run(_ =>
        {
            using var panel = new Panel();

            new RedrawSuspension(panel).Dispose();

            Assert.False(panel.IsHandleCreated);
        });
    }

    [Fact]
    public void Dispose_TheControlWasDisposedMeanwhile_DoesNotThrow()
    {
        UiHost.Run(host =>
        {
            var panel = Panel(host);
            var redraw = new RedrawSuspension(panel);
            panel.Dispose();

            var error = Record.Exception(redraw.Dispose);

            Assert.Null(error);
        });
    }

    private static Panel Panel(Form host)
    {
        var panel = new Panel { Dock = DockStyle.Fill };
        host.Controls.Add(panel);
        return panel;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);
}
