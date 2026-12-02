using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace SaftTransform.App.Infrastructure;

/// <summary>
/// UI language (Bulgarian or English). XAML binds through <see cref="TrExtension"/>; switching the language
/// raises the indexer change so every bound text updates at once.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    private Loc() { }

    public bool IsBulgarian { get; private set; } = true;

    public string Code => IsBulgarian ? "bg" : "en";

    public string this[string key] => Strings.Get(key, IsBulgarian);

    public static string Get(string key) => Instance[key];

    public static string Format(string key, params object?[] args) => string.Format(CultureInfo.CurrentCulture, Instance[key], args);

    /// <summary>The Bulgarian or English variant of a pair of texts.</summary>
    public static string Pick(string? bg, string? en) => (Instance.IsBulgarian ? bg : en) ?? bg ?? en ?? "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? LanguageChanged;

    public void SetLanguage(string? code)
    {
        var bg = !string.Equals(code, "en", StringComparison.OrdinalIgnoreCase);
        if (bg == IsBulgarian) return;
        IsBulgarian = bg;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Binding.IndexerName));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsBulgarian)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Code)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary><c>{l:Tr Key}</c> — a one-way binding to the translated text, updated when the language changes.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension() { }

    public TrExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
