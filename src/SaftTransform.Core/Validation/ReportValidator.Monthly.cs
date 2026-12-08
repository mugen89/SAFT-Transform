using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;

namespace SaftTransform.Core.Validation;

public static partial class ReportValidator
{
    private sealed partial class Run
    {
        private readonly Dictionary<string, GeneralLedgerAccount> _chart = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (decimal Dr, decimal Cr, int Lines, int Prior)> _turnover = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(string Party, string Account), (decimal Dr, decimal Cr)> _customerTurnover = new();
        private readonly Dictionary<(string Party, string Account), (decimal Dr, decimal Cr)> _supplierTurnover = new();

        // ------------------------------------------------------------------ chart of accounts

        private void Accounts()
        {
            const string S = "Accounts";
            var accounts = _f.MasterFiles.GeneralLedgerAccounts.Where(a => !IsPlaceholder(a.SourceRef)).ToList();
            if (accounts.Count == 0)
                Error("GLA-EMPTY", $"Сметкопланът е празен (лист „{SheetName(S)}“).", $"The chart of accounts is empty (sheet '{SheetName(S)}').", SheetName(S));
            foreach (var a in accounts)
            {
                var s = a.SourceRef;
                if (Required(a.TaxpayerAccountID, s, S, "TaxpayerAccountID"))
                {
                    var id = a.TaxpayerAccountID!.Trim();
                    if (id.Length > 35)
                        Error("GLA-LEN", $"Номерът на сметката „{id}“ е {id.Length} знака — НАП допуска най-много 35 (ЧЗВ, MF.GLA.4).",
                            $"Account number '{id}' has {id.Length} characters — the NRA allows at most 35 (FAQ, MF.GLA.4).", At(s, "TaxpayerAccountID"), "TaxpayerAccountID", id);
                    if (_chart.TryGetValue(id, out var first))
                    {
                        if (!string.Equals(first.AccountID?.Trim(), a.AccountID?.Trim(), StringComparison.OrdinalIgnoreCase))
                            Error("GLA-MAP", $"Сметка „{id}“ е съпоставена с повече от една сметка на НАП ({first.AccountID} и {a.AccountID}) — това не се допуска; разделете я на отделни аналитични сметки (ЧЗВ).",
                                $"Account '{id}' is mapped to more than one NRA account ({first.AccountID} and {a.AccountID}) — not allowed; split it into separate analytic accounts (FAQ).",
                                At(s, "AccountID"), "AccountID", a.AccountID);
                        else
                            Error("GLA-DUP", $"Сметка „{id}“ е въведена повече от веднъж.", $"Account '{id}' is entered more than once.", At(s, "TaxpayerAccountID"), "TaxpayerAccountID", id);
                    }
                    else _chart[id] = a;
                }
                Account(a.AccountID, s, S, "AccountID");
                Required(a.AccountDescription, s, S, "AccountDescription");
                if (Required(a.AccountType, s, S, "AccountType") && a.AccountType!.Trim() is not ("Active" or "Passive" or "Bifunctional"))
                    Error("GLA-TYPE", "Вид на сметката: Active (активна), Passive (пасивна) или Bifunctional (активно-пасивна).",
                        "Account type: Active, Passive or Bifunctional.", At(s, "AccountType"), "AccountType", a.AccountType);
            }
        }

        /// <summary>Opening balance + GL turnover = closing balance for every account (FAQ p.30).</summary>
        private void ReconcileAccounts()
        {
            foreach (var (id, a) in _chart)
            {
                var open = (a.OpeningDebitBalance ?? 0m) - (a.OpeningCreditBalance ?? 0m);
                var close = (a.ClosingDebitBalance ?? 0m) - (a.ClosingCreditBalance ?? 0m);
                var t = _turnover.GetValueOrDefault(id);
                var calc = open + t.Dr - t.Cr;
                var diff = calc - close;
                if (Math.Abs(diff) > _o.Tolerance)
                {
                    var priorBg = t.Prior > 0 ? $" {t.Prior} от редовете са за предходни периоди." : "";
                    var priorEn = t.Prior > 0 ? $" {t.Prior} of the lines belong to earlier periods." : "";
                    Error("GLA-RECON",
                        $"Сметка {id}: начално салдо {F(open)} + оборот Дт {F(t.Dr)} − оборот Кт {F(t.Cr)} = {F(calc)}, а крайното салдо е {F(close)} (разлика {F(diff)}).{priorBg}",
                        $"Account {id}: opening balance {F(open)} + debit turnover {F(t.Dr)} − credit turnover {F(t.Cr)} = {F(calc)}, but the closing balance is {F(close)} (difference {F(diff)}).{priorEn}",
                        At(a.SourceRef, a.ClosingCreditBalance is not null ? "ClosingCreditBalance" : "ClosingDebitBalance"), "ClosingDebitBalance", F(close));
                }
                if (open == 0 && close == 0 && t.Lines == 0)
                    Info("GLA-UNUSED", $"Сметка {id} няма салдо и обороти — подават се само сметки със салдо или обороти (ЧЗВ).",
                        $"Account {id} has no balance and no turnover — only accounts with a balance or turnover are reported (FAQ).", At(a.SourceRef, "TaxpayerAccountID"), "TaxpayerAccountID", id);
            }
        }

        // ------------------------------------------------------------------ customers and suppliers

        private void Parties()
        {
            foreach (var c in _f.MasterFiles.Customers)
            {
                if (IsPlaceholder(c.SourceRef)) continue;
                PartyRecord("Customers", "CustomerID", c.CustomerID, c.Company, c.AccountID, c.SelfBillingIndicator, c.SourceRef, _customers);
            }
            foreach (var s in _f.MasterFiles.Suppliers)
            {
                if (IsPlaceholder(s.SourceRef)) continue;
                PartyRecord("Suppliers", "SupplierID", s.SupplierID, s.Company, s.AccountID, s.SelfBillingIndicator, s.SourceRef, _suppliers);
            }
        }

        private void PartyRecord(string sheetKey, string idKey, string? id, CompanyInfo company, string? accountId, string? selfBilling, string? s, HashSet<string> ids)
        {
            if (Required(id, s, sheetKey, idKey))
            {
                Party(id, s, sheetKey, idKey, null, sheetKey);
                ids.Add(id!.Trim());
                PartyMatchesRegistration(id, company, s, idKey);
            }
            CompanyInfo(company, s, sheetKey);
            Account(accountId, s, sheetKey, "AccountID");
            if (!Blank(selfBilling) && selfBilling!.Trim() is not ("Y" or "N"))
                Error("PARTY-SB", "Самофактуриране: Y или N.", "Self-billing: Y or N.", At(s, "SelfBillingIndicator"), "SelfBillingIndicator", selfBilling);
        }

        /// <summary>Customer/supplier balances against the GL lines that carry the party (warning: GL data may be aggregated).</summary>
        private void PartyBalances()
        {
            Reconcile(_f.MasterFiles.Customers.Where(c => !IsPlaceholder(c.SourceRef))
                    .Select(c => (c.CustomerID, c.AccountID, c.OpeningDebitBalance, c.OpeningCreditBalance, c.ClosingDebitBalance, c.ClosingCreditBalance, c.SourceRef)),
                _customerTurnover, "Клиент", "Customer");
            Reconcile(_f.MasterFiles.Suppliers.Where(c => !IsPlaceholder(c.SourceRef))
                    .Select(c => (c.SupplierID, c.AccountID, c.OpeningDebitBalance, c.OpeningCreditBalance, c.ClosingDebitBalance, c.ClosingCreditBalance, c.SourceRef)),
                _supplierTurnover, "Доставчик", "Supplier");
        }

        private void Reconcile(IEnumerable<(string? Id, string? Account, decimal? OD, decimal? OC, decimal? CD, decimal? CC, string? Src)> parties,
            Dictionary<(string, string), (decimal Dr, decimal Cr)> turnover, string kindBg, string kindEn)
        {
            foreach (var g in parties.Where(p => !Blank(p.Id) && !Blank(p.Account))
                         .GroupBy(p => (p.Id!.Trim().ToUpperInvariant(), p.Account!.Trim())))
            {
                var open = g.Sum(p => (p.OD ?? 0m) - (p.OC ?? 0m));
                var close = g.Sum(p => (p.CD ?? 0m) - (p.CC ?? 0m));
                var t = turnover.GetValueOrDefault(g.Key);
                var calc = open + t.Dr - t.Cr;
                if (Math.Abs(calc - close) <= _o.Tolerance) continue;
                var first = g.First();
                Warn("PARTY-RECON",
                    $"{kindBg} {first.Id}, сметка {g.Key.Item2}: начално салдо {F(open)} + обороти по ГК Дт {F(t.Dr)} − Кт {F(t.Cr)} = {F(calc)}, а крайното салдо е {F(close)}.",
                    $"{kindEn} {first.Id}, account {g.Key.Item2}: opening balance {F(open)} + GL turnover Dr {F(t.Dr)} − Cr {F(t.Cr)} = {F(calc)}, but the closing balance is {F(close)}.",
                    At(first.Src, "ClosingDebitBalance"), "ClosingDebitBalance", F(close));
            }
        }

        private static void Accumulate(Dictionary<(string, string), (decimal Dr, decimal Cr)> d, string party, string account, decimal dr, decimal cr)
        {
            var key = (party.Trim().ToUpperInvariant(), account.Trim());
            var v = d.GetValueOrDefault(key);
            d[key] = (v.Dr + dr, v.Cr + cr);
        }

        // ------------------------------------------------------------------ general ledger

        private void GeneralLedger()
        {
            const string S = "GeneralLedger";
            var gl = _f.GeneralLedgerEntries;
            var real = gl.AllTransactions.Where(t => !IsPlaceholder(t.SourceRef)).ToList();
            foreach (var t in real)
            {
                var s = t.SourceRef;
                if (Required(t.TransactionID, s, S, "TransactionID") && !_glTx.Add(t.TransactionID!.Trim()))
                    Error("GL-TX-DUP", $"Номерът на статията „{t.TransactionID}“ се повтаря — трябва да е уникален във файла.",
                        $"Transaction ID '{t.TransactionID}' is repeated — it must be unique in the file.", At(s, "TransactionID"), "TransactionID", t.TransactionID);
                RequiredValue(t.TransactionDate, s, S, "TransactionDate");
                RequiredValue(t.SystemEntryDate, s, S, "SystemEntryDate");
                RequiredValue(t.GLPostingDate, s, S, "GLPostingDate");
                Required(t.Description, s, S, "TransactionDescription");
                if (RequiredValue(t.Period, s, S, "Period") && t.Period is < 1 or > 12)
                    Error("GL-PERIOD", "Период (месец): от 1 до 12.", "Period (month): 1 to 12.", At(s, "Period"), "Period", t.Period?.ToString());
                RequiredValue(t.PeriodYear, s, S, "PeriodYear");

                var prior = false;
                if (t.Period is { } p and >= 1 and <= 12 && t.PeriodYear is { } y and > 0 and < 10000)
                {
                    if (t.GLPostingDate is { } pd && (pd.Month != p || pd.Year != y))
                        Warn("GL-PERIOD-DATE", $"Период {p:00}.{y} не съответства на датата на осчетоводяване {pd:dd.MM.yyyy} — периодът е месецът, за който се отнася осчетоводяването (ЧЗВ).",
                            $"Period {p:00}.{y} does not match the GL posting date {pd:dd.MM.yyyy} — the period is the month the posting relates to (FAQ).", At(s, "Period"), "Period");
                    if (_start is { } fs && _end is { } fe)
                    {
                        var first = new DateOnly((int)y, (int)p, 1);
                        if (first > fe || first.AddMonths(1) <= fs)
                        {
                            prior = true;
                            Warn("GL-PRIOR", $"Статията е за друг период ({p:00}.{y}) — проверете дали трябва да е в този файл.",
                                $"The entry belongs to another period ({p:00}.{y}) — check whether it belongs in this file.", At(s, "Period"), "Period");
                        }
                    }
                }
                if (t.SystemEntryDate is { } sys && _f.Header.AuditFileDateCreated is { } created && sys > created)
                    Warn("GL-SYSDATE", "Датата на въвеждане в системата е след датата на създаване на файла.", "The system entry date is after the file creation date.",
                        At(s, "SystemEntryDate"), "SystemEntryDate");
                Party(t.CustomerID, s, S, "TransactionCustomerID", _customers, "Customers");
                Party(t.SupplierID, s, S, "TransactionSupplierID", _suppliers, "Suppliers");
                PartyPair(t.CustomerID, t.SupplierID, s, "TransactionSupplierID");

                if (t.Lines.Count == 0)
                {
                    Error("GL-NOLINES", "Статията няма редове.", "The entry has no lines.", At(s, "RecordID"), "RecordID");
                    continue;
                }
                var records = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long? lastNumber = null;
                var orderWarned = false;
                decimal dr = 0, cr = 0;
                bool has455 = false, has456 = false, has600 = false, has700 = false;
                foreach (var l in t.Lines)
                {
                    var ls = l.SourceRef;
                    if (Required(l.RecordID, ls, S, "RecordID"))
                    {
                        var rid = l.RecordID!.Trim();
                        if (!records.Add(rid))
                            Error("GL-REC-DUP", $"Номер на ред „{rid}“ се повтаря в статия {t.TransactionID}.", $"Line number '{rid}' is repeated in entry {t.TransactionID}.",
                                At(ls, "RecordID"), "RecordID", rid);
                        if (long.TryParse(rid, out var n))
                        {
                            if (lastNumber is { } last && n <= last && !orderWarned)
                            {
                                Warn("GL-REC-ORDER", "Номерата на редовете в статията трябва да са във възходящ ред (1, 2, 3 …).",
                                    "Line numbers within an entry must be ascending (1, 2, 3 …).", At(ls, "RecordID"), "RecordID", rid);
                                orderWarned = true;
                            }
                            lastNumber = n;
                        }
                    }
                    var accountOk = Account(l.AccountID, ls, S, "AccountID");
                    string? key = null;
                    if (Required(l.TaxpayerAccountID, ls, S, "TaxpayerAccountID"))
                    {
                        key = l.TaxpayerAccountID!.Trim();
                        if (_chart.TryGetValue(key, out var acc))
                        {
                            if (accountOk && !string.Equals(acc.AccountID?.Trim(), l.AccountID!.Trim(), StringComparison.OrdinalIgnoreCase))
                                Error("GL-ACC-MAP", $"Сметка {key} е съпоставена в сметкоплана със {acc.AccountID}, а в реда е посочена {l.AccountID}.",
                                    $"Account {key} is mapped to {acc.AccountID} in the chart of accounts, but the line gives {l.AccountID}.", At(ls, "AccountID"), "AccountID", l.AccountID);
                        }
                        else if (_chart.Count > 0)
                            Error("GL-ACC-CHART", $"Сметка „{key}“ липсва в лист „{SheetName("Accounts")}“.", $"Account '{key}' is missing from the '{SheetName("Accounts")}' sheet.",
                                At(ls, "TaxpayerAccountID"), "TaxpayerAccountID", key);
                    }
                    Party(l.CustomerID, ls, S, "CustomerID", _customers, "Customers");
                    Party(l.SupplierID, ls, S, "SupplierID", _suppliers, "Suppliers");
                    PartyPair(l.CustomerID, l.SupplierID, ls, "SupplierID");
                    if (IsReal(l.CustomerID) && IsReal(l.SupplierID))
                        Warn("GL-2PARTIES", "В реда са посочени и клиент, и доставчик — посочва се контрагентът по сметката на реда, а в другото поле „0“.",
                            "The line gives both a customer and a supplier — give the party of the line's account and \"0\" in the other field.", At(ls, "SupplierID"), "SupplierID");
                    Required(l.Description, ls, S, "Description");

                    var hasDr = l.DebitAmount?.Value is not null;
                    var hasCr = l.CreditAmount?.Value is not null;
                    if (hasDr == hasCr)
                        Error("GL-DC", "Всеки ред има или сума по дебит, или сума по кредит — точно едно от двете.", "Each line has either a debit or a credit amount — exactly one of them.",
                            At(ls, "DebitAmount"), "DebitAmount");
                    if (hasDr) Money(l.DebitAmount!, ls, "DebitAmount");
                    else if (hasCr) Money(l.CreditAmount!, ls, "CreditAmount");
                    var d = l.DebitAmount?.Value ?? 0m;
                    var c = l.CreditAmount?.Value ?? 0m;
                    dr += d;
                    cr += c;
                    if (key is not null)
                    {
                        var tv = _turnover.GetValueOrDefault(key);
                        _turnover[key] = (tv.Dr + d, tv.Cr + c, tv.Lines + 1, tv.Prior + (prior ? 1 : 0));
                    }
                    if (accountOk)
                    {
                        var acc = l.AccountID!.Trim();
                        if (IsReal(l.CustomerID)) Accumulate(_customerTurnover, l.CustomerID!, acc, d, c);
                        if (IsReal(l.SupplierID)) Accumulate(_supplierTurnover, l.SupplierID!, acc, d, c);
                        if (acc.StartsWith("455", StringComparison.Ordinal) && c != 0) has455 = true;
                        if (acc.StartsWith("456", StringComparison.Ordinal) && c != 0) has456 = true;
                    }

                    if (l.TaxInformation.Count == 0)
                        Error("TAX-EMPTY", "Липсва данъчна информация — когато не е приложимо, посочете 000 / 000000 (ЧЗВ IV.2.3).",
                            "Tax information is missing — use 000 / 000000 when not applicable (FAQ IV.2.3).", At(ls, "TaxCode"), "TaxCode");
                    foreach (var ti in l.TaxInformation)
                    {
                        Tax(ti, ls, S, null, null);
                        if (ti.TaxType?.Trim() == "600") has600 = true;
                        if (ti.TaxType?.Trim() == "700") has700 = true;
                    }
                }
                if (Math.Abs(dr - cr) > _o.Tolerance)
                    Error("GL-BALANCE", $"Статия {t.TransactionID} не е балансирана: дебит {F(dr)} ≠ кредит {F(cr)} (разлика {F(dr - cr)}).",
                        $"Entry {t.TransactionID} is not balanced: debit {F(dr)} ≠ credit {F(cr)} (difference {F(dr - cr)}).", At(s, "TransactionID"), "TransactionID", t.TransactionID);
                if (has456 && !has600)
                    Warn("GL-TAX600", "Статията начислява данък върху разходите (сметка 456), но няма код от вид данък 600 — кодът се посочва на реда на разхода (ЧЗВ).",
                        "The entry accrues expense tax (account 456) but has no tax type 600 code — the code goes on the expense line (FAQ).", At(s, "TaxCode"), "TaxCode");
                if (has455 && !has700)
                    Warn("GL-TAX700", "Статията начислява данък при източника (сметка 455), но няма код от вид данък 700 (ЧЗВ).",
                        "The entry accrues withholding tax (account 455) but has no tax type 700 code (FAQ).", At(s, "TaxCode"), "TaxCode");
            }

            if (real.Count > 0 && real.Count == gl.AllTransactions.Count())
                Declared(SheetName(S), gl.Declared, Totals.ForGeneralLedger(gl), SheetName(S));
            ReconcileAccounts();
        }

        /// <summary>Control totals read from an existing XML file must match the content (they are recalculated otherwise).</summary>
        private void Declared(string section, ControlTotals declared, SectionTotals computed, string at)
        {
            if (declared.NumberOfEntries is { } n && n != computed.NumberOfEntries)
                Error("TOT-COUNT", $"{section}: декларираният брой записи {n} ≠ действителния брой {computed.NumberOfEntries}.",
                    $"{section}: the declared number of entries {n} ≠ the actual number {computed.NumberOfEntries}.", at);
            if (declared.TotalDebit is { } d && Math.Abs(d - computed.TotalDebit) > _o.Tolerance)
                Error("TOT-DEBIT", $"{section}: декларираната обща сума по дебит {F(d)} ≠ сбора на редовете {F(computed.TotalDebit)}.",
                    $"{section}: the declared total debit {F(d)} ≠ the sum of the lines {F(computed.TotalDebit)}.", at);
            if (declared.TotalCredit is { } c && Math.Abs(c - computed.TotalCredit) > _o.Tolerance)
                Error("TOT-CREDIT", $"{section}: декларираната обща сума по кредит {F(c)} ≠ сбора на редовете {F(computed.TotalCredit)}.",
                    $"{section}: the declared total credit {F(c)} ≠ the sum of the lines {F(computed.TotalCredit)}.", at);
        }

        // ------------------------------------------------------------------ sales and purchase invoices

        private void Invoices(bool sales)
        {
            var section = sales ? _f.SourceDocuments.SalesInvoices : _f.SourceDocuments.PurchaseInvoices;
            var H = sales ? "SalesInvoices" : "PurchaseInvoices";
            var Ls = sales ? "SalesInvoiceLines" : "PurchaseInvoiceLines";
            var partyKey = sales ? "CustomerID" : "SupplierID";
            var nameKey = sales ? "CustomerName" : "SupplierName";
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var real = section.Invoices.Where(i => !IsPlaceholder(i.SourceRef)).ToList();

            foreach (var i in real)
            {
                var s = i.SourceRef;
                var party = i.PartyInfo(sales);
                var supplierBlock = i.UsesSupplierInfo(sales);
                Required(i.InvoiceNo, s, H, "InvoiceNo");
                // The party is looked up by its block: a sales protocol that names its supplier is one of the suppliers.
                Party(party?.ID, s, H, partyKey, supplierBlock ? _suppliers : _customers, supplierBlock ? "Suppliers" : "Customers");
                Required(party?.Name, s, H, nameKey);
                if (party is not null)
                {
                    Required(party.BillingAddress.City, s, H, "BillingCity");
                    if (Required(party.BillingAddress.Country, s, H, "BillingCountry")) Country(party.BillingAddress.Country, s, H, "BillingCountry");
                }
                if (!Blank(i.InvoiceNo) && !seen.Add($"{i.InvoiceNo!.Trim()}|{party?.ID?.Trim()}"))
                    Error("INV-DUP", $"Документ № {i.InvoiceNo} ({party?.ID}) е въведен повече от веднъж.", $"Document no. {i.InvoiceNo} ({party?.ID}) is entered more than once.",
                        At(s, "InvoiceNo"), "InvoiceNo", i.InvoiceNo);
                Account(i.AccountID, s, H, "AccountID");
                if (RequiredValue(i.InvoiceDate, s, H, "InvoiceDate") && !InPeriod(i.InvoiceDate))
                    Info("INV-DATE", $"Датата на документа {i.InvoiceDate:dd.MM.yyyy} е извън отчетния период — проверете дали е осчетоводен в този период.",
                        $"The document date {i.InvoiceDate:dd.MM.yyyy} is outside the reporting period — check that it was posted in this period.", At(s, "InvoiceDate"), "InvoiceDate");
                if (Required(i.InvoiceType, s, H, "InvoiceType")) InList(ListNames.InvoiceTypes, i.InvoiceType, s, H, "InvoiceType", "INV-TYPE");
                if (Required(i.SelfBillingIndicator, s, H, "SelfBillingIndicator") && i.SelfBillingIndicator!.Trim() is not ("Y" or "N"))
                    Error("INV-SB", "Самофактуриране: Y (само по чл. 113, ал. 11 ЗДДС) или N.", "Self-billing: Y (only under art. 113(11) VAT Act) or N.",
                        At(s, "SelfBillingIndicator"), "SelfBillingIndicator", i.SelfBillingIndicator);
                if (Required(i.TransactionID, s, H, "TransactionID") && _glTx.Count > 0 && !_glTx.Contains(i.TransactionID!.Trim()))
                    Error("INV-GL", $"Статия „{i.TransactionID}“ не съществува в главната книга — номерът трябва да съвпада с номер на статия (ЧЗВ).",
                        $"Transaction '{i.TransactionID}' does not exist in the general ledger — the number must match an entry (FAQ).", At(s, "TransactionID"), "TransactionID", i.TransactionID);
                if (i.Period is { } per && per is < 1 or > 12)
                    Error("INV-PERIOD", "Период (месец): от 1 до 12.", "Period (month): 1 to 12.", At(s, "Period"), "Period", per.ToString());
                foreach (var st in i.Settlements)
                    if (!Blank(st.PaymentMechanism)) InList(ListNames.PaymentMechanisms, st.PaymentMechanism, s, H, "PaymentMechanism", "INV-MECH");

                if (i.Lines.Count == 0)
                {
                    Error("INV-NOLINES", $"Документ № {i.InvoiceNo} няма редове (лист „{SheetName(Ls)}“).", $"Document no. {i.InvoiceNo} has no lines (sheet '{SheetName(Ls)}').",
                        At(s, "InvoiceNo"), "InvoiceNo", i.InvoiceNo);
                    continue;
                }
                var creditNote = CreditNoteTypes.Contains(i.InvoiceType?.Trim());
                var lineNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                decimal net = 0, shipping = 0;
                foreach (var l in i.Lines)
                {
                    var ls = l.SourceRef;
                    if (!Blank(l.LineNumber) && !lineNumbers.Add(l.LineNumber!.Trim()))
                        Error("INVL-DUP", $"Номер на ред „{l.LineNumber}“ се повтаря в документ № {i.InvoiceNo}.", $"Line number '{l.LineNumber}' is repeated in document no. {i.InvoiceNo}.",
                            At(ls, "LineNumber"), "LineNumber", l.LineNumber);
                    Account(l.AccountID, ls, Ls, "AccountID");
                    if (Required(l.ProductCode, ls, Ls, "ProductCode") && l.ProductCode!.Trim() != "0" && !_products.ContainsKey(l.ProductCode.Trim()))
                        Error("INVL-PRD", $"Продукт „{l.ProductCode}“ липсва в лист „{SheetName("Products")}“ — въведете го там или използвайте „0“ за разходи и ДМА, които не са запаси (ЧЗВ).",
                            $"Product '{l.ProductCode}' is missing from the '{SheetName("Products")}' sheet — add it there or use \"0\" for expenses and fixed assets that are not stock (FAQ).",
                            At(ls, "ProductCode"), "ProductCode", l.ProductCode);
                    RequiredValue(l.Quantity, ls, Ls, "Quantity");
                    RequiredValue(l.UnitPrice, ls, Ls, "UnitPrice");
                    RequiredValue(l.TaxPointDate, ls, Ls, "TaxPointDate");
                    Required(l.Description, ls, Ls, "Description");
                    if (l.InvoiceLineAmount?.Value is null) RequiredValue((decimal?)null, ls, Ls, "InvoiceLineAmount");
                    else Money(l.InvoiceLineAmount, ls, "InvoiceLineAmount");
                    var amount = l.InvoiceLineAmount?.Value ?? 0m;
                    net += amount;
                    shipping += l.ShippingCostsAmount?.Value ?? 0m;
                    if (Required(l.DebitCreditIndicator, ls, Ls, "DebitCreditIndicator"))
                    {
                        var dc = l.DebitCreditIndicator!.Trim().ToUpperInvariant();
                        if (dc is not ("D" or "C"))
                            Error("INVL-DC", "Индикатор дебит/кредит: D или C.", "Debit/credit indicator: D or C.", At(ls, "DebitCreditIndicator"), "DebitCreditIndicator", dc);
                        else if (dc == "C" && amount < 0)
                            Error("INVL-DC-NEG", "Индикатор C се използва само при намаление с положителна сума; при отрицателна сума се посочва D (ЧЗВ).",
                                "Indicator C is used only for a decrease shown as a positive amount; a negative amount uses D (FAQ).", At(ls, "DebitCreditIndicator"), "DebitCreditIndicator", dc);
                        else if (creditNote && dc == "D" && amount > 0)
                            Warn("INVL-DC-CN", "Кредитно известие с положителна сума и индикатор D — намалението с положителна сума се отбелязва с C (или с отрицателна сума и D).",
                                "Credit note with a positive amount and indicator D — a decrease shown as a positive amount uses C (or a negative amount with D).",
                                At(ls, "DebitCreditIndicator"), "DebitCreditIndicator", dc);
                        else if (!creditNote && dc == "C")
                            Info("INVL-DC-C", "Ред с индикатор C (намаление) в документ, който не е кредитно известие — проверете.",
                                "A line with indicator C (decrease) in a document that is not a credit note — please check.", At(ls, "DebitCreditIndicator"), "DebitCreditIndicator", dc);
                    }
                    if (l.UnitPrice is { } up && l.Quantity is { } q && q != 0 && l.InvoiceLineAmount?.Value is { } v)
                    {
                        var expected = Math.Round(Math.Abs(q * up), 2, MidpointRounding.AwayFromZero);
                        if (Math.Abs(expected - Math.Abs(v)) > Math.Max(0.05m, Math.Abs(v) * 0.01m))
                            Info("INVL-PRICE", $"Количество {Q(q)} × единична цена {F(up)} = {F(expected)}, а стойността на реда е {F(v)}.",
                                $"Quantity {Q(q)} × unit price {F(up)} = {F(expected)}, but the line amount is {F(v)}.", At(ls, "UnitPrice"), "UnitPrice", F(up));
                    }
                    if (l.TaxInformation.Count == 0)
                        Error("TAX-EMPTY", "Липсва данъчна информация (вид данък, код, сума на данъка).", "Tax information is missing (tax type, code, tax amount).",
                            At(ls, "TaxCode"), "TaxCode");
                    foreach (var t in l.TaxInformation) Tax(t, ls, Ls, sales, l.InvoiceLineAmount?.Value);
                }
                if (i.DocumentTotals is { } dt)
                {
                    if (dt.NetTotal is { } nt && Math.Abs(nt - net) > _o.Tolerance)
                        Warn("INV-NET", $"Обща стойност без данъци {F(nt)} ≠ сбора на редовете {F(net)} (ЧЗВ).", $"Net total {F(nt)} ≠ the sum of the lines {F(net)} (FAQ).",
                            At(s, "NetTotal"), "NetTotal", F(nt));
                    if (dt.ShippingCostsAmountTotal is { } sh && Math.Abs(sh - shipping) > _o.Tolerance)
                        Warn("INV-SHIP", $"Общо транспортни разходи {F(sh)} ≠ сбора на редовете {F(shipping)}.", $"Total shipping costs {F(sh)} ≠ the sum of the lines {F(shipping)}.",
                            At(s, "ShippingCostsAmountTotal"), "ShippingCostsAmountTotal", F(sh));
                }
            }

            if (real.Count > 0 && real.Count == section.Invoices.Count)
                Declared(SheetName(H), section.Declared, Totals.ForInvoices(section), SheetName(H));
        }

        // ------------------------------------------------------------------ payments

        private void Payments()
        {
            const string H = "Payments", Ls = "PaymentLines";
            var section = _f.SourceDocuments.Payments;
            var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var real = section.Payments.Where(p => !IsPlaceholder(p.SourceRef)).ToList();
            foreach (var p in real)
            {
                var s = p.SourceRef;
                if (Required(p.PaymentRefNo, s, H, "PaymentRefNo") && !refs.Add(p.PaymentRefNo!.Trim()))
                    Error("PAY-DUP", $"Номерът на плащането „{p.PaymentRefNo}“ се повтаря.", $"Payment reference '{p.PaymentRefNo}' is repeated.", At(s, "PaymentRefNo"), "PaymentRefNo", p.PaymentRefNo);
                if (Required(p.TransactionID, s, H, "TransactionID") && _glTx.Count > 0 && !_glTx.Contains(p.TransactionID!.Trim()))
                    Error("PAY-GL", $"Статия „{p.TransactionID}“ не съществува в главната книга — номерът трябва да съвпада с номер на статия (ЧЗВ).",
                        $"Transaction '{p.TransactionID}' does not exist in the general ledger — the number must match an entry (FAQ).", At(s, "TransactionID"), "TransactionID", p.TransactionID);
                if (RequiredValue(p.TransactionDate, s, H, "TransactionDate") && !InPeriod(p.TransactionDate))
                    Info("PAY-DATE", $"Датата на плащането {p.TransactionDate:dd.MM.yyyy} е извън отчетния период.", $"The payment date {p.TransactionDate:dd.MM.yyyy} is outside the reporting period.",
                        At(s, "TransactionDate"), "TransactionDate");
                if (Required(p.PaymentMethod, s, H, "PaymentMethod")) InList(ListNames.PaymentMethods, p.PaymentMethod, s, H, "PaymentMethod", "PAY-METHOD");
                Required(p.Description, s, H, "Description");
                if (p.Period is { } per && per is < 1 or > 12)
                    Error("PAY-PERIOD", "Период (месец): от 1 до 12.", "Period (month): 1 to 12.", At(s, "Period"), "Period", per.ToString());
                if (p.Settlement?.PaymentMechanism is { } mech && !Blank(mech))
                {
                    var item = _r.Find(ListNames.PaymentMechanisms, mech);
                    if (item is null)
                        InList(ListNames.PaymentMechanisms, mech, s, H, "PaymentMechanism", "PAY-MECH");
                    else if (item.Group is { } group && !Blank(p.PaymentMethod) && !string.Equals(group, p.PaymentMethod!.Trim(), StringComparison.Ordinal))
                        Warn("PAY-MECH", $"Механизъм {mech} ({item.Name}) не съответства на метода на плащане {p.PaymentMethod}.",
                            $"Mechanism {mech} ({item.NameEn ?? item.Name}) does not match payment method {p.PaymentMethod}.", At(s, "PaymentMechanism"), "PaymentMechanism", mech);
                }

                if (p.Lines.Count == 0)
                {
                    Error("PAY-NOLINES", $"Плащане „{p.PaymentRefNo}“ няма редове (лист „{SheetName(Ls)}“).", $"Payment '{p.PaymentRefNo}' has no lines (sheet '{SheetName(Ls)}').",
                        At(s, "PaymentRefNo"), "PaymentRefNo", p.PaymentRefNo);
                    continue;
                }
                var lineNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l in p.Lines)
                {
                    var ls = l.SourceRef;
                    if (!Blank(l.LineNumber) && !lineNumbers.Add(l.LineNumber!.Trim()))
                        Error("PAYL-DUP", $"Номер на ред „{l.LineNumber}“ се повтаря в плащане „{p.PaymentRefNo}“.", $"Line number '{l.LineNumber}' is repeated in payment '{p.PaymentRefNo}'.",
                            At(ls, "LineNumber"), "LineNumber", l.LineNumber);
                    if (Account(l.AccountID, ls, Ls, "AccountID") && l.AccountID!.Trim().StartsWith("50", StringComparison.Ordinal))
                        Warn("PAYL-ACC50", "В реда на плащането се посочва разчетната сметка с контрагента (напр. 411, 401, 422), а не сметката на касата или банката (ЧЗВ).",
                            "The payment line gives the counterparty settlement account (e.g. 411, 401, 422), not the cash or bank account (FAQ).", At(ls, "AccountID"), "AccountID", l.AccountID);
                    Party(l.CustomerID, ls, Ls, "CustomerID", _customers, "Customers");
                    Party(l.SupplierID, ls, Ls, "SupplierID", _suppliers, "Suppliers");
                    if (IsReal(l.CustomerID) && IsReal(l.SupplierID))
                        Warn("PAYL-2PARTIES", "В реда са посочени и клиент, и доставчик — посочва се контрагентът по сметката на реда, а в другото поле „0“ (ЧЗВ).",
                            "The line gives both a customer and a supplier — give the party of the line's account and \"0\" in the other field (FAQ).", At(ls, "SupplierID"), "SupplierID");
                    var amount = l.PaymentLineAmount?.Value;
                    if (amount is null) RequiredValue((decimal?)null, ls, Ls, "PaymentLineAmount");
                    else Money(l.PaymentLineAmount!, ls, "PaymentLineAmount");
                    if (Required(l.DebitCreditIndicator, ls, Ls, "DebitCreditIndicator"))
                    {
                        var dc = l.DebitCreditIndicator!.Trim().ToUpperInvariant();
                        if (dc is not ("D" or "C"))
                            Error("PAYL-DC", "Индикатор дебит/кредит: D (постъпление) или C (плащане).", "Debit/credit indicator: D (money in) or C (money out).",
                                At(ls, "DebitCreditIndicator"), "DebitCreditIndicator", dc);
                        else if (IsReal(l.CustomerID) && !IsReal(l.SupplierID) && dc == "C" && amount > 0)
                            Warn("PAYL-DIR", "Плащане от клиент обикновено е постъпление (D). При плащанията D = входящи, C = изходящи парични средства — не се копира страната от счетоводната статия (ЧЗВ).",
                                "A customer payment is normally money in (D). In payments D = money in, C = money out — do not copy the side of the GL posting (FAQ).",
                                At(ls, "DebitCreditIndicator"), "DebitCreditIndicator", dc);
                        else if (IsReal(l.SupplierID) && !IsReal(l.CustomerID) && dc == "D" && amount > 0)
                            Warn("PAYL-DIR", "Плащане към доставчик обикновено е изходящо (C). При плащанията D = входящи, C = изходящи парични средства — не се копира страната от счетоводната статия (ЧЗВ).",
                                "A supplier payment is normally money out (C). In payments D = money in, C = money out — do not copy the side of the GL posting (FAQ).",
                                At(ls, "DebitCreditIndicator"), "DebitCreditIndicator", dc);
                    }
                    foreach (var t in l.TaxInformation) Tax(t, ls, Ls, null, null);
                }
            }

            if (real.Count > 0 && real.Count == section.Payments.Count)
                Declared(SheetName(H), section.Declared, Totals.ForPayments(section), SheetName(H));
        }

        // ------------------------------------------------------------------ corresponding accounts (optional)

        private void CorrespondingAccounts()
        {
            const string S = "CorrespondingAccounts";
            var lines = new HashSet<long>();
            foreach (var c in _f.CorrespondingAccounts)
            {
                var s = c.SourceRef;
                if (c.LineNo is { } ln && !lines.Add(ln))
                    Error("CAR-DUP", $"Справка за кореспонденциите: ред № {ln} се повтаря.", $"Corresponding accounts report: line no. {ln} is repeated.", s, "LineNo", ln.ToString());
                Account(c.AccountID, s, S, "AccountID");
                if (c.CorrespondingAccounts.Count == 0)
                    Error("CAR-EMPTY", "Посочете поне една кореспондираща сметка.", "Give at least one corresponding account.", At(s, "CorrespondingAccountID"), "CorrespondingAccountID");
                if (RequiredValue(c.Period, s, S, "Period") && c.Period is < 1 or > 12)
                    Error("CAR-PERIOD", "Период (месец): от 1 до 12.", "Period (month): 1 to 12.", At(s, "Period"), "Period", c.Period?.ToString());
                RequiredValue(c.PeriodYear, s, S, "PeriodYear");
                foreach (var ca in c.CorrespondingAccounts) Account(ca.CorrespondingAccountID, s, S, "CorrespondingAccountID");
            }
        }
    }
}
