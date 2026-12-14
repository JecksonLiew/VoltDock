namespace VoltDock.Services;

/// <summary>
/// Lightweight runtime bilingual helper ("zh" / "en") for C#-formatted dynamic strings.
/// Static XAML strings live in Resources/Strings.zh.xaml &amp; Resources/Strings.en.xaml.
/// </summary>
public static class Loc
{
    public static string CurrentLanguage { get; set; } = "zh";
    public static bool IsEnglish => CurrentLanguage.Equals("en", StringComparison.OrdinalIgnoreCase);

    public static string Pick(string zh, string en) => IsEnglish ? en : zh;
}
