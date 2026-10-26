namespace League
{
    internal static class Program
    {
        /// <summary>
        ///  The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            if (
                args.Length == 1
                && args[0] is "--test-game-chat-once" or "--test-game-enter-once" or "--test-game-chat-short-once"
            )
            {
                // Command-line probe: no window or message loop exists yet, so blocking Main is safe.
                Environment.ExitCode = Services
                    .GameChatSendProbe.RunAsync(
                        args[0] == "--test-game-enter-once",
                        args[0] == "--test-game-chat-short-once"
                    )
                    .GetAwaiter()
                    .GetResult();
                return;
            }
            // Before any window exists: the unhandled-exception mode cannot change afterwards.
            Services.CrashReporter.Install();
            // To customize application configuration such as set high DPI settings or default font,
            // see https://aka.ms/applicationconfiguration.
            ApplicationConfiguration.Initialize();
            if (args is [Services.GameBarSetupCommand.Argument])
            {
                Environment.ExitCode = Services.GameBarSetupCommand.Run();
                return;
            }
            Services.SetupEnvironment.WaitForPreviousInstance(args);
            Services.LogRetention.CleanInBackground();
            Services.AppLog.Shared.Info(Services.LogCategory.App, "程序启动");
            try
            {
                Application.Run(new FormMain());
            }
            finally
            {
                // The background writer may still hold the last few lines; flush them before the process ends.
                Services.AppLog.Shared.Shutdown();
            }
            //Application.Run(new Search());
        }
    }
}
