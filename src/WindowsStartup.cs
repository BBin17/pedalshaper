using Microsoft.Win32;

namespace HePedalCurves;

internal static class WindowsStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Entry = "PedalShaper";

    public static void SetEnabled(bool enabled)
    {
        using var key = enabled ? Registry.CurrentUser.CreateSubKey(RunKey) :
            Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null) return;
        string executable = Environment.ProcessPath ?? throw new IOException("Cannot find PedalShaper's executable.");
        var command = $"\"{executable}\"";
        if (enabled)
        {
            if (!string.Equals(key.GetValue(Entry) as string, command, StringComparison.OrdinalIgnoreCase))
                key.SetValue(Entry, command);
        }
        else if (string.Equals(key.GetValue(Entry) as string, command, StringComparison.OrdinalIgnoreCase))
        {
            key.DeleteValue(Entry, throwOnMissingValue: false);
        }
    }
}
