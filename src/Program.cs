namespace HePedalCurves;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--probe-game-output"]) return VJoyOutput.ProbeForSetup();
        if (args is ["--watch-isolation", var pid, var ticks] && int.TryParse(pid, out int owner) &&
            long.TryParse(ticks, out long started)) return PedalIsolation.WatchOwner(owner, started);
        if (args is ["--apply-startup"] or ["--remove-startup"])
        {
            try
            {
                WindowsStartup.SetEnabled(args[0] == "--apply-startup" && Preferences.Load().StartWithWindows);
                return 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                System.Security.SecurityException or System.Text.Json.JsonException)
            {
                System.Diagnostics.Trace.WriteLine(ex);
                return 1;
            }
        }

        using var instance = new Mutex(true, "Local\\HePedalCurves", out bool first);
        if (!first)
        {
            MessageBox.Show(Language.Text("PedalShaper 已经在运行。", "PedalShaper is already running."), "PedalShaper");
            return 0;
        }

        try { PedalIsolation.Recover(); }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or
            System.Text.Json.JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            System.Diagnostics.Trace.WriteLine(ex);
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }
}
