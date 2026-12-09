using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.App.ViewModels.SoftwareA;

/// <summary>A cell of the one report row a finding is about, shown down the page: the column's title and the value.</summary>
public sealed record EvidenceField(string Title, string Value, bool Highlight, bool Empty);

/// <summary>
/// The review of the monthly file's findings, one at a time: what the finding says, the report rows behind it, the place
/// where it is fixed and the decision on it. Opened by a double click on a finding that has no form to fill in, and by
/// the kinds decided per document. Previous and next go through the list as it is filtered. Decisions are stored at once;
/// the month is built again when the review closes (<see cref="Changed"/>).
/// </summary>
public sealed partial class FindingReviewModel : ObservableObject
{
    private readonly IReadOnlyList<IssueRow> _rows;
    private readonly MonthBuildResult _build;
    private readonly ClientRecord _client;
    private readonly EvidenceCache _cache = new();
    private Dictionary<string, Resolution> _decisions = new(StringComparer.Ordinal);
    private int _loads;

    public FindingReviewModel(IReadOnlyList<IssueRow> rows, int index, MonthBuildResult build, ClientRecord client)
    {
        _rows = rows;
        _build = build;
        _client = client;
        LoadDecisions();
        _index = Math.Clamp(index, 0, Math.Max(0, rows.Count - 1));
        Show();
    }

    public IReadOnlyList<CodeName> VatCodes => Picklists.VatCodes;

    /// <summary>A decision was stored or removed: the month is built again after the review.</summary>
    public bool Changed { get; private set; }

    /// <summary>The form to open after the review (the user chose "Open the form").</summary>
    public FixTarget? OpenForm { get; private set; }

    /// <summary>The review asks to be closed (to open a form).</summary>
    public event EventHandler? CloseRequested;

    /// <summary>The report rows changed: a table of several rows is laid out again by the view.</summary>
    public event EventHandler? EvidenceShown;

    [ObservableProperty] private int _index;
    [ObservableProperty] private IssueRow? _current;
    [ObservableProperty] private string _position = "";
    [ObservableProperty] private string _heading = "";
    [ObservableProperty] private string? _where;
    [ObservableProperty] private string _message = "";

    // ------------------------------------------------------------------ the report rows

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasEvidence;
    [ObservableProperty] private bool _isSingleRow;
    [ObservableProperty] private bool _isTable;
    [ObservableProperty] private string? _evidenceTitle;
    [ObservableProperty] private string? _evidenceNote;
    [ObservableProperty] private string? _reportPath;

    /// <summary>The report rows for the table (several rows).</summary>
    [ObservableProperty] private Evidence? _evidence;

    /// <summary>The one row, down the page.</summary>
    public ObservableCollection<EvidenceField> Fields { get; } = new();

    // ------------------------------------------------------------------ what to do

    [ObservableProperty] private string _guide = "";
    [ObservableProperty] private bool _hasForm;
    [ObservableProperty] private string? _formText;
    [ObservableProperty] private bool _canDecide;
    [ObservableProperty] private bool _hasDecision;
    [ObservableProperty] private bool _needsValue;
    [ObservableProperty] private string? _decisionText;
    [ObservableProperty] private string _decisionValue = "";
    [ObservableProperty] private string _decisionNote = "";

    private FixTarget? _target;

    public bool CanPrevious => Index > 0;

    public bool CanNext => Index < _rows.Count - 1;

    partial void OnIndexChanged(int value)
    {
        OnPropertyChanged(nameof(CanPrevious));
        OnPropertyChanged(nameof(CanNext));
        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        Show();
    }

    [RelayCommand(CanExecute = nameof(CanPrevious))]
    private void Previous() => Index--;

    [RelayCommand(CanExecute = nameof(CanNext))]
    private void Next() => Index++;

    /// <summary>Shows the finding at <see cref="Index"/> and starts reading its report rows.</summary>
    private void Show()
    {
        if (_rows.Count == 0) return;
        var row = _rows[Index];
        Current = row;
        var issue = row.Issue;
        Position = Loc.Format("Rev_Position", Index + 1, _rows.Count);
        Heading = $"{issue.Code} · {row.SeverityText}";
        Where = string.Join(" · ", new[] { issue.Location, issue.Value }.Where(s => !string.IsNullOrWhiteSpace(s)));
        Message = row.Message;

        _target = FixTargets.Of(issue, _build);
        HasForm = _target.Place is FixPlace.PartyAddress or FixPlace.Party or FixPlace.Account or FixPlace.Product or FixPlace.InvoiceLine or FixPlace.Client;
        FormText = HasForm ? Loc.Format("Rev_FixedIn", Loc.Get("Rev_Place_" + _target.Place)) : null;
        ShowDecision();
        _ = LoadEvidenceAsync(issue);
    }

    /// <summary>Reads the report rows off the window's thread; a finding left in the meantime drops its result.</summary>
    private async Task LoadEvidenceAsync(Issue issue)
    {
        var load = ++_loads;
        var file = FindingEvidence.FileOf(issue, _build.Sources);
        ReportPath = file?.Path;
        Fields.Clear();
        Evidence = null;
        IsSingleRow = IsTable = false;
        EvidenceNote = null;
        HasEvidence = file is not null;
        EvidenceTitle = file?.FileName;
        UpdateGuide();
        if (file is null)
        {
            IsLoading = false;
            EvidenceShown?.Invoke(this, EventArgs.Empty);
            return;
        }
        IsLoading = true;
        var bulgarian = Loc.Instance.IsBulgarian;
        Evidence? e;
        try
        {
            e = await Task.Run(() => FindingEvidence.For(issue, _build.Sources, bulgarian, _cache));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            e = new Evidence { File = file, Error = ex.Message };
        }
        if (load != _loads) return;
        IsLoading = false;
        ShowEvidence(e);
    }

    /// <summary>Shows rows read: one row down the page, several in a table; the notes on a changed or unreadable file.</summary>
    internal void ShowEvidence(Evidence? e)
    {
        Evidence = e;
        var notes = new List<string>();
        if (e?.Error is { } error) notes.Add(Loc.Format("Rev_CannotRead", error));
        if (e?.Changed == true) notes.Add(Loc.Get("Rev_Changed"));
        if (e?.More > 0) notes.Add(Loc.Format("Rev_More", e.More));
        EvidenceNote = notes.Count == 0 ? null : string.Join(" ", notes);
        if (e is not null && e.Error is null && e.Rows.Count > 0)
        {
            var name = e.File.FileName;
            EvidenceTitle = e.Top ? Loc.Format("Rev_FileTop", name)
                : e.Rows.Count == 1 ? Loc.Format("Rev_FileRow", name, e.Rows[0].Row)
                : Loc.Format("Rev_FileRows", name, e.Rows.Count);
            IsSingleRow = e.Rows.Count == 1 && !e.Top;
            IsTable = !IsSingleRow;
            if (IsSingleRow)
                for (var i = 0; i < e.Columns.Count; i++)
                {
                    var c = e.Columns[i];
                    var value = e.Rows[0].Cells[i];
                    Fields.Add(new EvidenceField(c.Display, value ?? Loc.Get("Rev_Empty"), c.Highlight, value is null));
                }
        }
        EvidenceShown?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateGuide() => Guide = GuideText(HasEvidence);

    /// <summary>What to do about the finding, in a sentence.</summary>
    private string GuideText(bool fromReport)
    {
        var issue = Current!.Issue;
        if (NeedsValue) return Loc.Get("Rev_GuideTax");
        if (HasDecision) return Loc.Get("Rev_GuideDecided");
        if (issue.Code == "SA-KIND") return Loc.Get("Rev_GuideKind");
        if (HasForm) return Loc.Get("Rev_GuideForm");
        if (CanDecide) return Loc.Get(fromReport ? "Rev_GuideReport" : "Rev_GuideDecide");
        if (issue.Severity == Severity.Info) return Loc.Get("Rev_GuideInfo");
        return Loc.Get(fromReport ? "Rev_GuideReportOnly" : "Rev_GuideNone");
    }

    [RelayCommand]
    private void OpenReport() => Shell.Open(ReportPath is { } p && File.Exists(p) ? p : null);

    [RelayCommand]
    private void OpenFormPlace()
    {
        if (!HasForm || _target is null) return;
        OpenForm = _target;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ decisions

    private void LoadDecisions()
    {
        _decisions = ClientState.Current.TryOpen(out _)
            ? ClientState.Current.Db.Resolutions(_client.Id).ToDictionary(r => r.IssueKey, StringComparer.Ordinal)
            : new Dictionary<string, Resolution>(StringComparer.Ordinal);
    }

    private void ShowDecision()
    {
        var issue = Current?.Issue;
        var key = issue?.Key;
        var decision = key is null ? null : _decisions.GetValueOrDefault(key);
        HasDecision = decision is not null;
        CanDecide = key is not null && (issue!.Severity != Severity.Info || HasDecision);
        NeedsValue = key?.StartsWith("SA-B-TAX|", StringComparison.Ordinal) == true;
        DecisionText = decision is null ? null
            : decision.Action == Resolutions.Value ? Loc.Format("SaMonth_DecisionValue", decision.Value, decision.CreatedUtc.ToLocalTime())
            : Loc.Format("SaMonth_DecisionIgnore", decision.CreatedUtc.ToLocalTime());
        DecisionValue = decision?.Value ?? "";
        DecisionNote = decision?.Note ?? "";
    }

    private bool Decide(string action)
    {
        var key = Current?.Issue.Key;
        if (key is null) return false;
        if (action == Resolutions.Value && DecisionValue.Trim().Length == 0)
        {
            Notifier.Warning(Loc.Get("SaMonth_NeedValue"), Loc.Get("SaMonth_NeedValueText"));
            return false;
        }
        ClientState.Current.Db.SaveResolution(_client.Id, new Resolution
        {
            IssueKey = key,
            Action = action,
            Value = action == Resolutions.Value ? DecisionValue.Trim() : "",
            Note = DecisionNote.Trim(),
        });
        ClientState.Current.NotifyDataChanged();
        Changed = true;
        LoadDecisions();
        ShowDecision();
        UpdateGuide();
        return true;
    }

    [RelayCommand]
    private void Acknowledge() => Decide(Resolutions.Ignore);

    /// <summary>Acknowledges the finding and goes on to the next one (the review stays open).</summary>
    [RelayCommand]
    private void AcknowledgeNext()
    {
        if (Decide(Resolutions.Ignore) && CanNext) Index++;
    }

    [RelayCommand]
    private void UseValue()
    {
        if (Decide(Resolutions.Value) && CanNext) Index++;
    }

    [RelayCommand]
    private void RemoveDecision()
    {
        if (Current?.Issue.Key is not { } key) return;
        ClientState.Current.Db.DeleteResolution(_client.Id, key);
        ClientState.Current.NotifyDataChanged();
        Changed = true;
        LoadDecisions();
        ShowDecision();
        UpdateGuide();
    }
}
