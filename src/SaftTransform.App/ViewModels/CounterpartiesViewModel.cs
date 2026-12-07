using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels.SoftwareA;
using SaftTransform.App.Views;
using SaftTransform.App.Views.SoftwareA;
using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Lookup;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Updates;

namespace SaftTransform.App.ViewModels;

/// <summary>A party of the current client without a country or city (or with test values), and what could fill it.</summary>
public sealed class FillRow
{
    public FillRow(PartyRecord p, RegistryMatch? suggestion, CountryHint? hint)
    {
        P = p;
        Suggestion = suggestion;
        Hint = hint;
    }

    public PartyRecord P { get; }

    /// <summary>A register entry with the same name and an address (a suggestion: matches by number are filled in already).</summary>
    public RegistryMatch? Suggestion { get; }

    public CountryHint? Hint { get; }

    public string SuggestionText => Suggestion is { } m ? Loc.Format("Reg_SuggestionText", m.Entry.City, m.Entry.Country) : "";

    public string HintText => Hint is { } h ? $"{h.Country} — {Loc.Pick(h.ReasonBg, h.ReasonEn)}" : "";

    public string TestText => TestValues.Has(P) ? Loc.Get("Reg_ColTest") : "";
}

/// <summary>An entry of the counterparty register in the grid.</summary>
public sealed class EntryRow
{
    public EntryRow(RegistryEntry e) => E = e;

    public RegistryEntry E { get; }

    public string SourceText => E.Source switch
    {
        RegistrySources.Client => Loc.Get("Reg_SourceClient"),
        RegistrySources.User => Loc.Get("Reg_SourceUser"),
        RegistrySources.Vies => Loc.Get("Reg_SourceVies"),
        _ => "",
    };

    public string CheckedText => E.CheckedUtc == default ? "" : E.CheckedUtc.ToLocalTime().ToString("dd.MM.yyyy");

    public int Clients => E.ClientCount;
}

/// <summary>
/// The counterparty register, shared by all clients: the current client's parties without a country or city (with the
/// register's suggestions, country hints, filling many rows at once and the VIES look-up), and the register itself.
/// The red test buttons (test versions only) fill parties with test values for a trial run.
/// </summary>
public sealed partial class CounterpartiesViewModel : ObservableObject
{
    private static readonly JsonSerializerOptions Json = new();
    private readonly Dictionary<long, string> _partySnapshot = new();
    private readonly Dictionary<long, string> _entrySnapshot = new();
    private HashSet<long> _monthParties = new();
    private bool _loading;
    private bool _saving;

    public CounterpartiesViewModel()
    {
        ClientState.Current.EnsureLoaded(out _);
        FillView = new ListCollectionView(ToFill) { Filter = FillFilter };
        EntriesView = new ListCollectionView(Entries) { Filter = EntryFilter };
        ClientState.Current.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ClientState.Client)) return;
            if (HasChanges) Notifier.Warning(Loc.Get("SaMap_Discarded"), Loc.Get("SaMap_DiscardedText"));
            Load();
        };
        ClientState.Current.DataChanged += (_, _) =>
        {
            if (!_saving && !_loading) Load();
        };
        SaState.Current.BuildChanged += (_, _) => UpdateMonth();
        // A language switch keeps unsaved edits: the rows' texts are re-read by refreshing the grids.
        Loc.Instance.LanguageChanged += (_, _) =>
        {
            if (!HasChanges)
            {
                Load();
                return;
            }
            Refresh(FillView);
            Refresh(EntriesView);
        };
        Load();
    }

    public IReadOnlyList<CodeName> Countries => Picklists.Countries;

    public ObservableCollection<FillRow> ToFill { get; } = new();
    public ObservableCollection<EntryRow> Entries { get; } = new();

    public ICollectionView FillView { get; }
    public ICollectionView EntriesView { get; }

    /// <summary>The red test buttons are offered in test versions (pre-releases) only.</summary>
    public bool ShowTestTools { get; } = SemVersion.Current.IsPrerelease;

    [ObservableProperty] private bool _hasClient;
    [ObservableProperty] private string? _clientText;
    [ObservableProperty] private string? _dbError;
    [ObservableProperty] private bool _hasChanges;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _busyText;

    [ObservableProperty] private string _fillSearch = "";
    [ObservableProperty] private bool _onlyThisMonth;
    [ObservableProperty] private bool _hasMonth;
    [ObservableProperty] private string? _fillSummary;
    [ObservableProperty] private string? _autoFilledText;
    [ObservableProperty] private string _bulkCountry = "";
    [ObservableProperty] private string _bulkCity = "";
    [ObservableProperty] private string _testCountry = "BG";
    [ObservableProperty] private string _testCity = TestValues.DefaultCity;

    [ObservableProperty] private string _registrySearch = "";
    [ObservableProperty] private bool _registryIncomplete;
    [ObservableProperty] private string? _registrySummary;
    [ObservableProperty] private EntryRow? _selectedEntry;
    [ObservableProperty] private string? _usageText;

    partial void OnFillSearchChanged(string value) => Refresh(FillView);
    partial void OnOnlyThisMonthChanged(bool value) => Refresh(FillView);
    partial void OnRegistrySearchChanged(string value) => Refresh(EntriesView);
    partial void OnRegistryIncompleteChanged(bool value) => Refresh(EntriesView);
    partial void OnSelectedEntryChanged(EntryRow? value) => UpdateUsage();

    /// <summary>Called by the page when a cell was edited.</summary>
    public void MarkChanged() => HasChanges = true;

    /// <summary>
    /// The list to fill in, made to show a party of the monthly file: the first of the parties (several share a name), or
    /// null when none of them is in the list (they have an address). The search shows all of them when there are several.
    /// </summary>
    public FillRow? Reveal(IReadOnlyCollection<long> ids, string? name)
    {
        SelectedTab = 0;
        if (HasMonth && !OnlyThisMonth) OnlyThisMonth = true;
        var rows = ToFill.Where(r => ids.Contains(r.P.Id)).ToList();
        if (rows.Count == 0) return null;
        FillSearch = rows.Count > 1 && !string.IsNullOrWhiteSpace(name) ? name.Trim() : "";
        if (!FillView.Contains(rows[0]))
        {
            OnlyThisMonth = false;
            FillSearch = "";
        }
        return rows[0];
    }

    /// <summary>The list to fill in, for the month's parties without an address.</summary>
    public FillRow? RevealAll()
    {
        SelectedTab = 0;
        FillSearch = "";
        OnlyThisMonth = HasMonth;
        return FillView.Cast<FillRow>().FirstOrDefault();
    }

    private bool FillFilter(object o)
    {
        var r = (FillRow)o;
        if (OnlyThisMonth && HasMonth && !_monthParties.Contains(r.P.Id)) return false;
        return Matches(FillSearch, r.P.Name, r.P.Registration, r.P.Vat, r.P.City);
    }

    private bool EntryFilter(object o)
    {
        var r = (EntryRow)o;
        if (RegistryIncomplete && r.E.HasAddress) return false;
        return Matches(RegistrySearch, r.E.Name, r.E.Registration, r.E.Vat, r.E.City);
    }

    private static bool Matches(string query, params string[] values)
    {
        var q = query.Trim();
        return q.Length == 0 || values.Any(v => v.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    private static string Snap<T>(T value) => JsonSerializer.Serialize(value, Json);

    /// <summary>Refreshes a grid's view (an edit still open in the grid is committed first).</summary>
    private void Refresh(ICollectionView view)
    {
        if (view is IEditableCollectionView edit)
        {
            if (edit.IsAddingNew) edit.CommitNew();
            if (edit.IsEditingItem) edit.CommitEdit();
        }
        view.Refresh();
        UpdateSummaries();
    }

    /// <summary>Reads the client's parties and the register again (unsaved edits are dropped).</summary>
    public void Load()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            ToFill.Clear();
            Entries.Clear();
            _partySnapshot.Clear();
            _entrySnapshot.Clear();
            HasChanges = false;
            DbError = null;
            AutoFilledText = null;
            UsageText = null;
            var client = ClientState.Current.Client;
            HasClient = client is not null;
            ClientText = client?.ToString();
            if (!ClientState.Current.TryOpen(out var error))
            {
                DbError = error;
                return;
            }
            var db = ClientState.Current.Db;
            if (client is not null)
            {
                // What the register knows by EIK, VAT or registration number goes in first, as at import and build.
                var filled = db.FillFromRegistry(client.Id);
                if (filled.Filled.Count > 0)
                {
                    AutoFilledText = Loc.Format("Reg_AutoFilled", filled.Filled.Count);
                    ClientState.Current.NotifyDataChanged();
                }
                var matches = db.RegistryMatches(client.Id, allowWeak: true);
                foreach (var p in db.Parties(client.Id).Where(p => !p.HasAddress || TestValues.Has(p)).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var suggestion = matches.TryGetValue(p.Id, out var m) && m.Strength == MatchStrength.Weak && m.Entry.HasAddress ? m : null;
                    var hint = p.Country.Trim().Length == 0 || TestValues.IsTestCountry(p) ? CountryHints.Suggest(p.Name, p.Registration, p.Vat) : null;
                    ToFill.Add(new FillRow(p, suggestion, hint));
                    _partySnapshot[p.Id] = Snap(p);
                }
            }
            foreach (var e in db.RegistryEntries())
            {
                Entries.Add(new EntryRow(e));
                _entrySnapshot[e.Id] = Snap(e);
            }
            UpdateMonth();
            Refresh(EntriesView);
            HasChanges = false;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            DbError = ex.Message;
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>The parties the monthly file built last lacks an address for (or has test values for).</summary>
    private void UpdateMonth()
    {
        var b = SaState.Current.Build;
        var client = ClientState.Current.Client;
        HasMonth = b is not null && client is not null && SaState.Current.ClientId == client.Id;
        _monthParties = HasMonth ? b!.Assembled.MissingAddress.Concat(b.Assembled.TestAddress).Select(p => p.Id).ToHashSet() : new HashSet<long>();
        if (!HasMonth) OnlyThisMonth = false;
        Refresh(FillView);
    }

    private void UpdateSummaries()
    {
        var shown = FillView.Cast<FillRow>().ToList();
        FillSummary = Loc.Format("Reg_FillSummary", shown.Count, shown.Count(r => r.Suggestion is not null), shown.Count(r => r.Hint is not null));
        RegistrySummary = Loc.Format("Reg_RegisterSummary", Entries.Count, Entries.Count(e => !e.E.HasAddress), Entries.Count(e => e.E.Verified));
    }

    private void UpdateUsage()
    {
        if (SelectedEntry is not { } row || row.E.Id == 0 || !ClientState.Current.TryOpen(out _))
        {
            UsageText = null;
            return;
        }
        var uses = ClientState.Current.Db.PartiesOfEntry(row.E.Id);
        UsageText = uses.Count == 0 ? Loc.Get("Reg_UsedByNone") : Loc.Format("Reg_UsedBy", string.Join("; ", uses.Select(u => u.ClientName).Distinct()));
    }

    /// <summary>After a change written to the database: the other pages reload, then this one.</summary>
    private void Changed()
    {
        _saving = true;
        try
        {
            ClientState.Current.NotifyDataChanged();
        }
        finally
        {
            _saving = false;
        }
        Load();
    }

    private bool Guard()
    {
        if (!HasChanges) return true;
        Notifier.Warning(Loc.Get("SaMap_SaveFirst"), Loc.Get("SaMap_SaveFirstText"));
        return false;
    }

    private static List<T> Selected<T>(IList? selected) => selected?.OfType<T>().ToList() ?? new List<T>();

    /// <summary>The selected rows, else every row shown.</summary>
    private List<FillRow> SelectedOrShown(IList? selected)
    {
        var rows = Selected<FillRow>(selected);
        return rows.Count > 0 ? rows : FillView.Cast<FillRow>().ToList();
    }

    private static bool Empty(string value, bool test) => value.Trim().Length == 0 || test;

    // ------------------------------------------------------------------ saving

    [RelayCommand]
    private void Undo() => Load();

    [RelayCommand]
    private async Task SaveAsync()
    {
        var client = ClientState.Current.Client;
        var db = ClientState.Current.Db;
        var taken = new List<string>();
        int parties = 0, entries = 0, updated = 0;
        try
        {
            _saving = true;
            if (client is not null)
            {
                var changed = ToFill.Select(r => r.P).Where(p => _partySnapshot.TryGetValue(p.Id, out var old) && old != Snap(p)).ToList();
                foreach (var p in changed) p.Country = p.Country.Trim().ToUpperInvariant();
                db.SaveParties(client.Id, changed);
                parties = changed.Count;
            }
            foreach (var row in Entries)
            {
                var e = row.E;
                if (!_entrySnapshot.TryGetValue(e.Id, out var old) || old == Snap(e)) continue;
                var before = JsonSerializer.Deserialize<RegistryEntry>(old, Json)!;
                if (!SameAddress(before, e)) e.Source = RegistrySources.User;
                var r = db.SaveRegistryEntry(e);
                entries++;
                updated += r.PartiesUpdated;
                if (r.TakenKeys.Count > 0) taken.Add($"{e.Name}: {string.Join(", ", r.TakenKeys)}");
            }
            ClientState.Current.NotifyDataChanged();
            Notifier.Success(Loc.Get("Reg_Saved"), Loc.Format("Reg_SavedText", parties, entries, updated));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex.Message);
        }
        finally
        {
            _saving = false;
        }
        Load();
        if (taken.Count > 0) await SaMappingsViewModel.ShowReportAsync(Loc.Get("Reg_TakenKeys"), Loc.Format("Reg_TakenKeysText", string.Join(Environment.NewLine, taken)));
    }

    private static bool SameAddress(RegistryEntry a, RegistryEntry b)
    {
        static bool Same(string x, string y) => string.Equals(x.Trim(), y.Trim(), StringComparison.OrdinalIgnoreCase);
        return Same(a.Country, b.Country) && Same(a.City, b.City) && Same(a.Street, b.Street) && Same(a.PostalCode, b.PostalCode);
    }

    // ------------------------------------------------------------------ to fill in

    [RelayCommand]
    private void AcceptSuggestions(IList? selected)
    {
        var client = ClientState.Current.Client;
        if (client is null || !Guard()) return;
        var rows = SelectedOrShown(selected).Where(r => r.Suggestion is not null).ToList();
        if (rows.Count == 0)
        {
            Notifier.Info(Loc.Get("Reg_NoSuggestions"), Loc.Get("Reg_NoSuggestionsText"));
            return;
        }
        var count = ClientState.Current.Db.AcceptRegistry(client.Id, rows.Select(r => (r.P.Id, r.Suggestion!.Entry.Id)));
        Changed();
        Notifier.Success(Loc.Get("Reg_Accepted"), Loc.Format("Reg_AcceptedText", count));
    }

    [RelayCommand]
    private void ApplyHints(IList? selected)
    {
        var count = 0;
        foreach (var r in SelectedOrShown(selected).Where(r => r.Hint is not null && Empty(r.P.Country, TestValues.IsTestCountry(r.P))))
        {
            r.P.Country = r.Hint!.Country;
            count++;
        }
        if (count == 0) return;
        HasChanges = true;
        Refresh(FillView);
        Notifier.Info(Loc.Get("Reg_HintsApplied"), Loc.Format("Reg_HintsAppliedText", count));
    }

    [RelayCommand]
    private void FillSelected(IList? selected)
    {
        var rows = Selected<FillRow>(selected);
        if (rows.Count == 0)
        {
            Notifier.Info(Loc.Get("Reg_SelectRows"), Loc.Get("Reg_SelectRowsText"));
            return;
        }
        var country = BulkCountry.Trim().ToUpperInvariant();
        var city = BulkCity.Trim();
        if (country.Length == 0 && city.Length == 0) return;
        var count = 0;
        foreach (var r in rows)
        {
            var changed = false;
            if (country.Length > 0 && Empty(r.P.Country, TestValues.IsTestCountry(r.P)))
            {
                r.P.Country = country;
                changed = true;
            }
            if (city.Length > 0 && Empty(r.P.City, TestValues.IsTestCity(r.P)))
            {
                r.P.City = city;
                changed = true;
            }
            if (changed) count++;
        }
        if (count == 0) return;
        HasChanges = true;
        Refresh(FillView);
        Notifier.Info(Loc.Get("Reg_Filled"), Loc.Format("Reg_FilledText", count));
    }

    // ------------------------------------------------------------------ test values (red buttons, test versions only)

    [RelayCommand]
    private void TestFill(IList? selected)
    {
        var client = ClientState.Current.Client;
        if (client is null || !Guard()) return;
        var rows = Selected<FillRow>(selected);
        if (rows.Count == 0)
        {
            Notifier.Info(Loc.Get("Reg_SelectRows"), Loc.Get("Reg_SelectRowsText"));
            return;
        }
        var count = ClientState.Current.Db.FillTestValues(client.Id, rows.Select(r => r.P.Id), TestCountry, TestCity);
        Changed();
        Notifier.Warning(Loc.Get("Reg_TestFilled"), Loc.Format("Reg_TestFilledText", count));
    }

    [RelayCommand]
    private void TestClear()
    {
        var client = ClientState.Current.Client;
        if (client is null || !Guard()) return;
        var count = ClientState.Current.Db.ClearTestValues(client.Id);
        Changed();
        Notifier.Info(Loc.Get("Reg_TestCleared"), Loc.Format("Reg_TestClearedText", count));
    }

    // ------------------------------------------------------------------ VIES

    [RelayCommand]
    private async Task LookupViesAsync(IList? selected)
    {
        if (IsBusy || !Guard()) return;
        var db = ClientState.Current.Db;
        var index = db.Registry();
        var ids = SelectedTab == 0
            ? Selected<FillRow>(selected).Select(r => index.Match(r.P, allowWeak: false)?.Entry.Id).OfType<long>().ToList()
            : Selected<EntryRow>(selected).Select(r => r.E.Id).ToList();
        var now = DateTime.UtcNow;
        var targets = ids.Distinct().Select(index.Entry).OfType<RegistryEntry>()
            .Where(e => ViesClient.Split(e.Vat) is not null && !PartyIdentity.Of(e).IsPerson && !ViesLookup.CheckedRecently(e, now))
            .ToList();
        if (targets.Count == 0)
        {
            Notifier.Info(Loc.Get("Reg_ViesNone"), Loc.Get("Reg_ViesNoneText"));
            return;
        }
        if (!await SaMappingsViewModel.ConfirmAsync(Loc.Get("Reg_ViesTitle"), Loc.Format("Reg_ViesConfirm", targets.Count), Loc.Get("Reg_ViesSend"))) return;

        IsBusy = true;
        var report = new StringBuilder();
        var updated = 0;
        try
        {
            using var vies = new ViesClient();
            for (var i = 0; i < targets.Count; i++)
            {
                var e = targets[i];
                BusyText = Loc.Format("Reg_ViesBusy", i + 1, targets.Count);
                var (country, number) = ViesClient.Split(e.Vat)!.Value;
                var r = await vies.CheckAsync(country, number);
                if (r.Error?.Contains("MAX_CONCURRENT", StringComparison.Ordinal) == true)
                {
                    await Task.Delay(2000);
                    r = await vies.CheckAsync(country, number);
                }
                var outcome = ViesLookup.Apply(e, r);
                if (outcome != ViesOutcome.Failed) updated += db.SaveRegistryEntry(e).PartiesUpdated;
                report.AppendLine($"{e.Name} ({e.Vat}): {Describe(outcome, r, e)}");
                if (i < targets.Count - 1) await Task.Delay(400);
            }
        }
        catch (Exception ex)
        {
            App.Log(ex);
            report.AppendLine(ex.Message);
        }
        finally
        {
            IsBusy = false;
            BusyText = null;
        }
        if (updated > 0) report.AppendLine().AppendLine(Loc.Format("Reg_ViesUpdated", updated));
        Changed();
        await SaMappingsViewModel.ShowReportAsync(Loc.Get("Reg_ViesReport"), report.ToString());
    }

    private static string Describe(ViesOutcome outcome, ViesResult r, RegistryEntry e) => outcome switch
    {
        ViesOutcome.Filled => Loc.Format("Reg_ViesFilled", string.Join(", ", new[] { e.City, e.PostalCode, e.Street }.Where(s => s.Length > 0))),
        ViesOutcome.Same => Loc.Get("Reg_ViesSame"),
        ViesOutcome.Differs => Loc.Format("Reg_ViesDiffers", r.Parsed?.City is { Length: > 0 } city ? city : r.Country),
        ViesOutcome.NoAddress => Loc.Get("Reg_ViesNoAddress"),
        ViesOutcome.Invalid => Loc.Get("Reg_ViesInvalid"),
        _ => Loc.Format("Reg_ViesFailed", Loc.Pick(ViesClient.Describe(r.Error).Bg, ViesClient.Describe(r.Error).En)),
    };

    // ------------------------------------------------------------------ register

    [RelayCommand]
    private async Task DeleteEntriesAsync(IList? selected)
    {
        var rows = Selected<EntryRow>(selected);
        if (rows.Count == 0 || !Guard()) return;
        if (!await SaMappingsViewModel.ConfirmAsync(Loc.Get("Reg_DeleteTitle"), Loc.Format("Reg_DeleteText", rows.Count), Loc.Get("Cli_DeleteConfirm"))) return;
        foreach (var r in rows) ClientState.Current.Db.DeleteRegistryEntry(r.E.Id);
        Changed();
    }

    // ------------------------------------------------------------------ navigation

    /// <summary>Back to the monthly file, built again with the new data when it was built before.</summary>
    [RelayCommand]
    private async Task GoMonthAsync()
    {
        if (!Guard()) return;
        Navigator.Go(typeof(SaMonthPage));
        if (System.Windows.Application.Current.MainWindow is MainWindow w && w.Pages.GetService(typeof(SaMonthPage)) is SaMonthPage page && page.ViewModel.HasBuild)
            await page.ViewModel.BuildCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private static void GoClients() => Navigator.Go(typeof(ClientsPage));
}
