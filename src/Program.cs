namespace HePedalCurves;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--probe-game-output"]) return VJoyOutput.ProbeForSetup();

        using var instance = new Mutex(true, "Local\\HePedalCurves", out bool first);
        if (!first)
        {
            MessageBox.Show(Language.Text("PedalShaper 已经在运行。", "PedalShaper is already running."), "PedalShaper");
            return 0;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }
}
