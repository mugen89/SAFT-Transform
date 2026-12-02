using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.Views;

namespace SaftTransform.App.ViewModels;

public sealed partial class HomeViewModel : ObservableObject
{
    public HomeViewModel()
    {
        AppState.Current.ResultChanged += (_, _) => Refresh();
        Loc.Instance.LanguageChanged += (_, _) => Refresh();
        Refresh();
    }

    [ObservableProperty]
    private bool _hasSession;

    [ObservableProperty]
    private string? _fileName;

    [ObservableProperty]
    private string? _details;

    [ObservableProperty]
    private string? _checkedText;

    [ObservableProperty]
    private int _errors;

    [ObservableProperty]
    private int _warnings;

    [ObservableProperty]
    private bool _ready;

    private void Refresh()
    {
        var s = AppState.Current;
        HasSession = s.Result is not null && s.SourcePath is not null;
        if (!HasSession) return;
        FileName = Path.GetFileName(s.SourcePath);
        Details = ReportText.Summary(s.Result!.File);
        CheckedText = Loc.Format("Home_CheckedAt", s.CheckedAt?.ToString("dd.MM.yyyy HH:mm"));
        Errors = s.Result.Issues.ErrorCount;
        Warnings = s.Result.Issues.WarningCount;
        Ready = s.Result.Success;
    }

    [RelayCommand]
    private static void Go(string page) => Navigator.Go(page switch
    {
        "templates" => typeof(TemplatesPage),
        "validate" => typeof(ValidatePage),
        "build" => typeof(BuildSignPage),
        "guide" => typeof(GuidePage),
        "reference" => typeof(ReferencePage),
        _ => typeof(HomePage),
    });
}
