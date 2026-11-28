using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Avalonia.Platform;

namespace BootAssistant.App.Services;

/// <summary>
/// JSON resource localizer supporting live zh-CN / en switching with compiled Avalonia indexer bindings (<c>{Binding L[Key]}</c>).
/// </summary>
public sealed class Localizer : INotifyPropertyChanged
{
    public static Localizer Instance { get; } = new();

    private Dictionary<string, string> _zh = [];
    private Dictionary<string, string> _en = [];
    private string _languageCode = "zh-CN";
    private bool _loaded;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string LanguageCode
    {
        get => _languageCode;
        set
        {
            string normalized = string.Equals(value, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh-CN";
            if (_languageCode == normalized && _loaded)
            {
                return;
            }

            EnsureLoaded();
            _languageCode = normalized;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            LanguageChanged?.Invoke();
        }
    }

    public bool IsEnglish => _languageCode == "en";

    public event Action? LanguageChanged;

    public string this[string key] => Get(key);

    public string Get(string key)
    {
        EnsureLoaded();
        Dictionary<string, string> active = IsEnglish ? _en : _zh;
        if (active.TryGetValue(key, out string? val))
        {
            return val;
        }

        if (_zh.TryGetValue(key, out string? fallback))
        {
            return fallback;
        }

        return key;
    }

    public string Format(string key, params object[] args)
        => string.Format(CultureInfo.CurrentCulture, Get(key), args);

    public string Bi(string zhText, string enText) => IsEnglish ? enText : zhText;

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        _zh = LoadResourceDict("avares://BootAssistant/Resources/Strings.zh-CN.json");
        _en = LoadResourceDict("avares://BootAssistant/Resources/Strings.en.json");
        _loaded = true;
    }

    private static Dictionary<string, string> LoadResourceDict(string uri)
    {
        try
        {
            using Stream stream = AssetLoader.Open(new Uri(uri));
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
        }
        catch
        {
            return [];
        }
    }
}
