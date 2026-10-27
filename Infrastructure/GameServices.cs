using League.Clients;

namespace League.Infrastructure
{
    /// <summary>
    /// The client session, the match-data session and the game resources a window hands to the controls it hosts.
    /// </summary>
    public interface IGameServicesHost
    {
        LcuSession Lcu { get; }

        SgpSession Sgp { get; }

        ResourceLoading Resources { get; }
    }

    /// <summary>
    /// Finds the services behind a control: the nearest hosting window up its parent and owner chain, else the open
    /// main window, else an empty set (no client connected, no resources loaded).
    /// </summary>
    public static class GameServicesLocator
    {
        private static readonly Lazy<IGameServicesHost> None = new(() => new EmptyServices());

        public static IGameServicesHost For(Control? control)
        {
            for (Control? current = control; current != null; current = current.Parent ?? (current as Form)?.Owner)
            {
                if (current is IGameServicesHost host)
                {
                    return host;
                }
            }

            foreach (Form form in Application.OpenForms)
            {
                if (form is IGameServicesHost main)
                {
                    return main;
                }
            }

            return None.Value;
        }

        public static LcuSession GameLcu(this Control control) => For(control).Lcu;

        public static SgpSession GameSgp(this Control control) => For(control).Sgp;

        public static ResourceLoading GameResources(this Control control) => For(control).Resources;

        private sealed class EmptyServices : IGameServicesHost
        {
            public LcuSession Lcu { get; } = new();

            public SgpSession Sgp { get; } = new();

            public ResourceLoading Resources { get; } = new();
        }
    }
}
