namespace HePedalCurves;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var instance = new Mutex(true, "Local\\HePedalCurves", out bool first);
        if (!first)
        {
            MessageBox.Show(Language.Text("PedalShaper 已经在运行。", "PedalShaper is already running."), "PedalShaper");
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
