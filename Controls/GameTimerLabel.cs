using League.Models;

namespace League.Controls;

/// <summary>
/// Shows a <see cref="GameClock"/>: the game time while it runs, the final time once the game is over, and nothing
/// when there is no game. It redraws once a second from the clock, which does the counting.
/// </summary>
public sealed class GameTimerLabel : Label
{
    private readonly GameClock _clock;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 1000 };

    public GameTimerLabel(GameClock clock)
    {
        _clock = clock;
        AutoSize = false;
        Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
        ForeColor = Theme.Heading;
        BackColor = Color.Transparent;
        TextAlign = ContentAlignment.MiddleLeft;
        _refresh.Tick += (_, _) => RefreshText();
        RefreshText();
        _refresh.Start();
    }

    /// <summary>What the label says for a clock state and time; empty when there is nothing to show.</summary>
    public static string Describe(GameClockState state, TimeSpan? elapsed) =>
        (state, elapsed) switch
        {
            (GameClockState.Waiting, _) => "对局时间  --:--",
            (GameClockState.Running, { } time) => "对局时间  " + GameClock.Format(time),
            (GameClockState.Ended, { } time) => "本局用时  " + GameClock.Format(time),
            _ => "",
        };

    private void RefreshText()
    {
        string text = Describe(_clock.State, _clock.Elapsed);
        if (Text != text)
        {
            Text = text;
        }

        Visible = text.Length > 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _refresh.Dispose();
            Font.Dispose();
        }

        base.Dispose(disposing);
    }
}
