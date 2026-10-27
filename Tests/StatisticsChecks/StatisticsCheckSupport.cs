internal static class StatisticsCheckSupport
{
    /// <summary>A processor over the current globals; the checks that swap <c>Globals</c> do so before they call this.</summary>
    public static League.Parsers.MatchQueryProcessor NewQueryProcessor()
    {
        var resources = League.FormMain.Globals.resLoading;
        return new League.Parsers.MatchQueryProcessor(
            resources,
            new League.Parsers.PlayerMatchDataFetcher(
                League.FormMain.Globals.lcuClient,
                League.FormMain.Globals.sgpClient
            ),
            new League.Managers.PlayerCardFactory(resources)
        );
    }

    public static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    public static Control[] Children(Control parent) =>
        parent.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(Children(child))).ToArray();

    public static Form HiddenForm(Size size) =>
        new ServicesForm
        {
            ClientSize = size,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-30000, -30000),
            Opacity = 0,
        };

    public static void PumpUntil(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!ready() && DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
        Check(ready(), "The simulated UI result completed within five seconds.");
    }
}

/// <summary>A window that hands its controls the session and resources a check chooses, like the main window does.</summary>
internal sealed class ServicesForm : Form, League.Infrastructure.IGameServicesHost
{
    public League.Clients.LcuSession Lcu { get; set; } = new();

    public League.Clients.SgpSession Sgp { get; set; } = new();

    public League.Infrastructure.ResourceLoading Resources { get; set; } = new();
}
