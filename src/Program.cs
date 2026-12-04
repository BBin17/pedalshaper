namespace HePedalCurves;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var instance = new Mutex(true, "Local\\HePedalCurves", out bool first);
        if (!first)
        {
            MessageBox.Show(Language.Text("HE 踏板曲线已经在运行。", "HE Pedal Curves is already running."),
                Language.Text("HE 踏板曲线", "HE Pedal Curves"));
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
