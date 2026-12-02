using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;

namespace SaftTransform.Core.Validation;

public static partial class ReportValidator
{
    private sealed partial class Run
    {
        private readonly HashSet<string> _assets = new(StringComparer.OrdinalIgnoreCase);

        private void Assets()
        {
            const string S = "Assets";
            foreach (var a in _f.MasterFiles.Assets)
            {
                if (IsPlaceholder(a.SourceRef)) continue;
                var s = a.SourceRef;
                if (Required(a.AssetID, s, S, "AssetID") && !_assets.Add(a.AssetID!.Trim()))
                    Error("AS-DUP", $"Номерът на актива „{a.AssetID}“ се повтаря.", $"Asset ID '{a.AssetID}' is repeated.", At(s, "AssetID"), "AssetID", a.AssetID);
                if (Account(a.AccountID, s, S, "AccountID") && !a.AccountID!.Trim().StartsWith('2'))
                    Warn("AS-ACC", $"Сметка {a.AccountID} не е от група 20/21 (дълготрайни активи) — проверете.", $"Account {a.AccountID} is not in groups 20/21 (fixed assets) — please check.",
                        At(s, "AccountID"), "AccountID", a.AccountID);
                Required(a.Description, s, S, "Description");
                if (a.Suppliers.Count == 0)
                    Error("AS-SUPP", "Посочете доставчика на актива (при собствено производство — Вашата фирма).", "Give the asset's supplier (for own production — your company).",
                        At(s, "SupplierName"), "SupplierName");
                foreach (var sp in a.Suppliers)
                {
                    Required(sp.SupplierName, s, S, "SupplierName");
                    Party(sp.SupplierID, s, S, "SupplierID", null, "Suppliers");
                    Required(sp.PostalAddress.City, s, S, "SupplierCity");
                    if (Required(sp.PostalAddress.Country, s, S, "SupplierCountry")) Country(sp.PostalAddress.Country, s, S, "SupplierCountry");
                }
                RequiredValue(a.DateOfAcquisition, s, S, "DateOfAcquisition");

                if (a.Valuations is { } v)
                {
                    RequiredValue(a.StartUpDate, s, S, "StartUpDate");
                    if (v.Sap.Count == 0)
                        Error("AS-SAP", "Липсва счетоводна оценка (САП) на актива.", "The accounting valuation (SAP) of the asset is missing.", At(s, "SapValuationClass"), "SapValuationClass");
                    if (v.Dap.Count == 0)
                        Error("AS-DAP", "Липсва данъчна оценка (ДАП) на актива.", "The tax valuation (DAP) of the asset is missing.", At(s, "DapValuationClass"), "DapValuationClass");
                    foreach (var sap in v.Sap) Sap(sap, s);
                    foreach (var dap in v.Dap) Dap(dap, s);
                }
                else if (a.NonDepreciable is { } n)
                {
                    RequiredValue(n.AcquisitionAndProductionCostsBegin, s, S, "NDAAcquisitionAndProductionCostsBegin");
                    RequiredValue(n.AcquisitionAndProductionCostsEnd, s, S, "NDAAcquisitionAndProductionCostsEnd");
                    RequiredValue(n.BookValueBegin, s, S, "NDABookValueBegin");
                    RequiredValue(n.BookValueEnd, s, S, "NDABookValueEnd");
                }
                else
                    Error("AS-VAL", "Посочете оценка на актива (САП и ДАП) или данни за неамортизируем актив.",
                        "Give the asset valuation (SAP and DAP) or the non-depreciable asset details.", At(s, "ValuationKind"), "ValuationKind");
            }
        }

        private void Sap(ValuationSap v, string? s)
        {
            const string S = "Assets";
            Required(v.ValuationClass, s, S, "SapValuationClass");
            RequiredValue(v.AcquisitionAndProductionCostsBegin, s, S, "AcquisitionAndProductionCostsBegin");
            RequiredValue(v.AcquisitionAndProductionCostsEnd, s, S, "AcquisitionAndProductionCostsEnd");
            RequiredValue(v.BookValueBegin, s, S, "BookValueBegin");
            Required(v.DepreciationMethod, s, S, "DepreciationMethod");
            RequiredValue(v.DepreciationPercentage, s, S, "DepreciationPercentage");
            RequiredValue(v.DepreciationForPeriod, s, S, "SapDepreciationForPeriod");
            RequiredValue(v.AccumulatedDepreciation, s, S, "SapAccumulatedDepreciation");
            RequiredValue(v.BookValueEnd, s, S, "BookValueEnd");
            if (v.AssetLifeYear is null && v.AssetLifeMonth is null)
                Error("AS-LIFE", "Посочете полезния живот в години или в месеци.", "Give the useful life in years or in months.", At(s, "AssetLifeYear"), "AssetLifeYear");
            if (v.AcquisitionAndProductionCostsBegin is { } begin && v.AcquisitionAndProductionCostsEnd is { } end)
            {
                var expected = begin + (v.AssetAddition ?? 0m) - (v.AssetDisposal ?? 0m);
                if (Math.Abs(expected - end) > _o.Tolerance)
                    Warn("AS-COST", $"Стойност на придобиване в края {F(end)} ≠ в началото {F(begin)} + увеличения {F(v.AssetAddition ?? 0m)} − намаления {F(v.AssetDisposal ?? 0m)} = {F(expected)} (ЧЗВ).",
                        $"Acquisition cost at the end {F(end)} ≠ beginning {F(begin)} + additions {F(v.AssetAddition ?? 0m)} − disposals {F(v.AssetDisposal ?? 0m)} = {F(expected)} (FAQ).",
                        At(s, "AcquisitionAndProductionCostsEnd"), "AcquisitionAndProductionCostsEnd", F(end));
            }
            if (v.DepreciationPercentage is { } pct && (pct < 0 || pct > 100))
                Warn("AS-PCT", "Амортизационната норма се посочва в проценти (0–100).", "The depreciation rate is given in percent (0–100).",
                    At(s, "DepreciationPercentage"), "DepreciationPercentage", Q(pct));
        }

        private void Dap(ValuationDap v, string? s)
        {
            const string S = "Assets";
            Required(v.ValuationClass, s, S, "DapValuationClass");
            if (RequiredValue(v.CategoryTaxDepreciable, s, S, "CategoryTaxDepreciable") && v.CategoryTaxDepreciable is < 0 or > 7)
                Error("AS-CAT", "Данъчна категория: от 0 до 7 (0 — актив само в САП).", "Tax category: 0 to 7 (0 — asset in the accounting plan only).",
                    At(s, "CategoryTaxDepreciable"), "CategoryTaxDepreciable", v.CategoryTaxDepreciable?.ToString());
            RequiredValue(v.TaxDepreciableValue, s, S, "TaxDepreciableValue");
            RequiredValue(v.AccruedTaxDepreciation, s, S, "AccruedTaxDepreciation");
            RequiredValue(v.TaxValueAsset, s, S, "TaxValueAsset");
            RequiredValue(v.AnnualTaxDepreciationRate, s, S, "AnnualTaxDepreciationRate");
            Required(v.MonthChangeAssetValue, s, S, "MonthChangeAssetValue");
            Required(v.MonthSuspensionResumptionAccrual, s, S, "MonthSuspensionResumptionAccrual");
            Required(v.MonthWriteOffAccounting, s, S, "MonthWriteOffAccounting");
            Required(v.MonthWriteOffTax, s, S, "MonthWriteOffTax");
            RequiredValue(v.NumberMonthsDepreciationDuring, s, S, "NumberMonthsDepreciationDuring");
            RequiredValue(v.DepreciationForPeriod, s, S, "DapDepreciationForPeriod");
            RequiredValue(v.AccumulatedDepreciation, s, S, "DapAccumulatedDepreciation");
            RequiredValue(v.TaxValueEndPeriod, s, S, "TaxValueEndPeriod");
            if (v.NumberMonthsDepreciationDuring is > 12)
                Warn("AS-MONTHS", "Броят месеци с начислена данъчна амортизация през годината е до 12.", "The number of months with tax depreciation in the year is at most 12.",
                    At(s, "NumberMonthsDepreciationDuring"), "NumberMonthsDepreciationDuring", v.NumberMonthsDepreciationDuring?.ToString());
            if (v.AnnualTaxDepreciationRate is { } r && (r < 0 || r > 100))
                Warn("AS-RATE", "Годишната данъчна амортизационна норма се посочва в проценти (0–100).", "The annual tax depreciation rate is given in percent (0–100).",
                    At(s, "AnnualTaxDepreciationRate"), "AnnualTaxDepreciationRate", Q(r));
            if (v.CategoryTaxDepreciable == 0 &&
                new[] { v.TaxDepreciableValue, v.AccruedTaxDepreciation, v.TaxValueAsset, v.AnnualTaxDepreciationRate, v.DepreciationForPeriod, v.AccumulatedDepreciation, v.TaxValueEndPeriod }
                    .Any(x => x is { } y && y != 0))
                Warn("AS-CAT0", "Категория 0 (актив само в САП): данъчните стойности се попълват с 0 (MF.A.36).",
                    "Category 0 (asset in the accounting plan only): the tax values are reported as 0 (MF.A.36).", At(s, "CategoryTaxDepreciable"), "CategoryTaxDepreciable", "0");
        }

        private void AssetTransactions()
        {
            const string S = "AssetTransactions";
            var section = _f.SourceDocuments.AssetTransactions;
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var real = section.Transactions.Where(t => !IsPlaceholder(t.SourceRef)).ToList();
            foreach (var t in real)
            {
                var s = t.SourceRef;
                if (Required(t.AssetTransactionID, s, S, "AssetTransactionID") && !ids.Add(t.AssetTransactionID!.Trim()))
                    Error("AT-DUP", $"Номерът на транзакцията „{t.AssetTransactionID}“ се повтаря.", $"Asset transaction ID '{t.AssetTransactionID}' is repeated.",
                        At(s, "AssetTransactionID"), "AssetTransactionID", t.AssetTransactionID);
                if (Required(t.AssetID, s, S, "AssetID") && _assets.Count > 0 && !_assets.Contains(t.AssetID!.Trim()))
                    Error("AT-ASSET", $"Актив „{t.AssetID}“ липсва в лист „{SheetName("Assets")}“.", $"Asset '{t.AssetID}' is missing from the '{SheetName("Assets")}' sheet.",
                        At(s, "AssetID"), "AssetID", t.AssetID);
                if (Required(t.AssetTransactionType, s, S, "AssetTransactionType"))
                    InList(ListNames.AssetMovementTypes, t.AssetTransactionType, s, S, "AssetTransactionType", "AT-TYPE");
                if (RequiredValue(t.AssetTransactionDate, s, S, "AssetTransactionDate") && !InPeriod(t.AssetTransactionDate))
                    Warn("AT-DATE", $"Датата на транзакцията {t.AssetTransactionDate:dd.MM.yyyy} е извън отчетната година.",
                        $"The transaction date {t.AssetTransactionDate:dd.MM.yyyy} is outside the reporting year.", At(s, "AssetTransactionDate"), "AssetTransactionDate");
                Required(t.TransactionID, s, S, "TransactionID");
                if (t.SupplierCustomer is { } cp && (!Blank(cp.ID) || !Blank(cp.Name) || !cp.PostalAddress.IsEmpty))
                {
                    // The counterparty is optional, but once given its name, ID and address (city, country) are mandatory.
                    Required(cp.Name, s, S, "CounterpartyName");
                    Party(cp.ID, s, S, "CounterpartyID", null, "Suppliers");
                    Address(cp.PostalAddress, s, S, "Counterparty");
                }
                RequiredValue(t.BookValueOnTransaction, s, S, "BookValueOnTransaction");
                RequiredValue(t.AssetTransactionAmount, s, S, "AssetTransactionAmount");
            }
            if (real.Count > 0 && real.Count == section.Transactions.Count && section.DeclaredNumberOfAssetTransactions is { } n && n != real.Count)
                Error("TOT-COUNT", $"Транзакции с активи: декларираният брой {n} ≠ действителния {real.Count}.",
                    $"Asset transactions: the declared number {n} ≠ the actual {real.Count}.", SheetName(S));
        }
    }
}
