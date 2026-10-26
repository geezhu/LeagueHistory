namespace League.Controls;

/// <summary>
/// A small card that floats over the main window while a short wait runs, such as opening a player's profile: one
/// line saying what is loading and a loading bar under it. It is opaque on purpose, since a child control cannot be
/// see-through in WinForms and a translucent fill only shows up as a grey box.
/// </summary>
public sealed class LoadingCard : Panel
{
    private const int CardWidth = 280;
    private const int Inset = 24;
    private readonly Label _message = new()
    {
        TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Theme.Heading,
        AutoEllipsis = true,
    };
    private readonly LoadingBar _loading = new();
    private readonly Font _messageFont = new(Theme.FontName, 10f);

    public LoadingCard(string message)
    {
        DoubleBuffered = true;
        BackColor = Theme.Surface;
        _message.Font = _messageFont;
        _message.Text = message;
        Controls.Add(_message);
        Controls.Add(_loading);
        Size = new Size(CardWidth, 88);
        Arrange();
    }

    public string Message => _message.Text;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var border = new Pen(Theme.Divider);
        e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Arrange();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _messageFont.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Arrange()
    {
        int inner = Math.Max(80, Width - Inset * 2);
        _message.SetBounds(Inset, 22, inner, 24);
        int barWidth = Math.Min(160, inner);
        _loading.SetBounds((Width - barWidth) / 2, _message.Bottom + 14, barWidth, 4);
    }
}
