using System.Globalization;

namespace HePedalCurves;

internal enum AppLanguage { System, Chinese, English }

internal readonly record struct Bilingual(string Chinese, string English)
{
    public string Text => Language.Text(Chinese, English);
}

internal static class Language
{
    public static AppLanguage Selection { get; set; }

    public static bool Chinese => Selection == AppLanguage.Chinese || Selection == AppLanguage.System &&
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";

    public static string Text(string chinese, string english) => Chinese ? chinese : english;

    public static T Caption<T>(this T control, string chinese, string english) where T : Control
    {
        control.Tag = new Bilingual(chinese, english);
        control.Text = Text(chinese, english);
        return control;
    }

    public static void RefreshTree(Control control)
    {
        if (control.Tag is Bilingual caption) control.Text = caption.Text;
        foreach (Control child in control.Controls) RefreshTree(child);
    }
}
