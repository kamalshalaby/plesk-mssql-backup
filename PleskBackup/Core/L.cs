using PleskBackup.Data;

namespace PleskBackup.Core;

/// UI language. The English text in the code is the key; Arabic.cs holds the translations.
/// A text without a translation is shown in English.
public static class L
{
    public const string English = "en", Arabic = "ar";
    static string _language;

    public static string Language
    {
        get => _language ??= Repo.GetSetting("Language", English) == Arabic ? Arabic : English;
        set
        {
            Repo.SetSetting("Language", value);
            Repo.TranslateStarterPlans(value == Arabic);
            _language = value;
        }
    }

    public static bool IsArabic => Language == Arabic;

    public static string T(string english) =>
        IsArabic && ArabicText.Map.TryGetValue(english, out var ar) ? ar : english;

    public static string T(string english, params object[] args) => string.Format(T(english), args);

    /// Separator for lists of names.
    public static string Comma => IsArabic ? "، " : ", ";
}
