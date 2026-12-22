using System;
using System.Collections.Generic;
using System.Linq;

namespace KnxHelden.SHES.App.Services;

public sealed record AppLanguage(string Tag, string NativeName);

public sealed class LanguageService
{
    private const string SettingKey = "ApplicationLanguage";
    private readonly IDictionary<string, object> settings;
    private readonly Action<string> apply;

    public IReadOnlyList<AppLanguage> Supported { get; } =
    [
        new("de-DE", "Deutsch"),
        new("en-US", "English")
    ];

    public AppLanguage Current { get; private set; }

    public LanguageService(IDictionary<string, object> settings, string systemLanguage, Action<string> apply)
    {
        this.settings = settings;
        this.apply = apply;
        settings.TryGetValue(SettingKey, out var saved);
        Current = Find(saved as string) ?? Find(systemLanguage)
            ?? Supported.FirstOrDefault(l => l.Tag.StartsWith(systemLanguage.Split('-')[0] + "-", StringComparison.OrdinalIgnoreCase))
            ?? Supported.First(l => l.Tag == "en-US");
        apply(Current.Tag);
    }

    private AppLanguage? Find(string? tag) =>
        Supported.FirstOrDefault(l => string.Equals(l.Tag, tag, StringComparison.OrdinalIgnoreCase));

    public void Select(AppLanguage language)
    {
        if (language == Current) return;
        settings[SettingKey] = language.Tag;
        Current = language;
        apply(language.Tag);
    }
}
