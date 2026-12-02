using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Validation;
using SaftTransform.Core.Xml;

namespace SaftTransform.App.ViewModels;

public sealed record SheetItem(string Tab, string Title, string Description, bool Optional, string ColumnsText, bool IsForm);

public sealed record LegendItem(string Color, string Text);

public sealed partial class TemplatesViewModel : ObservableObject
{
    public TemplatesViewModel()
    {
        Loc.Instance.LanguageChanged += (_, _) => Refresh();
        Refresh();
    }

    [ObservableProperty]
    private ReportType _selectedType = ReportType.Monthly;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _busyText;

    [ObservableProperty]
    private string? _resultPath;

    [ObservableProperty]
    private string? _resultTitle;

    [ObservableProperty]
    private string? _resultMessage;

    [ObservableProperty]
    private bool _hasResult;

    public ObservableCollection<SheetItem> Sheets { get; } = new();

    public ObservableCollection<LegendItem> Legend { get; } = new();

    partial void OnSelectedTypeChanged(ReportType value) => Refresh();

    private void Refresh()
    {
        Sheets.Clear();
        foreach (var s in Catalog.For(SelectedType))
            Sheets.Add(new SheetItem(s.Name, Loc.Pick(s.TitleBg, s.TitleEn), Loc.Pick(s.DescBg, s.DescEn), s.Optional,
                Loc.Format(s.Kind == SheetKind.Form ? "Tpl_FieldsCount" : "Tpl_ColumnsCount", s.Columns.Count), s.Kind == SheetKind.Form));

        Legend.Clear();
        foreach (var n in new[] { Need.Required, Need.Conditional, Need.Auto, Need.Optional })
        {
            var c = TemplateWriter.NeedColor(n).Color;
            Legend.Add(new LegendItem($"#{c.R:X2}{c.G:X2}{c.B:X2}", Loc.Pick(TemplateWriter.NeedBg(n), TemplateWriter.NeedEn(n))));
        }
    }

    private static string Tag(ReportType t) => t.HeaderComment();

    [RelayCommand]
    private async Task CreateTemplateAsync()
    {
        var type = SelectedType;
        var path = Shell.SaveFile(Shell.ExcelFilter, Loc.Format("Tpl_FileTemplate", Tag(type)), Loc.Get("Tpl_SaveTitle"));
        if (path is null) return;
        await RunAsync(Loc.Get("Tpl_BusyTemplate"), () => TemplateWriter.Save(type, ReferenceData.Current, path), path, Loc.Get("Tpl_DoneTemplate"), Loc.Get("Tpl_DoneTemplateText"));
    }

    [RelayCommand]
    private async Task CreateExampleAsync()
    {
        var type = SelectedType;
        var path = Shell.SaveFile(Shell.ExcelFilter, Loc.Format("Tpl_FileExample", Tag(type)), Loc.Get("Tpl_SaveTitle"));
        if (path is null) return;
        await RunAsync(Loc.Get("Tpl_BusyExample"), () => ExcelExporter.Save(DemoData.Create(type), path), path, Loc.Get("Tpl_DoneExample"), Loc.Get("Tpl_DoneExampleText"));
    }

    [RelayCommand]
    private async Task ConvertXmlAsync()
    {
        var xml = Shell.PickFile(Shell.XmlFilter, Loc.Get("Tpl_PickXml"));
        if (xml is null) return;
        var path = Shell.SaveFile(Shell.ExcelFilter, Path.GetFileNameWithoutExtension(xml) + ".xlsx", Loc.Get("Tpl_SaveTitle"), Path.GetDirectoryName(xml));
        if (path is null) return;
        var notes = new IssueList();
        var ok = await RunAsync(Loc.Get("Tpl_BusyConvert"), () => ExcelExporter.Save(SaftXmlReader.Read(xml), path, notes: notes), path,
            Loc.Get("Tpl_DoneConvert"), Loc.Get("Tpl_DoneConvertText"));
        if (ok && notes.Count > 0)
        {
            var lines = notes.Take(6).Select(n => "• " + n.Message(Loc.Instance.IsBulgarian));
            ResultMessage = Loc.Format("Tpl_ConvertNotes", notes.Count) + Environment.NewLine + string.Join(Environment.NewLine, lines);
        }
    }

    [RelayCommand]
    private void OpenResult() => Shell.Open(ResultPath);

    [RelayCommand]
    private void ShowResult() => Shell.ShowInFolder(ResultPath);

    private async Task<bool> RunAsync(string busy, Action work, string path, string title, string message)
    {
        IsBusy = true;
        BusyText = busy;
        HasResult = false;
        try
        {
            await Task.Run(work);
            ResultPath = path;
            ResultTitle = title;
            ResultMessage = message;
            HasResult = true;
            Notifier.Success(title, Path.GetFileName(path));
            return true;
        }
        catch (IOException ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), Loc.Format("Common_FileLocked", ex.Message));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
        return false;
    }
}
