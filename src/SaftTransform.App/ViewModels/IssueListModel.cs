using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Validation;

namespace SaftTransform.App.ViewModels;

/// <summary>A filterable list of findings (search text, error / warning / info chips) with the selected row.</summary>
public sealed partial class IssueListModel : ObservableObject
{
    private List<IssueRow> _rows = new();

    public IssueListModel()
    {
        Loc.Instance.LanguageChanged += (_, _) =>
        {
            foreach (var r in _rows) r.Relocalize();
        };
        Themes.Changed += (_, _) => View.Refresh();
    }

    [ObservableProperty]
    private ICollectionView _view = new ListCollectionView(new List<IssueRow>());

    [ObservableProperty]
    private IssueRow? _selected;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private bool _showErrors = true;

    [ObservableProperty]
    private bool _showWarnings = true;

    [ObservableProperty]
    private bool _showInfo;

    [ObservableProperty]
    private int _errorCount;

    [ObservableProperty]
    private int _warningCount;

    [ObservableProperty]
    private int _infoCount;

    [ObservableProperty]
    private int _visibleCount;

    /// <summary>Only the findings of this group (<see cref="IssueGroups"/>); null = all.</summary>
    [ObservableProperty]
    private string? _groupFilter;

    /// <summary>What a double click does, next to the filters (on the pages where it opens a finding); null = nothing shown.</summary>
    [ObservableProperty]
    private string? _hint;

    /// <summary>The rows the filters show, in their order.</summary>
    public IReadOnlyList<IssueRow> VisibleRows => View.OfType<IssueRow>().ToList();

    /// <summary>A double click or Enter on a finding: the page opens the place where it is fixed.</summary>
    public event EventHandler<IssueRow>? Activated;

    public IReadOnlyList<Issue> Issues => _rows.Select(r => r.Issue).ToList();

    /// <summary>Opens a finding (false when the page does not open findings).</summary>
    public bool Activate(IssueRow row)
    {
        if (Activated is null) return false;
        Selected = row;
        Activated(this, row);
        return true;
    }

    partial void OnSearchTextChanged(string value) => Refresh();

    partial void OnShowErrorsChanged(bool value) => Refresh();

    partial void OnShowWarningsChanged(bool value) => Refresh();

    partial void OnShowInfoChanged(bool value) => Refresh();

    partial void OnGroupFilterChanged(string? value) => Refresh();

    /// <summary>Shows a new list (errors first, then warnings, then information; the original order within each).</summary>
    public void Set(IEnumerable<Issue> issues)
    {
        var selectedKey = Selected?.Issue.Key;
        _rows = issues.Select((issue, i) => (issue, i)).OrderBy(x => x.issue.Severity).ThenBy(x => x.i).Select(x => new IssueRow(x.issue)).ToList();
        View = new ListCollectionView(_rows) { Filter = Filter };
        ErrorCount = _rows.Count(r => r.Severity == Severity.Error);
        WarningCount = _rows.Count(r => r.Severity == Severity.Warning);
        InfoCount = _rows.Count(r => r.Severity == Severity.Info);
        Refresh();
        Selected = selectedKey is null ? null : _rows.FirstOrDefault(r => r.Issue.Key == selectedKey);
    }

    public void Clear() => Set(Array.Empty<Issue>());

    private bool Filter(object o)
    {
        var r = (IssueRow)o;
        var shown = r.Severity switch
        {
            Severity.Error => ShowErrors,
            Severity.Warning => ShowWarnings,
            _ => ShowInfo,
        };
        if (!shown) return false;
        if (GroupFilter is not null && IssueGroups.Of(r.Issue) != GroupFilter) return false;
        var q = SearchText?.Trim();
        if (string.IsNullOrEmpty(q)) return true;
        return Has(r.Code, q) || Has(r.Location, q) || Has(r.Issue.MessageBg, q) || Has(r.Issue.MessageEn, q) || Has(r.Value, q);
    }

    private static bool Has(string? text, string q) => text?.Contains(q, StringComparison.OrdinalIgnoreCase) == true;

    private void Refresh()
    {
        View.Refresh();
        VisibleCount = View is ListCollectionView l ? l.Count : 0;
    }
}
