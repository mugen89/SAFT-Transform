using System.Text.RegularExpressions;
using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Storage;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>How <see cref="MappingSuggester.ProposeNra"/> found its NRA account.</summary>
public enum NraBasis
{
    /// <summary>Nothing found: no NRA account is proposed.</summary>
    None,

    /// <summary>The NRA chart has the same number.</summary>
    SameNumber,

    /// <summary>The longest leading part of the number that the NRA chart has (4112 → 411).</summary>
    Prefix,

    /// <summary>A special four-digit NRA account that the name does not mention: its three-digit account instead.</summary>
    Special,

    /// <summary>A group the NRA has only as five-digit accounts (601, 602, 606, 609): the one a keyword of the name points to.</summary>
    ByName,

    /// <summary>Such a group without a keyword in the name: the group's "other" account.</summary>
    Other,
}

/// <summary>An NRA account proposed for a client account, how it was found and why (in both languages).</summary>
public sealed record NraProposal(string? Code, NraBasis Basis, string ReasonBg, string ReasonEn);

/// <summary>
/// Proposes the client mapping from an import: the NRA account and the type of every account in use, how its
/// sub-accounts are reported, and the customers and suppliers behind the sub-accounts and the VAT ledgers.
/// <see cref="Learn"/> stores what is new; rows the user has confirmed are never changed.
/// </summary>
public static class MappingSuggester
{
    // ------------------------------------------------------------------ NRA accounts

    /// <summary>
    /// The NRA account for a client account: the same code when the NRA chart has it, else the longest leading part
    /// that it has (4112 → 411). The groups 601, 602, 606 and 609 exist only as five-digit accounts (60201 …): there
    /// the name decides, with the group's "other" account as the fallback.
    /// </summary>
    public static (string? Code, string ReasonBg, string ReasonEn) SuggestNra(string account, string? name, ReferenceData r)
    {
        var p = ProposeNra(account, name, r);
        return (p.Code, p.ReasonBg, p.ReasonEn);
    }

    /// <summary>The proposal of <see cref="SuggestNra"/> with how it was found (<see cref="NraBasis"/>).</summary>
    public static NraProposal ProposeNra(string account, string? name, ReferenceData r)
    {
        account = account.Trim();
        var codes = NraCodes(r);
        var digits = new string(account.TakeWhile(char.IsAsciiDigit).ToArray());
        if (digits.Length == 0) return new(null, NraBasis.None, "сметката не започва с цифри", "the account does not start with digits");
        if (codes.Contains(digits))
        {
            // The NRA's own four-digit accounts for funds, pensions and credit institutions: a client's account with the
            // same number is usually an ordinary analytic of the three-digit account, unless its name says otherwise.
            if (Specialised.TryGetValue(digits, out var keyword) && codes.Contains(digits[..3]) &&
                !(name ?? "").Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return new(digits[..3], NraBasis.Special, $"{digits} при НАП е специална сметка („{keyword}…“), а името не я споменава", $"{digits} is a special NRA account ('{keyword}…') and the name does not mention it");
            return new(digits, NraBasis.SameNumber, "същият номер", "same number");
        }
        for (var len = Math.Min(digits.Length, 5); len >= 3; len--)
        {
            var prefix = digits[..len];
            if (len < digits.Length && codes.Contains(prefix)) return new(prefix, NraBasis.Prefix, $"по първите {len} цифри", $"by the first {len} digits");
            if (len == 3 && FiveDigitGroups.TryGetValue(prefix, out var group))
            {
                var byName = ByName(group, name);
                return byName is not null
                    ? new(byName, NraBasis.ByName, $"група {prefix}, по името „{name}“", $"group {prefix}, by the name '{name}'")
                    : new(group.Fallback, NraBasis.Other, $"група {prefix} — няма ключова дума в името, предложена е „други“", $"group {prefix} — no keyword in the name, 'other' is proposed");
            }
        }
        return new(null, NraBasis.None, "няма такава сметка в номенклатурата на НАП", "no such account in the NRA chart");
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ReferenceData, HashSet<string>> Codes = new();

    /// <summary>The codes of the NRA chart (kept per reference data: the mapping's table asks for every row).</summary>
    internal static HashSet<string> NraCodes(ReferenceData r) => Codes.GetValue(r, x => x.Accounts.Select(a => a.Code).ToHashSet(StringComparer.Ordinal));

    /// <summary>NRA four-digit accounts for special activities, with the word their name must contain to be chosen.</summary>
    private static readonly Dictionary<string, string> Specialised = new(StringComparer.Ordinal)
    {
        ["1391"] = "пенсион", ["4491"] = "кредит", ["4991"] = "фонд", ["6071"] = "резерв", ["7031"] = "фонд",
    };

    private sealed record KeywordGroup(string Fallback, (string Code, string[] Keywords)[] Rules);

    /// <summary>Keywords (lower case, Cyrillic) of the five-digit NRA accounts. The first match wins, so the specific rules come first.</summary>
    private static readonly Dictionary<string, KeywordGroup> FiveDigitGroups = new(StringComparer.Ordinal)
    {
        ["601"] = new("60105", new[]
        {
            ("60101", new[] { "суровин", "основни материали" }),
            ("60102", new[] { "гориво", "горива", "горивни", "бензин", "дизел", "газ", "енерги", "електро", "ел.", "вода", "отоплени", "fuel", "electric", "energy", "water" }),
            ("60103", new[] { "строителни", "резервни", "работно облекло", "облекло", "spare part", "workwear" }),
            ("60104", new[] { "канцелар", "консуматив", "комунал", "офис", "office", "stationery", "consumable" }),
        }),
        ["602"] = new("60212", new[]
        {
            ("60204", new[] { "наем на персонал", "квалификац", "обучени", "курс", "training", "staffing" }),
            ("60201", new[] { "подизпълн", "subcontract" }),
            ("60202", new[] { "наем", "поднаем", "лизинг", "rent", "lease", "leasing" }),
            ("60203", new[] { "транспорт", "превоз", "спедиц", "куриер", "доставка", "freight", "transport", "shipping", "logistic", "courier", "carriage" }),
            ("60205", new[] { "софтуер", "хардуер", "компютр", "лиценз", "хостинг", "software", "hardware", "licen", "hosting" }),
            ("60206", new[] { "консулт", "юридич", "адвокат", "счетовод", "одит", "нотари", "правни", "consult", "legal", "lawyer", "accounting", "audit" }),
            ("60207", new[] { "охрана", "телефон", "интернет", "мобилн", "комуникац", "абонамент", "пощенск", "сот", "security", "telephone", "internet", "subscription", "postal" }),
            ("60208", new[] { "комисион", "посредни", "commission", "broker", "agency fee" }),
            ("60209", new[] { "застрах", "insurance" }),
            ("60210", new[] { "реклам", "маркетинг", "advertis", "marketing" }),
            ("60211", new[] { "ремонт", "поддръж", "сервиз", "repair", "maintenance" }),
        }),
        ["606"] = new("60605", new[]
        {
            ("60601", new[] { "при източника", "източник" }),
            ("60602", new[] { "върху разходите" }),
            ("60603", new[] { "змдт", "местни данъци", "местен данък", "данък сгради", "такса смет", "пътен", "превозни средства", "недвижим" }),
            ("60604", new[] { "алтернативен" }),
        }),
        ["609"] = new("60909", new[]
        {
            ("60901", new[] { "командиров", "хотел", "нощувк", "hotel", "travel" }),
            ("60902", new[] { "глоб", "санкц", "неустойк" }),
            ("60908", new[] { "балансова стойност", "отписани дълготрайни", "продадени дма", "продадени дълготрайни" }),
            ("60903", new[] { "отписан", "обезцен", "преоценк" }),
            ("60904", new[] { "без документ" }),
            ("60905", new[] { "липс", "брак" }),
            ("60906", new[] { "дарени" }),
            ("60907", new[] { "квоти", "парников" }),
        }),
    };

    private static string? ByName(KeywordGroup group, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var text = name.ToLowerInvariant();
        foreach (var (code, keywords) in group.Rules)
            if (keywords.Any(k => HasKeyword(text, k))) return code;
        return null;
    }

    /// <summary>
    /// A keyword of up to four characters must begin a word ("газ" is not in "магазин", "вода" not in "завода",
    /// "rent" not in "current"); a longer stem may sit inside a compound ("енерги" in "електроенергия").
    /// </summary>
    internal static bool HasKeyword(string text, string keyword)
    {
        if (keyword.Length >= 5) return text.Contains(keyword, StringComparison.Ordinal);
        for (var i = text.IndexOf(keyword, StringComparison.Ordinal); i >= 0; i = text.IndexOf(keyword, i + 1, StringComparison.Ordinal))
            if (i == 0 || !char.IsLetter(text[i - 1])) return true;
        return false;
    }

    /// <summary>The NRA accounts that exist only as five-digit sub-accounts: a client account there needs a name-based choice.</summary>
    public static bool IsFiveDigitGroup(string account) => account.Length >= 3 && FiveDigitGroups.ContainsKey(account[..3]);

    // ------------------------------------------------------------------ account type

    /// <summary>
    /// Active / Passive / Bifunctional: from the individual chart ("Деф." А, П, А/П) when it has the account, else by
    /// account class (settlements and the current result are bifunctional, depreciation is passive …).
    /// </summary>
    public static string AccountType(string account, string? definition)
    {
        switch (definition)
        {
            case "A": return "Active";
            case "P": return "Passive";
            case "AP": return "Bifunctional";
        }
        if (account.Length == 0) return "Bifunctional";
        return account[0] switch
        {
            '1' => account.StartsWith("121", StringComparison.Ordinal) ? "Active" : account.StartsWith("123", StringComparison.Ordinal) ? "Bifunctional" : "Passive",
            '2' => account.StartsWith("24", StringComparison.Ordinal) ? "Passive" : "Active",
            '3' or '5' or '6' => "Active",
            '7' => "Passive",
            _ => "Bifunctional",
        };
    }

    // ------------------------------------------------------------------ names and usage

    /// <summary>The accounts and sub-accounts used in the import, with the best name for each.</summary>
    public sealed class Usage
    {
        /// <summary>Account → name (chart, trial balance, journal — in that order).</summary>
        public Dictionary<string, string> Accounts { get; } = new(StringComparer.Ordinal);
        /// <summary>"account/sub" → name (journal, trial balance, chart — the chart cuts names at 20 characters).</summary>
        public Dictionary<string, string> SubAccounts { get; } = new(StringComparer.Ordinal);
        /// <summary>Account → "Деф." of the individual chart (A, P, AP).</summary>
        public Dictionary<string, string> Definitions { get; } = new(StringComparer.Ordinal);
        /// <summary>Accounts whose journal lines carry "Колич." values.</summary>
        public HashSet<string> WithQuantity { get; } = new(StringComparer.Ordinal);
        /// <summary>Units ("Мярка") used per account.</summary>
        public Dictionary<string, HashSet<string>> Units { get; } = new(StringComparer.Ordinal);

        public bool HasSubAccounts(string account) => SubAccounts.Keys.Any(k => k.StartsWith(account + "/", StringComparison.Ordinal));

        public string NameOf(string accountOrSub) =>
            SubAccounts.TryGetValue(accountOrSub, out var s) ? s : Accounts.GetValueOrDefault(accountOrSub, "");
    }

    public static Usage UsageOf(SourceSet set)
    {
        var u = new Usage();
        void Name(Dictionary<string, string> d, string key, string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) { d.TryAdd(key, ""); return; }
            if (!d.TryGetValue(key, out var old) || old.Length == 0) d[key] = name.Trim();
        }
        // Account names: the chart first (full names), then the trial balance and the journal.
        if (set.ChartList is { } list) foreach (var a in list.Accounts) Name(u.Accounts, a.Account, a.Name);
        if (set.ChartIndividual is { } ind)
            foreach (var a in ind.Accounts)
            {
                Name(u.Accounts, a.Account, a.Name);
                if (a.Definition is { Length: > 0 } d) u.Definitions.TryAdd(a.Account, d);
            }
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in set.TrialBalances.SelectMany(t => t.Rows))
        {
            used.Add(r.Account);
            if (!r.IsSubAccount) Name(u.Accounts, r.Account, r.AccountName);
        }
        foreach (var l in set.JournalLines)
        {
            used.Add(l.Account);
            Name(u.Accounts, l.Account, l.AccountName);
            if (l.Quantity is { } q && q != 0) u.WithQuantity.Add(l.Account);
            if (!string.IsNullOrWhiteSpace(l.Unit))
            {
                if (!u.Units.TryGetValue(l.Account, out var units)) u.Units[l.Account] = units = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                units.Add(l.Unit.Trim());
            }
        }
        // Only the accounts with data; the chart lists the whole standard chart.
        foreach (var k in u.Accounts.Keys.Where(k => !used.Contains(k)).ToList()) u.Accounts.Remove(k);
        // Sub-account names: the journal first (full), then the trial balance, then the chart (cut at 20 characters).
        foreach (var l in set.JournalLines.Where(l => l.SubCode is not null)) Name(u.SubAccounts, $"{l.Account}/{l.SubCode}", l.SubName);
        foreach (var r in set.TrialBalances.SelectMany(t => t.SubAccountRows).Where(r => !r.SubCode!.Contains('/')))
            Name(u.SubAccounts, $"{r.Account}/{r.SubCode}", r.SubName);
        if (set.ChartList is { } chart)
            foreach (var s in chart.SubAccounts)
                if (u.SubAccounts.ContainsKey($"{s.Account}/{s.Code}")) Name(u.SubAccounts, $"{s.Account}/{s.Code}", s.Name);
        return u;
    }

    private static readonly Regex CurrencyInName = new(@"\b(USD|GBP|CHF|RON|TRY|RSD|MKD|UAH|PLN|CZK|HUF|SEK|DKK|NOK|JPY|CNY|BGN)\b|щ\.\s*д\.|долар|валут", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex CurrencyCode = new(@"\b(USD|GBP|CHF|RON|TRY|RSD|MKD|UAH|PLN|CZK|HUF|SEK|DKK|NOK|JPY|CNY|BGN)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>The currency an account is kept in, when its name or its units tell (USD, "щ.д." → USD, "валута" → unknown currency).</summary>
    public static (string Currency, bool IsCurrencyAccount) CurrencyOf(string name, IEnumerable<string>? units)
    {
        var code = CurrencyCode.Match(name);
        if (code.Success) return (code.Value.ToUpperInvariant(), true);
        if (Regex.IsMatch(name, @"щ\.\s*д\.|долар", RegexOptions.IgnoreCase)) return ("USD", true);
        if (units is not null)
            foreach (var u in units)
                if (CurrencyCode.Match(u) is { Success: true } m) return (m.Value.ToUpperInvariant(), true);
        return ("", CurrencyInName.IsMatch(name));
    }

    /// <summary>The currency named by a "Мярка" text (USD, EUR …), or null.</summary>
    public static string? UnitCurrency(string? unit, ReferenceData r)
    {
        if (string.IsNullOrWhiteSpace(unit)) return null;
        var u = unit.Trim().Trim('\'').ToUpperInvariant();
        return u.Length == 3 && r.Contains(ListNames.Currencies, u) ? u : null;
    }

    /// <summary>
    /// Accounts whose "Колич." is an amount in a foreign currency. The lines whose "Мярка" names the currency give the
    /// rate of each day; an account is in that currency when most of its "Колич." values follow that rate
    /// (lines with "Колич." = amount are in euro and do not count against it).
    /// </summary>
    public static Dictionary<string, string> DetectCurrencies(SourceSet set, ReferenceData r)
    {
        static DateOnly? Day(JournalLine l) => l.DocDate ?? (l.Posted is { } p ? DateOnly.FromDateTime(p) : null);
        var lines = set.JournalLines.Where(l => l.Quantity is { } q && q != 0 && l.Amount != 0 && Day(l) is not null).ToList();
        var daily = new Dictionary<string, SortedDictionary<DateOnly, decimal>>(StringComparer.Ordinal);
        foreach (var g in lines.Select(l => (Cur: UnitCurrency(l.Unit, r), Line: l)).Where(x => x.Cur is not null && x.Cur != "EUR")
                     .GroupBy(x => (x.Cur!, Day(x.Line)!.Value)))
        {
            var values = g.Select(x => Math.Abs(x.Line.Amount / x.Line.Quantity!.Value)).OrderBy(v => v).ToList();
            if (!daily.TryGetValue(g.Key.Item1, out var byDay)) daily[g.Key.Item1] = byDay = new SortedDictionary<DateOnly, decimal>();
            byDay[g.Key.Item2] = values[values.Count / 2];
        }
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (daily.Count == 0) return result;
        foreach (var g in lines.GroupBy(l => l.Account))
            foreach (var (currency, byDay) in daily)
            {
                int total = 0, hits = 0;
                foreach (var l in g)
                {
                    var ratio = Math.Abs(l.Amount / l.Quantity!.Value);
                    if (Math.Abs(ratio - 1m) < 0.0001m) continue; // a euro line on a mixed account
                    var day = Day(l)!.Value;
                    var near = byDay.Where(d => Math.Abs(d.Key.DayNumber - day.DayNumber) <= 5).OrderBy(d => Math.Abs(d.Key.DayNumber - day.DayNumber)).Select(d => (decimal?)d.Value).FirstOrDefault();
                    if (near is not { } rate || rate == 0) continue;
                    total++;
                    if (Math.Abs(ratio - rate) / rate <= 0.02m) hits++;
                }
                if (total >= 3 && hits >= total * 0.6m)
                {
                    result[g.Key] = currency;
                    break;
                }
            }
        return result;
    }

    // ------------------------------------------------------------------ account suggestions

    /// <summary>True when a stored row may be replaced by a newer suggestion: made automatically and never touched by the user.</summary>
    public static bool IsUntouched(AccountMap a) => a.Origin == "auto" && !a.Confirmed;

    /// <summary>
    /// A map row for every account (and split sub-account) in use that the client does not have yet, and a fresh
    /// suggestion for stored rows that were made automatically and never touched (only when it differs).
    /// </summary>
    public static List<AccountMap> SuggestAccounts(SourceSet set, ClientData data, ReferenceData r)
    {
        var usage = UsageOf(set);
        var currencies = DetectCurrencies(set, r);
        var result = new List<AccountMap>();
        var options = data.Client.Options;
        var byAccount = data.Accounts.ToDictionary(a => a.Account, StringComparer.Ordinal);
        bool Keep(string account) => byAccount.TryGetValue(account, out var a) && !IsUntouched(a);
        void Offer(AccountMap suggestion)
        {
            if (byAccount.TryGetValue(suggestion.Account, out var old) && Same(old, suggestion)) return;
            result.Add(suggestion);
        }
        foreach (var (account, name) in usage.Accounts.OrderBy(a => a.Key, AccountComparer.Instance))
        {
            AccountMap map;
            if (Keep(account)) map = byAccount[account];
            else
            {
                var (nra, _, _) = SuggestNra(account, name, r);
                var units = usage.Units.GetValueOrDefault(account);
                var (currency, isCurrency) = CurrencyOf(name, units);
                if (currencies.TryGetValue(account, out var detected)) (currency, isCurrency) = (detected, true);
                map = new AccountMap
                {
                    Account = account,
                    Name = name,
                    NraAccount = nra ?? "",
                    AccountType = AccountType(account, usage.Definitions.GetValueOrDefault(account)),
                    Analytics = ClientMaps.DefaultAnalytics(account, options, usage.HasSubAccounts(account)),
                    Currency = currency,
                    QuantityMeaning = isCurrency && usage.WithQuantity.Contains(account) ? "currency" : "",
                    Origin = "auto",
                };
                Offer(map);
            }
            if (map.Analytics != Analytics.Split) continue;
            foreach (var (sub, subName) in usage.SubAccounts.Where(s => s.Key.StartsWith(account + "/", StringComparison.Ordinal)))
            {
                if (Keep(sub) || result.Any(x => x.Account == sub)) continue;
                var (nra, _, _) = IsFiveDigitGroup(account) ? SuggestNra(account, subName, r) : (map.NraAccount, "", "");
                // A sub-account name without a keyword keeps the parent's choice when the parent had one.
                if (IsFiveDigitGroup(account) && nra == FiveDigitGroups[account[..3]].Fallback && map.NraAccount.Length > 0) nra = map.NraAccount;
                Offer(new AccountMap
                {
                    Account = sub,
                    Name = subName,
                    NraAccount = nra ?? map.NraAccount,
                    AccountType = map.AccountType,
                    Analytics = Analytics.None,
                    Currency = map.Currency,
                    QuantityMeaning = map.QuantityMeaning,
                    Origin = "auto",
                });
            }
        }
        return result;
    }

    private static bool Same(AccountMap a, AccountMap b) =>
        a.Name == b.Name && a.NraAccount == b.NraAccount && a.AccountType == b.AccountType && a.Analytics == b.Analytics &&
        a.Currency == b.Currency && a.QuantityMeaning == b.QuantityMeaning;

    // ------------------------------------------------------------------ parties

    /// <summary>What a party ID printed in a report says about the party.</summary>
    public sealed record IdFacts(string Registration, string Vat, string Country, string InternalCode, bool IsPlaceholder);

    /// <summary>
    /// Reads a party ID as printed: BG + EIK (VAT registered), a bare EIK / EGN, a foreign VAT number, or the
    /// program's placeholder 999999999999999 + its own party number.
    /// </summary>
    public static IdFacts? ReadId(string? raw, ReferenceData r)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var v = raw.Trim().Replace(" ", "").ToUpperInvariant();
        if (v.StartsWith(VatLedgerParser.PseudoIdPrefix, StringComparison.Ordinal))
            return new IdFacts("", "", "", v[VatLedgerParser.PseudoIdPrefix.Length..].TrimStart('0'), true);
        if (v.All(char.IsAsciiDigit))
        {
            // 1111111111, 0000000000, 000000000 … identify nobody, although some of them pass the EIK or LNC checksum.
            if (v.Distinct().Count() == 1) return new IdFacts("", "", "", "", true);
            if (Eik.IsValid(v) || (v.Length == 10 && (Egn.IsValid(v) || Egn.IsValidLnc(v)))) return new IdFacts(v, "", "BG", "", false);
            return new IdFacts(v, "", "", "", false);
        }
        if (v.Length > 2 && char.IsAsciiLetter(v[0]) && char.IsAsciiLetter(v[1]))
        {
            if (v[2..].All(char.IsAsciiDigit) && v[2..].Distinct().Count() == 1) return new IdFacts("", "", "", "", true); // BG000000000

            var prefix = v[..2];
            var country = prefix == "EL" ? "GR" : prefix;
            var known = r.Contains(ListNames.Countries, country);
            if (prefix == "BG")
                return new IdFacts(v[2..], v, "BG", "", false);
            return new IdFacts(known ? v[2..] : v, v, known ? country : "", "", false);
        }
        return new IdFacts(v, "", "", "", false);
    }

    /// <summary>Fills the identification of a party from what an ID says, without touching what is already filled.</summary>
    public static bool Apply(PartyRecord p, IdFacts f)
    {
        var changed = false;
        void Set(Func<string> get, Action<string> set, string value)
        {
            if (value.Length == 0 || get().Length > 0) return;
            set(value);
            changed = true;
        }
        Set(() => p.Registration, v => { p.Registration = v; p.RegistrationSource = PartySources.Reports; }, f.Registration);
        Set(() => p.Vat, v => { p.Vat = v; p.VatSource = PartySources.Reports; }, f.Vat);
        Set(() => p.Country, v => { p.Country = v; if (p.AddressSource.Length == 0) p.AddressSource = PartySources.Reports; }, f.Country);
        Set(() => p.InternalCode, v => p.InternalCode = v, f.InternalCode);
        return changed;
    }

    public sealed class LearnResult
    {
        public int NewAccounts { get; set; }
        public int NewParties { get; set; }
        public int UpdatedParties { get; set; }
        public int NewKeys { get; set; }
        public List<string> Ibans { get; } = new();
    }

    /// <summary>
    /// Stores the suggestions of an import: new accounts, new parties and the keys that link the reports to them.
    /// Confirmed rows are not changed; a party only gets identification it did not have.
    /// </summary>
    public static LearnResult Learn(ClientDb db, long clientId, SourceSet set, ReferenceData r)
    {
        var result = new LearnResult();
        var data = db.Load(clientId);
        var accounts = SuggestAccounts(set, data, r);
        if (accounts.Count > 0) db.SaveAccounts(clientId, accounts);
        result.NewAccounts = accounts.Count;

        data = db.Load(clientId);
        var maps = new ClientMaps(data);
        var parties = data.Parties.ToDictionary(p => p.Id);
        var keys = data.PartyKeys.ToDictionary(k => (k.Kind, k.Key), k => k.PartyId);
        var newParties = new List<PartyRecord>();
        var pendingKeys = new List<(string Kind, string Key, PartyRecord Party)>();
        var changed = new HashSet<PartyRecord>();

        PartyRecord? Find(string kind, string? key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (keys.TryGetValue((kind, key), out var id) && parties.TryGetValue(id, out var p)) return p;
            return pendingKeys.FirstOrDefault(k => k.Kind == kind && k.Key == key).Party;
        }
        void Link(string kind, string? key, PartyRecord p)
        {
            if (string.IsNullOrEmpty(key) || Find(kind, key) is not null) return;
            pendingKeys.Add((kind, key, p));
        }
        PartyRecord New(string name)
        {
            var p = new PartyRecord { Name = name.Trim() };
            newParties.Add(p);
            return p;
        }

        // 1. Sub-accounts of the customer / supplier accounts.
        var usage = UsageOf(set);
        // The article's party ID belongs to a sub-account only when the article touches no other party sub-account (offsets have two).
        var idsBySub = set.Articles.Where(a => a.PartyIdForm == PartyIdForm.Text && a.PartyId is not null)
            .Select(a => (Id: PartyKinds.IdKey(a.PartyId)!, Subs: a.Lines.Where(l => l.SubCode is not null && maps.IsPartyAccount(l.Account))
                .Select(l => $"{l.Account}/{l.SubCode}").Distinct().ToList()))
            .Where(x => x.Subs.Count == 1)
            .GroupBy(x => x.Subs[0]).ToDictionary(g => g.Key, g => g.GroupBy(x => x.Id).OrderByDescending(x => x.Count()).First().Key, StringComparer.Ordinal);
        foreach (var (sub, name) in usage.SubAccounts.OrderBy(s => s.Key, AccountComparer.Instance))
        {
            var account = sub[..sub.IndexOf('/')];
            if (!maps.IsPartyAccount(account) || Find(PartyKinds.Sub, sub) is not null) continue;
            var rawId = idsBySub.GetValueOrDefault(sub);
            var facts = ReadId(rawId, r);
            var nameKey = SourceText.NameKey(name);
            var party = (facts is { IsPlaceholder: false } ? Find(PartyKinds.Id, rawId) : null)
                        ?? (nameKey.Length > 0 ? Find(PartyKinds.Name, nameKey) : null)
                        ?? New(name.Length > 0 ? name : sub);
            if (facts is not null && !party.Confirmed && Apply(party, facts) && party.Id != 0) changed.Add(party);
            Link(PartyKinds.Sub, sub, party);
            if (facts is { IsPlaceholder: false }) Link(PartyKinds.Id, rawId, party);
            if (nameKey.Length > 0) Link(PartyKinds.Name, nameKey, party);
        }

        // 2. Parties of the VAT ledgers (IDs, placeholder IDs and names).
        foreach (var row in set.SalesLedgers.Concat(set.PurchaseLedgers).SelectMany(l => l.Rows))
        {
            if (string.IsNullOrWhiteSpace(row.PartyName) && string.IsNullOrWhiteSpace(row.PartyId)) continue;
            var rawId = PartyKinds.IdKey(row.PartyId);
            var facts = ReadId(rawId, r);
            // "1111111111" and a bare 999…9 do not identify anybody; 999…9 + the program's party number does.
            if (facts is { IsPlaceholder: true, InternalCode.Length: 0 }) rawId = null;
            var nameKey = SourceText.NameKey(row.PartyName);
            var party = Find(PartyKinds.Id, rawId) ?? (nameKey.Length > 0 ? Find(PartyKinds.Name, nameKey) : null) ?? New(row.PartyName ?? rawId ?? "?");
            if (facts is not null && !party.Confirmed && Apply(party, facts) && party.Id != 0) changed.Add(party);
            Link(PartyKinds.Id, rawId, party);
            if (nameKey.Length > 0) Link(PartyKinds.Name, nameKey, party);
        }

        // 3. Text IDs of journal articles that are not on a party sub-account (e.g. cash sales).
        foreach (var a in set.Articles.Where(a => a.PartyIdForm == PartyIdForm.Text && a.PartyId is not null && a.PartyName is not null))
        {
            var rawId = PartyKinds.IdKey(a.PartyId)!;
            if (Find(PartyKinds.Id, rawId) is not null) continue;
            var facts = ReadId(rawId, r);
            if (facts is null || facts.IsPlaceholder) continue;
            var nameKey = SourceText.NameKey(a.PartyName);
            var party = (nameKey.Length > 0 ? Find(PartyKinds.Name, nameKey) : null) ?? New(a.PartyName!);
            if (!party.Confirmed && Apply(party, facts) && party.Id != 0) changed.Add(party);
            Link(PartyKinds.Id, rawId, party);
            if (nameKey.Length > 0) Link(PartyKinds.Name, nameKey, party);
        }

        db.SaveParties(clientId, newParties, PartySources.Reports);
        if (changed.Count > 0) db.SaveParties(clientId, changed, PartySources.Reports);
        db.SetPartyKeys(clientId, pendingKeys.Select(k => new PartyKey(k.Kind, k.Key, k.Party.Id)));
        result.NewParties = newParties.Count;
        result.UpdatedParties = changed.Count;
        result.NewKeys = pendingKeys.Count;
        result.Ibans.AddRange(Ibans(set, r));
        return result;
    }

    // ------------------------------------------------------------------ bank accounts

    /// <summary>Valid IBANs in the names of the cash and bank accounts (they are often named after their IBAN), each once.</summary>
    public static List<string> Ibans(SourceSet set, ReferenceData? reference = null) =>
        IbansInNames(set, reference).Where(x => x.Iban.IsValid).Select(x => x.Iban.Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>
    /// The IBANs in the names of the cash and bank accounts and sub-accounts (group 50: a supplier's IBAN in a party
    /// sub-account is not the company's), from the chart, the trial balance and the journal; glued to a currency or
    /// spaced irregularly too (<see cref="Iban.Find"/>). Those that fail the check are included, with IsValid false.
    /// </summary>
    public static List<(string Account, string Name, string SourceRef, IbanMatch Iban)> IbansInNames(SourceSet set, ReferenceData? reference = null)
    {
        var r = reference ?? ReferenceData.Current;
        int? Length(string country) => r.Find(ListNames.IbanFormats, country)?.Number is { } n and > 0 ? n : null;
        static string Key(string account, string? sub) => sub is null ? account : $"{account}/{sub}";
        var names = new List<(string Account, string Name, string SourceRef)>();
        foreach (var c in set.Charts)
        {
            names.AddRange(c.Accounts.Select(a => (a.Account, a.Name, a.SourceRef)));
            names.AddRange(c.SubAccounts.Select(s => (Key(s.Account, s.Code), s.Name, s.SourceRef)));
        }
        names.AddRange(set.TrialBalances.SelectMany(t => t.Rows).Select(row => (Key(row.Account, row.SubCode), row.SubName ?? row.AccountName, row.SourceRef)));
        names.AddRange(set.JournalLines.Select(l => (Key(l.Account, l.SubCode), l.SubName ?? l.AccountName ?? "", l.SourceRef)));
        var result = new List<(string, string, string, IbanMatch)>();
        var seen = new HashSet<(string, string)>();
        foreach (var (account, name, at) in names)
        {
            if (!account.StartsWith("50", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(name) || !seen.Add((account, name))) continue;
            foreach (var m in Iban.Find(name, Length)) result.Add((account, name, at, m));
        }
        return result;
    }
}
