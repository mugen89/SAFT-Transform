using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels.SoftwareA;
using SaftTransform.App.Views;
using SaftTransform.App.Views.SoftwareA;
using SaftTransform.Core.Ai;
using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Lookup;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Updates;
using SaftTransform.Core.Validation;
using MessageBox = Wpf.Ui.Controls.MessageBox;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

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

    /// <summary>The proposal of the last AI import for this party (applied or not); not stored.</summary>
    public AiPartyRow? AiProposal { get; private set; }

    /// <summary>What the proposal did to the party.</summary>
    public AiPartyApplied? AiApplied { get; private set; }

    /// <summary>What VIES said about the VAT number the AI found (the check offered after the import).</summary>
    public string? AiVies { get; private set; }

    public bool HasAi => AiProposal is not null;

    /// <summary>How sure the AI was (<see cref="AiCertainty.None"/> without a proposal).</summary>
    public AiCertainty Ai => AiProposal?.Certainty ?? AiCertainty.None;

    /// <summary>"High", "Medium", "Low" or "not rated", for the AI column.</summary>
    public string AiWord => AiProposal is null ? "" : Ai switch
    {
        AiCertainty.High => Loc.Get("SaAi_High"),
        AiCertainty.Medium => Loc.Get("SaAi_Medium"),
        AiCertainty.Low => Loc.Get("SaAi_Low"),
        _ => Loc.Get("SaAi_NotRated"),
    };

    /// <summary>
    /// Not applied (the user decides) or another company found; the official name; VIES's answer; the fields the program
    /// has otherwise; the AI's note or question and its other candidates.
    /// </summary>
    public string AiNote => AiProposal is not { } a ? "" : string.Join(" · ", new[]
    {
        AiApplied is { OtherCompany: true } ? Loc.Get("RegAi_OtherCompany") : a.Apply ? "" : Loc.Get("SaAi_NotApplied"),
        a.OfficialName.Length > 0 ? Loc.Format("RegAi_Official", a.OfficialName) : "",
        AiVies ?? "",
        AiApplied is { Differs.Count: > 0 } d
            ? Loc.Format("RegAi_Differs", string.Join(", ", d.Differs.Select(x => PartyAiWorkbook.FieldName(x.Field, Loc.Instance.IsBulgarian))))
            : "",
        a.Note,
        a.Alternatives.Length > 0 ? Loc.Format("SaAi_Others", a.Alternatives) : "",
    }.Where(t => t.Length > 0));

    public void SetAi(AiPartyRow? proposal, AiPartyApplied? applied, string? vies)
    {
        AiProposal = proposal;
        AiApplied = applied;
        AiVies = vies;
    }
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

/// <summary>A party of the current client in the list of its counterparties: where its numbers and address came from, and what VIES said.</summary>
public sealed class PartyRow
{
    public PartyRow(PartyRecord p, RegistryEntry? entry)
    {
        P = p;
        Entry = entry;
    }

    public PartyRecord P { get; }

    /// <summary>The register entry the party is linked to (its VIES check).</summary>
    public RegistryEntry? Entry { get; }

    /// <summary>Where the EIK and the VAT number came from: one word when both came the same way.</summary>
    public string NumbersFrom
    {
        get
        {
            var reg = P.Registration.Trim().Length > 0 ? SourceWord(P.RegistrationSource) : null;
            var vat = P.Vat.Trim().Length > 0 ? SourceWord(P.VatSource) : null;
            if (reg is null) return vat ?? "";
            if (vat is null || vat == reg) return reg;
            return Loc.Format("RegCl_Both", reg, vat);
        }
    }

    public string AddressFrom => P.Country.Trim().Length == 0 && P.City.Trim().Length == 0 ? "" : SourceWord(P.AddressSource);

    /// <summary>The last VIES answer about the party's number, with its date.</summary>
    public string ViesText
    {
        get
        {
            if (Entry is not { } e || e.ViesResult.Length == 0) return "";
            var day = e.CheckedUtc == default ? "" : e.CheckedUtc.ToLocalTime().ToString("dd.MM.yyyy");
            return e.ViesResult switch
            {
                ViesResults.Valid => Loc.Format("RegCl_ViesValid", day),
                ViesResults.Invalid => Loc.Format("RegCl_ViesInvalid", day),
                ViesResults.NotVatRegistered => Loc.Format("RegCl_ViesNotVat", day),
                _ => "",
            };
        }
    }

    public bool HasNumber => P.Registration.Trim().Length > 0 || P.Vat.Trim().Length > 0;

    /// <summary>The party's numbers came (at least one of them) this way; "" = not known.</summary>
    public bool NumbersFromSource(string source) =>
        (P.Registration.Trim().Length > 0 && P.RegistrationSource == source) || (P.Vat.Trim().Length > 0 && P.VatSource == source);

    public bool CheckedInVies => Entry is { ViesResult.Length: > 0 };

    public static string SourceWord(string source) => source switch
    {
        PartySources.Reports => Loc.Get("RegSrc_Reports"),
        PartySources.Excel => Loc.Get("RegSrc_Excel"),
        PartySources.User => Loc.Get("RegSrc_User"),
        PartySources.Vies => Loc.Get("RegSrc_Vies"),
        PartySources.Ai => Loc.Get("RegSrc_Ai"),
        PartySources.Registry => Loc.Get("RegSrc_Registry"),
        _ => Loc.Get("RegSrc_Unknown"),
    };
}

/// <summary>
/// The counterparty register, shared by all clients: the current client's parties without a country or city (with the
/// register's suggestions, country hints, filling many rows at once, the VIES look-up and, for what VIES cannot fill, an
/// AI assistant), and the register itself. The red test buttons (test versions only) fill parties with test values for a
/// trial run.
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
        PartiesView = new ListCollectionView(PartyRows) { Filter = PartyFilter };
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
            Refresh(PartiesView);
            Refresh(EntriesView);
        };
        Load();
    }

    public IReadOnlyList<CodeName> Countries => Picklists.Countries;

    public ObservableCollection<FillRow> ToFill { get; } = new();
    public ObservableCollection<EntryRow> Entries { get; } = new();

    /// <summary>Every party of the current client (the same records as <see cref="ToFill"/>).</summary>
    public ObservableCollection<PartyRow> PartyRows { get; } = new();

    public ICollectionView FillView { get; }
    public ICollectionView EntriesView { get; }
    public ICollectionView PartiesView { get; }

    /// <summary>The register entries of the current client's parties.</summary>
    private HashSet<long> _clientEntries = new();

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

    /// <summary>The proposals of the last AI import, by party: shown until another client is chosen.</summary>
    private readonly Dictionary<long, (AiPartyRow Row, AiPartyApplied Applied, string? Vies)> _ai = new();
    private long? _aiClient;

    /// <summary>An AI import was made for this client: the AI column and its filter are shown.</summary>
    [ObservableProperty] private bool _hasAiNotes;

    /// <summary>Only the parties of the last AI import are shown.</summary>
    [ObservableProperty] private bool _fillFromAi;

    [ObservableProperty] private string _partySearch = "";
    /// <summary>The filter of the client's counterparties: a <see cref="PartySources"/> value, "unknown", "none", "vies", "not-vies" or "" (all).</summary>
    [ObservableProperty] private string _partySource = "";
    [ObservableProperty] private string? _partySummary;

    [ObservableProperty] private string _registrySearch = "";
    [ObservableProperty] private bool _registryIncomplete;
    /// <summary>The register shows only the entries of the selected client's parties.</summary>
    [ObservableProperty] private bool _registryOnlyClient = true;
    [ObservableProperty] private string? _registrySummary;
    [ObservableProperty] private EntryRow? _selectedEntry;
    [ObservableProperty] private string? _usageText;

    partial void OnFillSearchChanged(string value) => Refresh(FillView);
    partial void OnOnlyThisMonthChanged(bool value) => Refresh(FillView);
    partial void OnFillFromAiChanged(bool value) => Refresh(FillView);
    partial void OnPartySearchChanged(string value) => Refresh(PartiesView);
    partial void OnPartySourceChanged(string value) => Refresh(PartiesView);
    partial void OnRegistrySearchChanged(string value) => Refresh(EntriesView);
    partial void OnRegistryIncompleteChanged(bool value) => Refresh(EntriesView);
    partial void OnRegistryOnlyClientChanged(bool value) => Refresh(EntriesView);
    partial void OnSelectedEntryChanged(EntryRow? value) => UpdateUsage();

    /// <summary>Called by the page when a cell was edited.</summary>
    public void MarkChanged() => HasChanges = true;

    /// <summary>Drops the AI's proposals and the unsaved edits (the screenshots' tour leaves nothing behind).</summary>
    internal void ClearAi()
    {
        _ai.Clear();
        _aiClient = null;
        Load();
    }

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
        if (FillFromAi && !r.HasAi) return false;
        if (OnlyThisMonth && HasMonth && !_monthParties.Contains(r.P.Id)) return false;
        return Matches(FillSearch, r.P.Name, r.P.Registration, r.P.Vat, r.P.City);
    }

    private bool EntryFilter(object o)
    {
        var r = (EntryRow)o;
        if (RegistryIncomplete && r.E.HasAddress) return false;
        if (RegistryOnlyClient && HasClient && !_clientEntries.Contains(r.E.Id)) return false;
        return Matches(RegistrySearch, r.E.Name, r.E.Registration, r.E.Vat, r.E.City);
    }

    private bool PartyFilter(object o)
    {
        var r = (PartyRow)o;
        var keep = PartySource switch
        {
            "" => true,
            "none" => !r.HasNumber,
            "unknown" => r.NumbersFromSource(""),
            "vies" => r.CheckedInVies,
            "not-vies" => r.HasNumber && !r.CheckedInVies,
            var s => r.NumbersFromSource(s),
        };
        return keep && Matches(PartySearch, r.P.Name, r.P.Registration, r.P.Vat, r.P.City);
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
            PartyRows.Clear();
            _clientEntries = new HashSet<long>();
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
            List<RegistryEntry>? registry = null;
            if (client is not null)
            {
                // What the register knows by EIK, VAT or registration number goes in first, as at import and build.
                var filled = db.FillFromRegistry(client.Id);
                if (filled.Filled.Count > 0)
                {
                    AutoFilledText = Loc.Format("Reg_AutoFilled", filled.Filled.Count);
                    ClientState.Current.NotifyDataChanged();
                }
                if (_aiClient != client.Id)
                {
                    _ai.Clear();
                    _aiClient = null;
                }
                var matches = db.RegistryMatches(client.Id, allowWeak: true);
                registry = db.RegistryEntries();
                var entryById = registry.ToDictionary(e => e.Id);
                var all = db.Parties(client.Id).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                foreach (var p in all)
                {
                    PartyRows.Add(new PartyRow(p, p.RegistryId is { } rid ? entryById.GetValueOrDefault(rid) : null));
                    _partySnapshot[p.Id] = Snap(p);
                }
                _clientEntries = all.Select(p => p.RegistryId).OfType<long>().ToHashSet();
                foreach (var p in all.Where(p => !p.HasAddress || TestValues.Has(p)))
                {
                    var suggestion = matches.TryGetValue(p.Id, out var m) && m.Strength == MatchStrength.Weak && m.Entry.HasAddress ? m : null;
                    var hint = p.Country.Trim().Length == 0 || TestValues.IsTestCountry(p) ? CountryHints.Suggest(p.Name, p.Registration, p.Vat) : null;
                    var row = new FillRow(p, suggestion, hint);
                    if (_ai.TryGetValue(p.Id, out var ai)) row.SetAi(ai.Row, ai.Applied, ai.Vies);
                    ToFill.Add(row);
                }
            }
            else _ai.Clear();
            HasAiNotes = ToFill.Any(r => r.HasAi);
            if (!HasAiNotes) FillFromAi = false;
            foreach (var e in registry ?? db.RegistryEntries())
            {
                Entries.Add(new EntryRow(e));
                _entrySnapshot[e.Id] = Snap(e);
            }
            UpdateMonth();
            Refresh(PartiesView);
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
        var entries = EntriesView.Cast<EntryRow>().ToList();
        RegistrySummary = Loc.Format("Reg_RegisterSummary", entries.Count, entries.Count(e => !e.E.HasAddress), entries.Count(e => e.E.Verified));
        var parties = PartiesView.Cast<PartyRow>().ToList();
        // "6 counterparties · Reports (import) 5 · no number 1 · in VIES 2": only what there is.
        var parts = new List<string> { Loc.Format("RegCl_Summary", parties.Count) };
        foreach (var source in new[] { PartySources.Reports, PartySources.User, PartySources.Excel, PartySources.Ai, PartySources.Vies, PartySources.Registry, "" })
            if (parties.Count(r => r.NumbersFromSource(source)) is > 0 and var n) parts.Add($"{PartyRow.SourceWord(source)} {n}");
        if (parties.Count(r => !r.HasNumber) is > 0 and var none) parts.Add(Loc.Format("RegCl_SummaryNone", none));
        if (parties.Count(r => r.CheckedInVies) is > 0 and var checkedInVies) parts.Add(Loc.Format("RegCl_SummaryVies", checkedInVies));
        PartySummary = string.Join(" · ", parts);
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

    /// <summary>The selected rows of the client's counterparties, else every row shown.</summary>
    private List<PartyRow> SelectedOrShownParties(IList? selected)
    {
        var rows = Selected<PartyRow>(selected);
        return rows.Count > 0 ? rows : PartiesView.Cast<PartyRow>().ToList();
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
        var comesBack = new List<string>();
        int parties = 0, entries = 0, updated = 0;
        try
        {
            _saving = true;
            if (client is not null)
            {
                var changed = PartyRows.Select(r => r.P).Where(p => _partySnapshot.TryGetValue(p.Id, out var old) && old != Snap(p)).ToList();
                foreach (var p in changed) p.Country = p.Country.Trim().ToUpperInvariant();
                var saved = db.SaveParties(client.Id, changed);
                parties = changed.Count;
                // A corrected address the register learned from this client corrects the register too.
                entries += saved.RegistryCorrected;
                updated += saved.PartiesUpdated;
                comesBack.AddRange(saved.ComesBack.Select(p => p.Name));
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
        if (comesBack.Count > 0) await SaMappingsViewModel.ShowReportAsync(Loc.Get("Reg_ComesBack"), Loc.Format("Reg_ComesBackText", string.Join(Environment.NewLine, comesBack)));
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

    /// <summary>
    /// Step 1 of filling in: the selected rows (on the list to fill in: all shown when none is selected) checked in VIES by
    /// their EU VAT number, or for a Bulgarian company with only an EIK by "BG" + the EIK. What VIES gives goes into the
    /// register, and from there to the parties.
    /// </summary>
    [RelayCommand]
    private async Task LookupViesAsync(IList? selected)
    {
        if (IsBusy || !Guard()) return;
        // The register holds the parties of every client: there only the rows chosen are asked about.
        if (SelectedTab == 2 && Selected<EntryRow>(selected).Count == 0)
        {
            Notifier.Info(Loc.Get("Reg_SelectRows"), Loc.Get("Reg_SelectRowsText"));
            return;
        }
        var index = ClientState.Current.Db.Registry();
        var now = DateTime.UtcNow;
        var entries = SelectedTab switch
        {
            0 => EntriesOf(SelectedOrShown(selected).Select(r => r.P), index),
            1 => EntriesOf(SelectedOrShownParties(selected).Select(r => r.P), index),
            _ => Selected<EntryRow>(selected).Select(r => r.E.Id).Distinct().Select(index.Entry).OfType<RegistryEntry>().ToList(),
        };
        var targets = entries.Where(e => ViesLookup.Target(e) is not null && !PartyIdentity.Of(e).IsPerson && !ViesLookup.CheckedRecently(e, now)).ToList();
        if (targets.Count == 0)
        {
            Notifier.Info(Loc.Get("Reg_ViesNone"), Loc.Get("Reg_ViesNoneText"));
            return;
        }
        if (!await SaMappingsViewModel.ConfirmAsync(Loc.Get("Reg_ViesTitle"), Loc.Format("Reg_ViesConfirm", targets.Count), Loc.Get("Reg_ViesSend"))) return;
        var report = await RunViesAsync(targets);
        Changed();
        await SaMappingsViewModel.ShowReportAsync(Loc.Get("Reg_ViesReport"), report);
    }

    /// <summary>The register entries of parties (found by their numbers), each once.</summary>
    private static List<RegistryEntry> EntriesOf(IEnumerable<PartyRecord> parties, RegistryIndex index) =>
        parties.Select(p => index.Match(p, allowWeak: false)?.Entry.Id).OfType<long>().Distinct().Select(index.Entry).OfType<RegistryEntry>().ToList();

    /// <summary>Asks VIES about the entries one by one and saves what it gives; returns the report.</summary>
    private async Task<string> RunViesAsync(IReadOnlyList<RegistryEntry> targets)
    {
        var db = ClientState.Current.Db;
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
                var (country, number) = ViesLookup.Target(e)!.Value;
                var r = await CheckAsync(vies, country, number);
                var outcome = ViesLookup.Apply(e, r);
                if (outcome != ViesOutcome.Failed) updated += db.SaveRegistryEntry(e).PartiesUpdated;
                report.AppendLine($"{e.Name} ({country}{number}): {Describe(outcome, r, e)}");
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
        return report.ToString();
    }

    /// <summary>One VIES check, asked again once when VIES has too many requests at the moment.</summary>
    private static async Task<ViesResult> CheckAsync(ViesClient vies, string country, string number)
    {
        var r = await vies.CheckAsync(country, number);
        if (r.Error?.Contains("MAX_CONCURRENT", StringComparison.Ordinal) == true)
        {
            await Task.Delay(2000);
            r = await vies.CheckAsync(country, number);
        }
        return r;
    }

    private static string Describe(ViesOutcome outcome, ViesResult r, RegistryEntry e) => outcome switch
    {
        ViesOutcome.Filled => Loc.Format("Reg_ViesFilled", string.Join(", ", new[] { e.City, e.PostalCode, e.Street }.Where(s => s.Length > 0))),
        ViesOutcome.Same => Loc.Get("Reg_ViesSame"),
        ViesOutcome.Differs => Loc.Format("Reg_ViesDiffers", r.Parsed?.City is { Length: > 0 } city ? city : r.Country),
        ViesOutcome.NoAddress => Loc.Get("Reg_ViesNoAddress"),
        ViesOutcome.Invalid => Loc.Get("Reg_ViesInvalid"),
        ViesOutcome.NotVatRegistered => Loc.Get("Reg_ViesNotRegistered"),
        _ => Loc.Format("Reg_ViesFailed", Loc.Pick(ViesClient.Describe(r.Error).Bg, ViesClient.Describe(r.Error).En)),
    };

    // ------------------------------------------------------------------ AI, for what VIES cannot fill

    /// <summary>
    /// Step 2: the workbook for an AI assistant with the selected rows (all shown when none is selected). Those VIES has
    /// never been asked about are offered to VIES first — free, and the official data — so that the assistant gets only
    /// the rest; natural persons are left out, and the file holds no client name.
    /// </summary>
    [RelayCommand]
    private async Task ExportAiAsync(IList? selected)
    {
        var client = ClientState.Current.Client;
        if (client is null || IsBusy || !Guard()) return;
        var rows = SelectedOrShown(selected);
        if (rows.Count == 0)
        {
            Notifier.Info(Loc.Get("RegAi_ExportNone"), Loc.Get("RegAi_ExportNoneText"));
            return;
        }
        var db = ClientState.Current.Db;
        var notAsked = EntriesOf(rows.Select(r => r.P), db.Registry())
            .Where(e => e.CheckedUtc == default && ViesLookup.Target(e) is not null && !PartyIdentity.Of(e).IsPerson)
            .ToList();
        if (notAsked.Count > 0)
        {
            var choice = await AskViesFirstAsync(notAsked.Count);
            if (choice is null) return;
            if (choice == true)
            {
                var ids = rows.Select(r => r.P.Id).ToHashSet();
                var report = await RunViesAsync(notAsked);
                Changed();
                await SaMappingsViewModel.ShowReportAsync(Loc.Get("Reg_ViesReport"), report);
                // What VIES filled has left the list: the rest goes to the AI.
                rows = ToFill.Where(r => ids.Contains(r.P.Id)).ToList();
                if (rows.Count == 0)
                {
                    Notifier.Success(Loc.Get("RegAi_AllByVies"), Loc.Get("RegAi_AllByViesText"));
                    return;
                }
            }
        }

        var keys = db.PartyKeys(client.Id);
        var accounts = db.Accounts(client.Id);
        var parties = rows.Select(r => r.P).ToList();
        var selection = PartyAiWorkbook.Select(parties, keys, accounts);
        if (selection.Parties.Count == 0)
        {
            Notifier.Info(Loc.Get("RegAi_OnlyPersons"), Loc.Format("RegAi_OnlyPersonsText", selection.Persons));
            return;
        }
        var path = Shell.SaveFile(Shell.ExcelFilter, PartyAiWorkbook.FileName(DateTime.Now), Loc.Get("RegAi_Export"), client.Options.LastFolder);
        if (path is null) return;
        try
        {
            var key = FileStamps.EnsureFileKey(ClientState.Current.Db, client);
            var written = await Task.Run(() => PartyAiWorkbook.Export(path, parties, keys, accounts, ReferenceData.Current, key));
            Notifier.Success(Loc.Get("RegAi_Exported"), Loc.Format("RegAi_ExportedText", written.Parties.Count, written.Persons, Path.GetFileName(path)));
            await ClientArchive.KeepWorkbooksAsync(client, new[] { path });
            Shell.ShowInFolder(path);
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    /// <summary>VIES first (true), straight to the AI (false), or neither (null).</summary>
    private static async Task<bool?> AskViesFirstAsync(int count)
    {
        var box = new MessageBox
        {
            Title = Loc.Get("RegAi_ViesFirstTitle"),
            Content = new System.Windows.Controls.TextBlock
            {
                Text = Loc.Format("RegAi_ViesFirstText", count), TextWrapping = System.Windows.TextWrapping.Wrap, MaxWidth = 540,
            },
            PrimaryButtonText = Loc.Get("RegAi_ViesFirst"),
            SecondaryButtonText = Loc.Get("RegAi_SkipVies"),
            CloseButtonText = Loc.Get("Common_Cancel"),
        };
        return await box.ShowDialogAsync() switch
        {
            MessageBoxResult.Primary => true,
            MessageBoxResult.Secondary => false,
            _ => null,
        };
    }

    /// <summary>Step 3: the prompts for the assistant, the parties' ones (built in and the user's own).</summary>
    [RelayCommand]
    private async Task ShowAiTemplatesAsync() => await AiTemplatesDialog.ShowAsync(AiTemplates.Parties);

    /// <summary>
    /// Step 4: the AI's answers put into the list for review — the rows of high and medium certainty fill the parties'
    /// empty fields, the others are shown with the AI's question — then, if the user agrees, the VAT numbers the AI found
    /// checked in VIES. Nothing is stored until the user saves.
    /// </summary>
    [RelayCommand]
    private async Task ImportAiAsync()
    {
        var client = ClientState.Current.Client;
        if (client is null || IsBusy) return;
        var path = Shell.PickFile(Shell.ExcelFilter, Loc.Get("RegAi_ImportTitle"), client.Options.LastFolder);
        if (path is null) return;
        var (text, newVat) = await ApplyAiFileAsync(path);
        await SaMappingsViewModel.ShowReportAsync(Loc.Get("RegAi_ImportResult"), text);
        if (newVat.Count == 0) return;
        if (!await SaMappingsViewModel.ConfirmAsync(Loc.Get("RegAi_ViesCheckTitle"), Loc.Format("RegAi_ViesCheckText", newVat.Count), Loc.Get("Reg_ViesSend"))) return;
        var report = await VerifyAiVatAsync(newVat);
        await SaMappingsViewModel.ShowReportAsync(Loc.Get("Reg_ViesReport"), report);
    }

    /// <summary>
    /// Applies the AI's answers to the list (see <see cref="ImportAiAsync"/>); returns the report and the rows that got an
    /// EU VAT number from the AI.
    /// </summary>
    internal async Task<(string Text, List<FillRow> NewVat)> ApplyAiFileAsync(string path)
    {
        if (FillView is IEditableCollectionView edit && edit.IsEditingItem) edit.CommitEdit();
        var newVat = new List<FillRow>();
        // Made for another client: its answers are about that client's counterparties.
        if (ClientState.Current.Client is { } owner && !await FileGuard.AiFileAsync(path, owner))
            return ($"{Path.GetFileName(path)}: {Loc.Get("Guard_NotImported")}", newVat);
        AiPartiesResult result;
        try
        {
            result = await Task.Run(() => PartyAiWorkbook.Read(path, ReferenceData.Current));
            if (ClientState.Current.Client is { } keeper) await ClientArchive.KeepWorkbooksAsync(keeper, new[] { path });
        }
        catch (Exception ex)
        {
            return ($"{Path.GetFileName(path)}: {(ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message)}", newVat);
        }
        var byId = ToFill.ToDictionary(r => r.P.Id);
        int applied = 0, changed = 0, undecided = 0, unanswered = 0;
        var notFound = new List<AiPartyRow>();
        foreach (var a in result.Rows)
        {
            if (!byId.TryGetValue(a.PartyId, out var row))
            {
                notFound.Add(a);
                continue;
            }
            var outcome = PartyAiWorkbook.Apply(row.P, a, result.Issues);
            // A row the assistant has not come to yet (and nobody changed): counted apart and left unmarked.
            if (!outcome.Changed && !a.Answered)
            {
                unanswered++;
                continue;
            }
            if (outcome.Changed) changed++;
            if (a.Apply && !outcome.OtherCompany) applied++;
            else undecided++;
            if (outcome.Filled.Contains("vat") && ViesClient.Split(row.P.Vat) is not null) newVat.Add(row);
            _ai[row.P.Id] = (a, outcome, null);
            row.SetAi(a, outcome, null);
        }
        _aiClient = ClientState.Current.Client?.Id;
        if (changed > 0) HasChanges = true;
        HasAiNotes = ToFill.Any(r => r.HasAi);
        if (HasAiNotes)
        {
            FillSearch = "";
            OnlyThisMonth = false;
            FillFromAi = true;
        }
        Refresh(FillView);

        var text = new StringBuilder();
        text.AppendLine(Loc.Format("RegAi_ImportCounts", Path.GetFileName(path), result.Rows.Count, applied, changed, undecided, unanswered, notFound.Count));
        foreach (var i in result.Issues.OrderBy(i => i.Severity).Take(80))
            text.AppendLine($"   {(i.Severity == Severity.Error ? "✖" : i.Severity == Severity.Warning ? "⚠" : "ℹ")} {i.Location}  {i.Message(Loc.Instance.IsBulgarian)}");
        if (result.Issues.Count > 80) text.AppendLine($"   … (+{result.Issues.Count - 80})");
        foreach (var a in notFound.Take(20)) text.AppendLine("   ⚠ " + Loc.Format("RegAi_NotFound", a.PartyId, a.Name));
        if (notFound.Count > 20) text.AppendLine($"   … (+{notFound.Count - 20})");
        text.AppendLine().AppendLine(Loc.Get("RegAi_ImportNext"));
        return (text.ToString(), newVat);
    }

    /// <summary>
    /// Checks in VIES the VAT numbers the AI found. A number VIES does not know means the AI took the wrong company: its
    /// answer for that party is undone. A valid one is noted with the name VIES gives (and a warning when that name has
    /// nothing in common with the AI's), and VIES's address fills what is still empty; a city that differs is only noted.
    /// </summary>
    private async Task<string> VerifyAiVatAsync(IReadOnlyList<FillRow> rows)
    {
        IsBusy = true;
        var report = new StringBuilder();
        try
        {
            using var vies = new ViesClient();
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                BusyText = Loc.Format("Reg_ViesBusy", i + 1, rows.Count);
                if (ViesClient.Split(row.P.Vat) is not { } target) continue;
                var r = await CheckAsync(vies, target.Country, target.Number);
                var line = ViesVerdict(row, r);
                if (_ai.TryGetValue(row.P.Id, out var state))
                {
                    _ai[row.P.Id] = (state.Row, state.Applied, line);
                    row.SetAi(state.Row, state.Applied, line);
                }
                report.AppendLine($"{row.P.Name} ({target.Country}{target.Number}): {line}");
                if (i < rows.Count - 1) await Task.Delay(400);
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
        Refresh(FillView);
        return report.ToString();
    }

    /// <summary>What VIES's answer does to a party the AI filled in, and the words for its row.</summary>
    private string ViesVerdict(FillRow row, ViesResult r)
    {
        if (!r.Answered) return Loc.Format("Reg_ViesFailed", Loc.Pick(ViesClient.Describe(r.Error).Bg, ViesClient.Describe(r.Error).En));
        var p = row.P;
        if (!r.Valid)
        {
            if (_ai.TryGetValue(p.Id, out var state)) PartyAiWorkbook.Undo(p, state.Applied);
            return Loc.Get("RegAi_ViesUndone");
        }
        var words = new List<string> { r.Name.Length > 0 ? Loc.Format("RegAi_ViesValid", r.Name) : Loc.Get("RegAi_ViesValidNoName") };
        var official = row.AiProposal?.OfficialName ?? "";
        if (r.Name.Length > 0 && !PartyAiWorkbook.SameCompanyName(r.Name, official, p.Name)) words.Add(Loc.Get("RegAi_ViesOtherName"));
        if (r.Parsed is not { City.Length: > 0 } a) return string.Join(" · ", words);
        var q = TestValues.Has(p) ? TestValues.Real(p) : p.Copy();
        if (q.Country.Trim().Length > 0 && !string.Equals(q.Country.Trim(), r.Country, StringComparison.OrdinalIgnoreCase)) return string.Join(" · ", words);
        if (q.City.Trim().Length > 0 && !PartyAiWorkbook.SameCity(q.City, a.City))
        {
            words.Add(Loc.Format("RegAi_ViesOtherCity", a.City));
            return string.Join(" · ", words);
        }
        var filled = false;
        void Fill(string current, string value, Action<string> set)
        {
            if (current.Trim().Length > 0 || value.Length == 0) return;
            set(value);
            filled = true;
        }
        Fill(q.Country, r.Country, v => q.Country = v);
        Fill(q.City, a.City, v => q.City = v);
        Fill(q.Street, a.Street, v => q.Street = v);
        Fill(q.PostalCode, a.PostalCode, v => q.PostalCode = v);
        if (filled)
        {
            TestValues.Merge(p, q);
            HasChanges = true;
            words.Add(Loc.Format("RegAi_ViesAddress", string.Join(", ", new[] { a.City, a.PostalCode, a.Street }.Where(x => x.Length > 0))));
        }
        return string.Join(" · ", words);
    }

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
