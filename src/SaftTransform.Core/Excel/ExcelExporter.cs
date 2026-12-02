using ClosedXML.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Validation;
using L = SaftTransform.Core.Excel.ExcelLayout;

namespace SaftTransform.Core.Excel;

/// <summary>
/// Writes an <see cref="AuditFile"/> (e.g. read from an existing SAF-T XML) into the Excel template layout,
/// so the data can be reviewed, corrected and imported again. Also exports issue lists.
/// </summary>
public static class ExcelExporter
{
    /// <summary>Creates a filled template. Notes about data that the template cannot hold are added to <paramref name="notes"/>.</summary>
    public static XLWorkbook Create(AuditFile f, ReferenceData? reference = null, IssueList? notes = null)
    {
        reference ??= ReferenceData.Current;
        notes ??= new IssueList();
        var lists = Catalog.AllLists(reference);
        var options = new TemplateOptions { GeneratedBy = "SAF-T Transform (export)" };
        var x = new Exporter(f, options, lists, notes);
        x.Run();
        return TemplateWriter.Create(f.ReportType, reference, options);
    }

    public static void Save(AuditFile f, string path, ReferenceData? reference = null, IssueList? notes = null)
    {
        using var wb = Create(f, reference, notes);
        wb.SaveAs(path);
    }

    /// <summary>Saves issues (validation report) as a formatted workbook.</summary>
    public static void SaveIssues(IEnumerable<Issue> issues, string path, string? title = null)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Проверка");
        string[] heads = { "Ниво / Level", "Код / Code", "Място / Location", "Лист / Sheet", "Ред / Row", "Поле / Field", "Описание", "Description", "Стойност / Value" };
        int r = 1;
        if (title is not null)
        {
            ws.Cell(r, 1).Value = title;
            ws.Cell(r, 1).Style.Font.Bold = true;
            ws.Cell(r, 1).Style.Font.FontSize = 14;
            r += 2;
        }
        for (int i = 0; i < heads.Length; i++)
        {
            var h = ws.Cell(r, i + 1);
            h.Value = heads[i];
            h.Style.Font.Bold = true;
            h.Style.Font.FontColor = XLColor.White;
            h.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F3A5F");
        }
        var headerRow = r;
        foreach (var i in issues.OrderBy(i => i.Severity).ThenBy(i => i.Sheet).ThenBy(i => i.Row))
        {
            r++;
            ws.Cell(r, 1).Value = i.Severity switch { Severity.Error => "Грешка / Error", Severity.Warning => "Предупреждение / Warning", _ => "Информация / Info" };
            ws.Cell(r, 1).Style.Fill.BackgroundColor = i.Severity switch
            {
                Severity.Error => XLColor.FromHtml("#F8CBAD"), Severity.Warning => XLColor.FromHtml("#FFE699"), _ => XLColor.FromHtml("#DDEBF7"),
            };
            ws.Cell(r, 2).Value = i.Code;
            ws.Cell(r, 3).Value = i.Location;
            ws.Cell(r, 4).Value = i.Sheet ?? "";
            if (i.Row is { } row) ws.Cell(r, 5).Value = row;
            ws.Cell(r, 6).Value = i.Field ?? "";
            ws.Cell(r, 7).Value = i.MessageBg;
            ws.Cell(r, 8).Value = i.MessageEn;
            ws.Cell(r, 9).SetValue(i.Value ?? "");
        }
        double[] widths = { 22, 14, 24, 22, 8, 22, 70, 70, 30 };
        for (int i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
        ws.Range(headerRow + 1, 7, Math.Max(r, headerRow + 1), 8).Style.Alignment.WrapText = true;
        if (r > headerRow) ws.Range(headerRow, 1, r, heads.Length).SetAutoFilter();
        ws.SheetView.FreezeRows(headerRow);
        wb.SaveAs(path);
    }

    private sealed class Exporter
    {
        private readonly AuditFile _f;
        private readonly TemplateOptions _o;
        private readonly IReadOnlyDictionary<string, IReadOnlyList<CodeItem>> _lists;
        private readonly IssueList _notes;
        private readonly Dictionary<string, Dictionary<string, CodeItem>> _index = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _lossy = new();

        public Exporter(AuditFile f, TemplateOptions o, IReadOnlyDictionary<string, IReadOnlyList<CodeItem>> lists, IssueList notes)
        {
            _f = f;
            _o = o;
            _lists = lists;
            _notes = notes;
        }

        private void Lossy(string what) => _lossy[what] = _lossy.GetValueOrDefault(what) + 1;

        /// <summary>"code — name" when the code is in the list, otherwise the code.</summary>
        private object? Code(string list, string? code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            if (!_lists.TryGetValue(list, out var items)) return code;
            if (!_index.TryGetValue(list, out var idx))
            {
                idx = new Dictionary<string, CodeItem>(StringComparer.OrdinalIgnoreCase);
                foreach (var i in items) idx.TryAdd(i.Code, i);
                _index[list] = idx;
            }
            return idx.TryGetValue(code, out var item) ? L.Display(item) : code;
        }

        private SheetRows Rows(string key)
        {
            if (!_o.Data.TryGetValue(key, out var rows)) _o.Data[key] = rows = new SheetRows();
            return rows;
        }

        public void Run()
        {
            Header();
            var m = _f.MasterFiles;
            foreach (var b in _f.Header.Company.BankAccounts)
            {
                var r = Rows("BankAccounts").Add();
                r["IBANNumber"] = b.IBANNumber;
                r["AccountNumber"] = b.AccountNumber;
                r["AccountName"] = b.AccountName;
                if (b.SortCode is { } sc)
                {
                    r["BankRegistrationNumber"] = sc.RegistrationNumber;
                    r["BankName"] = sc.Name;
                    r["BankNameLatin"] = sc.NameLatin;
                    r["BankCountry"] = Code(ListNames.Countries, sc.AddressCountry.FirstOrDefault());
                }
            }
            foreach (var b in _f.Header.Ownership.BeneficialOwners)
            {
                var r = Rows("BeneficialOwners").Add();
                r["NameCyrillicBG"] = b.NameCyrillicBG; r["EGN"] = b.EGN; r["NameLatinForeign"] = b.NameLatinForeign;
                r["CountryForeign"] = Code(ListNames.Countries, b.CountryForeign); r["CountryForeignCode"] = Code(ListNames.Countries, b.CountryForeignCode);
            }
            foreach (var u in _f.Header.Ownership.UltimateOwners)
            {
                var r = Rows("UltimateOwners").Add();
                r["NameCyrillicBG"] = u.NameCyrillicBG; r["UICBG"] = u.UICBG; r["NameCyrillicForeign"] = u.NameCyrillicForeign;
                r["NameLatinForeign"] = u.NameLatinForeign; r["CountryForeign"] = Code(ListNames.Countries, u.CountryForeign);
            }
            foreach (var a in m.GeneralLedgerAccounts)
            {
                var r = Rows("Accounts").Add();
                r["TaxpayerAccountID"] = a.TaxpayerAccountID; r["AccountID"] = Code(ListNames.Accounts, a.AccountID);
                r["AccountDescription"] = a.AccountDescription; r["AccountType"] = Code(ListNames.AccountTypes, a.AccountType);
                r["GroupingCategory"] = a.GroupingCategory; r["GroupingCode"] = a.GroupingCode; r["AccountCreationDate"] = a.AccountCreationDate;
                Balances(r, a.OpeningDebitBalance, a.OpeningCreditBalance, a.ClosingDebitBalance, a.ClosingCreditBalance);
            }
            foreach (var c in m.Customers)
            {
                var r = Rows("Customers").Add();
                r["CustomerID"] = c.CustomerID;
                Company(r, c.Company);
                r["SelfBillingIndicator"] = Code(ListNames.YesNo, c.SelfBillingIndicator);
                r["AccountID"] = Code(ListNames.Accounts, c.AccountID);
                Balances(r, c.OpeningDebitBalance, c.OpeningCreditBalance, c.ClosingDebitBalance, c.ClosingCreditBalance);
            }
            foreach (var s in m.Suppliers)
            {
                var r = Rows("Suppliers").Add();
                r["SupplierID"] = s.SupplierID;
                Company(r, s.Company);
                r["SelfBillingIndicator"] = Code(ListNames.YesNo, s.SelfBillingIndicator);
                r["AccountID"] = Code(ListNames.Accounts, s.AccountID);
                Balances(r, s.OpeningDebitBalance, s.OpeningCreditBalance, s.ClosingDebitBalance, s.ClosingCreditBalance);
            }
            foreach (var t in m.TaxTable)
                foreach (var d in t.TaxCodeDetails.DefaultIfEmpty(new TaxCodeDetail()))
                {
                    var r = Rows("TaxTable").Add();
                    r["TaxType"] = Code(ListNames.TaxTypes, t.TaxType); r["TaxTypeDescription"] = t.Description;
                    r["TaxCode"] = Code(ListNames.TaxCodes, d.TaxCode); r["Description"] = d.Description;
                    r["EffectiveDate"] = d.EffectiveDate; r["ExpirationDate"] = d.ExpirationDate; r["TaxPercentage"] = d.TaxPercentage;
                    r["FlatTaxRateAmount"] = d.FlatTaxRate?.Value; r["BaseRate"] = d.BaseRate; r["Country"] = d.Country; r["Region"] = d.Region;
                }
            foreach (var u in m.UOMTable)
            {
                var r = Rows("UOMTable").Add();
                r["UnitOfMeasure"] = Code(ListNames.UnitsOfMeasure, u.UnitOfMeasure); r["Description"] = u.Description;
            }
            foreach (var a in m.AnalysisTypeTable)
            {
                var r = Rows("AnalysisTypes").Add();
                r["AnalysisType"] = a.AnalysisType; r["AnalysisTypeDescription"] = a.AnalysisTypeDescription;
                r["AnalysisID"] = a.AnalysisID; r["AnalysisIDDescription"] = a.AnalysisIDDescription;
            }
            foreach (var t in m.MovementTypeTable)
            {
                var r = Rows("MovementTypes").Add();
                r["MovementType"] = Code(ListNames.StockMovementTypes, t.MovementType); r["Description"] = t.Description;
            }
            foreach (var p in m.Products)
            {
                var r = Rows("Products").Add();
                r["ProductCode"] = p.ProductCode; r["Description"] = p.Description; r["GoodsServicesID"] = Code(ListNames.GoodsServices, p.GoodsServicesID);
                r["ProductGroup"] = p.ProductGroup; r["ProductCommodityCode"] = Code(ListNames.CnCodes, p.ProductCommodityCode);
                r["ProductNumberCode"] = p.ProductNumberCode; r["ValuationMethod"] = p.ValuationMethod; r["UOMBase"] = p.UOMBase;
                r["UOMStandard"] = Code(ListNames.UnitsOfMeasure, p.UOMStandard); r["UOMToUOMBaseConversionFactor"] = p.UOMToUOMBaseConversionFactor;
                if (p.Taxes.Count > 0) { r["TaxType"] = Code(ListNames.TaxTypes, p.Taxes[0].TaxType); r["TaxCode"] = Code(ListNames.TaxCodes, p.Taxes[0].TaxCode); }
                if (p.Taxes.Count > 1) Lossy("Products: more than one Tax");
            }
            foreach (var p in m.PhysicalStock)
            {
                var r = Rows("PhysicalStock").Add();
                r["WarehouseID"] = p.WarehouseID; r["LocationID"] = p.LocationID; r["ProductCode"] = p.ProductCode; r["StockAccountNo"] = p.StockAccountNo;
                r["ProductType"] = Code(ListNames.InventoryTypes, p.ProductType); r["ProductStatus"] = p.ProductStatus;
                r["StockAccountCommodityCode"] = Code(ListNames.CnCodes, p.StockAccountCommodityCode); r["OwnerID"] = p.OwnerID;
                r["UOMPhysicalStock"] = Code(ListNames.UnitsOfMeasure, p.UOMPhysicalStock); r["UOMToUOMBaseConversionFactor"] = p.UOMToUOMBaseConversionFactor;
                r["UnitPriceBegin"] = p.UnitPriceBegin; r["UnitPriceEnd"] = p.UnitPriceEnd; r["OpeningStockQuantity"] = p.OpeningStockQuantity;
                r["OpeningStockValue"] = p.OpeningStockValue; r["ClosingStockQuantity"] = p.ClosingStockQuantity; r["ClosingStockValue"] = p.ClosingStockValue;
                r["StockCharacteristic"] = p.StockCharacteristic; r["StockCharacteristicValue"] = p.StockCharacteristicValue;
            }
            foreach (var o in m.Owners)
            {
                var r = Rows("Owners").Add();
                r["OwnerID"] = o.OwnerID;
                Company(r, o.Company);
                r["AccountID"] = Code(ListNames.Accounts, o.AccountID);
            }
            foreach (var a in m.Assets) Asset(a);
            GeneralLedger();
            foreach (var c in _f.CorrespondingAccounts)
                foreach (var ca in c.CorrespondingAccounts.DefaultIfEmpty(new CorrespondingAccount()))
                {
                    var r = Rows("CorrespondingAccounts").Add();
                    r["Period"] = c.Period; r["PeriodYear"] = c.PeriodYear; r["AccountID"] = Code(ListNames.Accounts, c.AccountID);
                    r["DebitOpeningBalance"] = c.DebitOpeningBalance; r["CreditOpeningBalance"] = c.CreditOpeningBalance;
                    r["CorrespondingAccountID"] = Code(ListNames.Accounts, ca.CorrespondingAccountID);
                    r["DebitTurnover"] = ca.DebitTurnover; r["CreditTurnover"] = ca.CreditTurnover;
                    r["TotalDebitClosingBalance"] = c.TotalDebitClosingBalance; r["TotalCreditClosingBalance"] = c.TotalCreditClosingBalance;
                }
            Invoices(_f.SourceDocuments.SalesInvoices, sales: true);
            Invoices(_f.SourceDocuments.PurchaseInvoices, sales: false);
            Payments();
            Movements();
            foreach (var t in _f.SourceDocuments.AssetTransactions.Transactions)
            {
                var r = Rows("AssetTransactions").Add();
                r["AssetTransactionID"] = t.AssetTransactionID; r["AssetID"] = t.AssetID;
                r["AssetTransactionType"] = Code(ListNames.AssetMovementTypes, t.AssetTransactionType); r["Description"] = t.Description;
                r["AssetTransactionDate"] = t.AssetTransactionDate; r["TransactionID"] = t.TransactionID;
                if (t.SupplierCustomer is { } sc)
                {
                    r["CounterpartyName"] = sc.Name; r["CounterpartyID"] = sc.ID; r["CounterpartyStreetName"] = sc.PostalAddress.StreetName;
                    r["CounterpartyNumber"] = sc.PostalAddress.Number; r["CounterpartyRegion"] = sc.PostalAddress.Region;
                    r["CounterpartyCity"] = sc.PostalAddress.City; r["CounterpartyPostalCode"] = sc.PostalAddress.PostalCode;
                    r["CounterpartyCountry"] = Code(ListNames.Countries, sc.PostalAddress.Country);
                }
                r["AssetValuationType"] = t.AssetValuationType; r["AcquisitionAndProductionCostsOnTransaction"] = t.AcquisitionAndProductionCostsOnTransaction;
                r["BookValueOnTransaction"] = t.BookValueOnTransaction; r["AssetTransactionAmount"] = t.AssetTransactionAmount;
            }

            foreach (var (what, count) in _lossy)
                _notes.Warning("EXP-LOSSY", $"{what}: {count} запис(а) — в Excel се прехвърля само първата стойност.",
                    $"{what}: {count} record(s) — only the first value is carried to Excel.");
        }

        private void Header()
        {
            var h = _f.Header;
            var v = _o.HeaderValues;
            v["HeaderComment"] = _f.ReportType.HeaderComment();
            v["SelectionStartDate"] = h.SelectionCriteria.EffectiveStart;
            v["SelectionEndDate"] = h.SelectionCriteria.EffectiveEnd;
            v["AuditFileDateCreated"] = h.AuditFileDateCreated;
            v["AuditFileVersion"] = h.AuditFileVersion;
            v["SoftwareCompanyName"] = h.SoftwareCompanyName;
            v["SoftwareID"] = h.SoftwareID;
            v["SoftwareVersion"] = h.SoftwareVersion;
            v["DefaultCurrencyCode"] = h.DefaultCurrencyCode;
            v["TaxAccountingBasis"] = h.TaxAccountingBasis;
            v["TaxEntity"] = h.TaxEntity;
            v["AuditFileRegion"] = h.AuditFileRegion;
            v["SegmentIndex"] = h.SegmentIndex;
            v["TotalSegmentsInSequence"] = h.TotalSegmentsInSequence;
            var c = h.Company;
            v["RegistrationNumber"] = c.RegistrationNumber;
            v["Name"] = c.Name;
            if (c.TaxRegistrations.FirstOrDefault() is { } tr)
            {
                v["VatNumber"] = tr.TaxRegistrationNumber;
                v["VatTaxType"] = tr.TaxType;
                v["TaxAuthority"] = tr.TaxAuthority;
            }
            v["IsPartOfGroup"] = h.Ownership.IsPartOfGroup;
            if (c.Addresses.FirstOrDefault() is { } a)
            {
                v["StreetName"] = a.StreetName; v["Number"] = a.Number; v["AdditionalAddressDetail"] = a.AdditionalAddressDetail;
                v["Building"] = a.Building; v["City"] = a.City; v["PostalCode"] = a.PostalCode; v["Region"] = a.Region;
                v["Country"] = a.Country; v["AddressType"] = a.AddressType;
            }
            if (c.Contacts.FirstOrDefault() is { } ct)
            {
                v["ContactFirstName"] = ct.ContactPerson?.FirstName; v["ContactLastName"] = ct.ContactPerson?.LastName;
                v["ContactPosition"] = ct.ContactPerson?.OtherTitles.FirstOrDefault(); v["Telephone"] = ct.Telephone.FirstOrDefault();
                v["Fax"] = ct.Fax; v["Email"] = ct.Email.FirstOrDefault(); v["Website"] = ct.Website.FirstOrDefault();
            }
            if (c.Addresses.Count > 1) Lossy("Header: more than one address");
            if (c.Contacts.Count > 1) Lossy("Header: more than one contact");
        }

        private static void Balances(Dictionary<string, object?> r, decimal? od, decimal? oc, decimal? cd, decimal? cc)
        {
            r["OpeningDebitBalance"] = od; r["OpeningCreditBalance"] = oc; r["ClosingDebitBalance"] = cd; r["ClosingCreditBalance"] = cc;
        }

        private void Company(Dictionary<string, object?> r, CompanyInfo c)
        {
            r["RegistrationNumber"] = c.RegistrationNumber; r["Name"] = c.Name; r["NameLatin"] = c.NameLatin;
            if (c.Addresses.FirstOrDefault() is { } a)
            {
                r["StreetName"] = a.StreetName; r["Number"] = a.Number; r["AdditionalAddressDetail"] = a.AdditionalAddressDetail; r["Building"] = a.Building;
                r["City"] = a.City; r["PostalCode"] = a.PostalCode; r["Region"] = Code(ListNames.Regions, a.Region);
                r["Country"] = Code(ListNames.Countries, a.Country); r["AddressType"] = Code(ListNames.AddressTypes, a.AddressType);
            }
            if (c.Contacts.FirstOrDefault() is { } ct)
            {
                r["ContactFirstName"] = ct.ContactPerson?.FirstName; r["ContactLastName"] = ct.ContactPerson?.LastName;
                r["Telephone"] = ct.Telephone.FirstOrDefault(); r["Email"] = ct.Email.FirstOrDefault();
            }
            if (c.TaxRegistrations.FirstOrDefault() is { } tr) { r["VatNumber"] = tr.TaxRegistrationNumber; r["VatTaxType"] = Code(ListNames.VatTaxTypes, tr.TaxType); }
            if (c.BankAccounts.FirstOrDefault() is { } b) r["IBANNumber"] = b.IBANNumber ?? b.AccountNumber;
            r["RelatedParty"] = Code(ListNames.YesNo, c.RelatedParty); r["RelatedPartyStartDate"] = c.RelatedPartyStartDate; r["RelatedPartyEndDate"] = c.RelatedPartyEndDate;
            if (c.Addresses.Count > 1) Lossy("Parties: more than one address");
            if (c.Contacts.Count > 1) Lossy("Parties: more than one contact");
            if (c.BankAccounts.Count > 1) Lossy("Parties: more than one bank account");
        }

        private void Amount(Dictionary<string, object?> r, string valueKey, Amount? a)
        {
            if (a is null) return;
            r[valueKey] = a.Value;
            r["CurrencyCode"] = Code(ListNames.Currencies, a.CurrencyCode);
            r["CurrencyAmount"] = a.CurrencyAmount;
            r["ExchangeRate"] = a.ExchangeRate;
        }

        private void Tax(Dictionary<string, object?> r, TaxInformation t)
        {
            r["TaxType"] = Code(ListNames.TaxTypes, t.TaxType); r["TaxCode"] = Code(ListNames.TaxCodes, t.TaxCode);
            r["TaxPercentage"] = t.TaxPercentage; r["TaxBase"] = t.TaxBase; r["TaxAmount"] = t.TaxAmount?.Value;
            r["TaxExemptionReason"] = t.TaxExemptionReason; r["TaxDeclarationPeriod"] = t.TaxDeclarationPeriod;
        }

        private void Asset(Asset a)
        {
            var r = Rows("Assets").Add();
            r["AssetID"] = a.AssetID; r["AccountID"] = Code(ListNames.Accounts, a.AccountID); r["Description"] = a.Description;
            if (a.Suppliers.FirstOrDefault() is { } s)
            {
                r["SupplierName"] = s.SupplierName; r["SupplierID"] = s.SupplierID; r["SupplierStreetName"] = s.PostalAddress.StreetName;
                r["SupplierNumber"] = s.PostalAddress.Number; r["SupplierRegion"] = s.PostalAddress.Region;
                r["SupplierCity"] = s.PostalAddress.City; r["SupplierPostalCode"] = s.PostalAddress.PostalCode;
                r["SupplierCountry"] = Code(ListNames.Countries, s.PostalAddress.Country);
            }
            if (a.Suppliers.Count > 1) Lossy("Assets: more than one supplier");
            r["PurchaseOrderDate"] = a.PurchaseOrderDate; r["DateOfAcquisition"] = a.DateOfAcquisition; r["StartUpDate"] = a.StartUpDate;
            if (a.NonDepreciable is { } n && a.Valuations is null)
            {
                r["ValuationKind"] = Code(FixedLists.ValuationKindsList, "N");
                r["NDAAcquisitionAndProductionCostsBegin"] = n.AcquisitionAndProductionCostsBegin; r["NDAAcquisitionAndProductionCostsEnd"] = n.AcquisitionAndProductionCostsEnd;
                r["NDAInvestmentSupport"] = n.InvestmentSupport; r["NDABookValueBegin"] = n.BookValueBegin;
                r["RevaluationForPeriod"] = n.RevaluationForPeriod; r["NDABookValueEnd"] = n.BookValueEnd;
                return;
            }
            r["ValuationKind"] = Code(FixedLists.ValuationKindsList, "D");
            if (a.Valuations?.Sap.FirstOrDefault() is { } sap)
            {
                r["SapValuationClass"] = sap.ValuationClass; r["AcquisitionAndProductionCostsBegin"] = sap.AcquisitionAndProductionCostsBegin;
                r["AcquisitionAndProductionCostsEnd"] = sap.AcquisitionAndProductionCostsEnd; r["InvestmentSupport"] = sap.InvestmentSupport;
                r["AssetLifeYear"] = sap.AssetLifeYear; r["AssetLifeMonth"] = sap.AssetLifeMonth; r["AssetAddition"] = sap.AssetAddition;
                r["Transfers"] = sap.Transfers; r["AssetDisposal"] = sap.AssetDisposal; r["BookValueBegin"] = sap.BookValueBegin;
                r["DepreciationMethod"] = sap.DepreciationMethod; r["DepreciationPercentage"] = sap.DepreciationPercentage;
                r["SapDepreciationForPeriod"] = sap.DepreciationForPeriod; r["AppreciationForPeriod"] = sap.AppreciationForPeriod;
                if (sap.ExtraordinaryDepreciations.FirstOrDefault() is { } ed)
                {
                    r["ExtraordinaryDepreciationMethod"] = ed.Method; r["ExtraordinaryDepreciationAmountForPeriod"] = ed.AmountForPeriod;
                }
                if (sap.ExtraordinaryDepreciations.Count > 1) Lossy("Assets: more than one extraordinary depreciation");
                r["SapAccumulatedDepreciation"] = sap.AccumulatedDepreciation; r["BookValueEnd"] = sap.BookValueEnd;
            }
            if (a.Valuations?.Dap.FirstOrDefault() is { } dap)
            {
                r["DapValuationClass"] = dap.ValuationClass;
                r["CategoryTaxDepreciable"] = dap.CategoryTaxDepreciable is { } cat ? Code(FixedLists.TaxCategoriesList, cat.ToString()) : null;
                r["TaxDepreciableValue"] = dap.TaxDepreciableValue; r["AccruedTaxDepreciation"] = dap.AccruedTaxDepreciation;
                r["TaxValueAsset"] = dap.TaxValueAsset; r["AnnualTaxDepreciationRate"] = dap.AnnualTaxDepreciationRate;
                r["MonthChangeAssetValue"] = dap.MonthChangeAssetValue; r["MonthSuspensionResumptionAccrual"] = dap.MonthSuspensionResumptionAccrual;
                r["MonthWriteOffAccounting"] = dap.MonthWriteOffAccounting; r["MonthWriteOffTax"] = dap.MonthWriteOffTax;
                r["NumberMonthsDepreciationDuring"] = dap.NumberMonthsDepreciationDuring; r["DapDepreciationForPeriod"] = dap.DepreciationForPeriod;
                r["DapAccumulatedDepreciation"] = dap.AccumulatedDepreciation; r["TaxValueEndPeriod"] = dap.TaxValueEndPeriod;
            }
            if ((a.Valuations?.Sap.Count ?? 0) > 1 || (a.Valuations?.Dap.Count ?? 0) > 1) Lossy("Assets: more than one valuation");
        }

        private void GeneralLedger()
        {
            foreach (var j in _f.GeneralLedgerEntries.Journals)
                foreach (var t in j.Transactions)
                    foreach (var l in t.Lines)
                    {
                        var r = Rows("GeneralLedger").Add();
                        r["JournalID"] = j.JournalID; r["JournalDescription"] = j.Description; r["JournalType"] = j.Type;
                        r["TransactionID"] = t.TransactionID; r["Period"] = t.Period; r["PeriodYear"] = t.PeriodYear;
                        r["TransactionDate"] = t.TransactionDate; r["SourceID"] = t.SourceID; r["TransactionType"] = t.TransactionType;
                        r["TransactionDescription"] = t.Description; r["BatchID"] = t.BatchID; r["SystemEntryDate"] = t.SystemEntryDate;
                        r["GLPostingDate"] = t.GLPostingDate; r["TransactionCustomerID"] = t.CustomerID; r["TransactionSupplierID"] = t.SupplierID;
                        r["SystemID"] = t.SystemID; r["RecordID"] = l.RecordID; r["TaxpayerAccountID"] = l.TaxpayerAccountID;
                        r["AccountID"] = Code(ListNames.Accounts, l.AccountID); r["ValueDate"] = l.ValueDate; r["SourceDocumentID"] = l.SourceDocumentID;
                        r["CustomerID"] = l.CustomerID; r["SupplierID"] = l.SupplierID; r["Description"] = l.Description;
                        if (l.DebitAmount is not null) Amount(r, "DebitAmount", l.DebitAmount);
                        else Amount(r, "CreditAmount", l.CreditAmount);
                        if (l.TaxInformation.FirstOrDefault() is { } tax) Tax(r, tax);
                        if (l.Analysis.FirstOrDefault() is { } an) { r["AnalysisType"] = an.AnalysisType; r["AnalysisID"] = an.AnalysisID; }
                        // Continuation rows for additional tax / analysis entries of the same line.
                        var extra = Math.Max(l.TaxInformation.Count, l.Analysis.Count);
                        for (int i = 1; i < extra; i++)
                        {
                            var c = Rows("GeneralLedger").Add();
                            c["JournalID"] = j.JournalID; c["TransactionID"] = t.TransactionID; c["RecordID"] = l.RecordID;
                            if (i < l.TaxInformation.Count) Tax(c, l.TaxInformation[i]);
                            if (i < l.Analysis.Count) { c["AnalysisType"] = l.Analysis[i].AnalysisType; c["AnalysisID"] = l.Analysis[i].AnalysisID; }
                            if (string.IsNullOrEmpty(l.RecordID)) Lossy("GL: extra tax lines on a line without RecordID");
                        }
                    }
        }

        private void Invoices(InvoiceSection section, bool sales)
        {
            var headerKey = sales ? "SalesInvoices" : "PurchaseInvoices";
            var linesKey = sales ? "SalesInvoiceLines" : "PurchaseInvoiceLines";
            var partyKey = sales ? "CustomerID" : "SupplierID";
            foreach (var i in section.Invoices)
            {
                var party = (sales ? i.CustomerInfo : i.SupplierInfo) ?? i.CustomerInfo ?? i.SupplierInfo;
                var r = Rows(headerKey).Add();
                r["InvoiceNo"] = i.InvoiceNo; r[partyKey] = party?.ID; r[sales ? "CustomerName" : "SupplierName"] = party?.Name;
                if (party is not null)
                {
                    r["BillingStreetName"] = party.BillingAddress.StreetName; r["BillingNumber"] = party.BillingAddress.Number;
                    r["BillingCity"] = party.BillingAddress.City; r["BillingPostalCode"] = party.BillingAddress.PostalCode;
                    r["BillingCountry"] = Code(ListNames.Countries, party.BillingAddress.Country);
                }
                r["AccountID"] = Code(ListNames.Accounts, i.AccountID); r["InvoiceDate"] = i.InvoiceDate;
                r["InvoiceType"] = Code(ListNames.InvoiceTypes, i.InvoiceType); r["SelfBillingIndicator"] = Code(ListNames.YesNo, i.SelfBillingIndicator);
                r["TransactionID"] = i.TransactionID; r["Period"] = i.Period; r["PeriodYear"] = i.PeriodYear; r["GLPostingDate"] = i.GLPostingDate;
                r["BranchStoreNumber"] = i.BranchStoreNumber; r["PaymentTerms"] = i.PaymentTerms; r["SourceID"] = i.SourceID;
                r["BatchID"] = i.BatchID; r["SystemID"] = i.SystemID; r["ReceiptNumbers"] = i.ReceiptNumbers;
                if (i.Settlements.FirstOrDefault() is { } s)
                {
                    r["SettlementAmount"] = s.SettlementAmount?.Value; r["SettlementDate"] = s.SettlementDate;
                    r["PaymentMechanism"] = Code(ListNames.PaymentMechanisms, s.PaymentMechanism); r["SettlementDiscount"] = s.SettlementDiscount;
                }
                if (i.Settlements.Count > 1) Lossy("Invoices: more than one settlement");
                if (i.DocumentTotals is { } dt)
                {
                    r["NetTotal"] = dt.NetTotal; r["GrossTotal"] = dt.GrossTotal; r["ShippingCostsAmountTotal"] = dt.ShippingCostsAmountTotal;
                    if (dt.TaxInformationTotals.Count > 0) Lossy("Invoices: document tax totals (recalculated from the lines)");
                }
                if (i.ShipTo is not null || i.ShipFrom is not null) Lossy("Invoices: ShipTo/ShipFrom");

                foreach (var l in i.Lines)
                {
                    var lr = Rows(linesKey).Add();
                    lr["InvoiceNo"] = i.InvoiceNo; lr[partyKey] = party?.ID; lr["LineNumber"] = l.LineNumber;
                    lr["AccountID"] = Code(ListNames.Accounts, l.AccountID); lr["ProductCode"] = l.ProductCode; lr["ProductDescription"] = l.ProductDescription;
                    lr["GoodsServicesID"] = Code(ListNames.GoodsServices, l.GoodsServicesID); lr["Quantity"] = l.Quantity;
                    lr["InvoiceUOM"] = Code(ListNames.UnitsOfMeasure, l.InvoiceUOM); lr["UOMToUOMBaseConversionFactor"] = l.UOMToUOMBaseConversionFactor;
                    lr["UnitPrice"] = l.UnitPrice; lr["TaxPointDate"] = l.TaxPointDate; lr["Description"] = l.Description;
                    Amount(lr, "InvoiceLineAmount", l.InvoiceLineAmount);
                    lr["DebitCreditIndicator"] = Code(ListNames.DebitCredit, l.DebitCreditIndicator);
                    lr["ShippingCostsAmount"] = l.ShippingCostsAmount?.Value;
                    if (l.TaxInformation.FirstOrDefault() is { } tax) Tax(lr, tax);
                    lr["CreditNoteReference"] = l.CreditNoteReference; lr["CreditNoteReason"] = l.CreditNoteReason;
                    if (l.Delivery is { } d)
                    {
                        lr["DeliveryDate"] = d.DeliveryDate; lr["DeliveryFromDate"] = d.FromDate; lr["DeliveryToDate"] = d.ToDate;
                        if (d.MovementReferences.Count > 0) Lossy("Invoice lines: delivery movement references");
                    }
                    if (l.OrderReferences.FirstOrDefault() is { } o) { lr["OrderNumber"] = o.OriginatingON; lr["OrderDate"] = o.OrderDate; }
                    if (l.Analysis.FirstOrDefault() is { } an) { lr["AnalysisType"] = an.AnalysisType; lr["AnalysisID"] = an.AnalysisID; }
                    if (l.ShipTo is not null || l.ShipFrom is not null) Lossy("Invoice lines: ShipTo/ShipFrom");
                    var extra = Math.Max(l.TaxInformation.Count, l.Analysis.Count);
                    for (int k = 1; k < extra; k++)
                    {
                        var c = Rows(linesKey).Add();
                        c["InvoiceNo"] = i.InvoiceNo; c[partyKey] = party?.ID; c["LineNumber"] = l.LineNumber;
                        if (k < l.TaxInformation.Count) Tax(c, l.TaxInformation[k]);
                        if (k < l.Analysis.Count) { c["AnalysisType"] = l.Analysis[k].AnalysisType; c["AnalysisID"] = l.Analysis[k].AnalysisID; }
                        if (string.IsNullOrEmpty(l.LineNumber)) Lossy("Invoice lines: extra tax lines on a line without LineNumber");
                    }
                }
            }
        }

        private void Payments()
        {
            foreach (var p in _f.SourceDocuments.Payments.Payments)
            {
                var r = Rows("Payments").Add();
                r["PaymentRefNo"] = p.PaymentRefNo; r["TransactionID"] = p.TransactionID; r["TransactionDate"] = p.TransactionDate;
                r["PaymentMethod"] = Code(ListNames.PaymentMethods, p.PaymentMethod); r["Description"] = p.Description;
                r["Period"] = p.Period; r["PeriodYear"] = p.PeriodYear; r["BatchID"] = p.BatchID; r["SystemID"] = p.SystemID; r["SourceID"] = p.SourceID;
                if (p.Settlement is { } s)
                {
                    r["PaymentMechanism"] = Code(ListNames.PaymentMechanisms, s.PaymentMechanism); r["SettlementAmount"] = s.SettlementAmount?.Value;
                    r["SettlementDate"] = s.SettlementDate; r["SettlementDiscount"] = s.SettlementDiscount;
                }
                if (p.DocumentTotals is { } dt) { r["NetTotal"] = dt.NetTotal; r["GrossTotal"] = dt.GrossTotal; }
                foreach (var l in p.Lines)
                {
                    var lr = Rows("PaymentLines").Add();
                    lr["PaymentRefNo"] = p.PaymentRefNo; lr["LineNumber"] = l.LineNumber; lr["SourceDocumentID"] = l.SourceDocumentID;
                    lr["AccountID"] = Code(ListNames.Accounts, l.AccountID); lr["CustomerID"] = l.CustomerID; lr["SupplierID"] = l.SupplierID;
                    lr["Description"] = l.Description; lr["TaxPointDate"] = l.TaxPointDate;
                    lr["DebitCreditIndicator"] = Code(ListNames.DebitCredit, l.DebitCreditIndicator);
                    Amount(lr, "PaymentLineAmount", l.PaymentLineAmount);
                    if (l.TaxInformation.FirstOrDefault() is { } tax) Tax(lr, tax);
                    if (l.TaxInformation.Count > 1) Lossy("Payment lines: more than one tax entry");
                    if (l.Analysis.FirstOrDefault() is { } an) { lr["AnalysisType"] = an.AnalysisType; lr["AnalysisID"] = an.AnalysisID; }
                }
            }
        }

        private void Movements()
        {
            foreach (var s in _f.SourceDocuments.MovementOfGoods.StockMovements)
            {
                var r = Rows("StockMovements").Add();
                r["MovementReference"] = s.MovementReference; r["MovementDate"] = s.MovementDate;
                r["MovementType"] = Code(ListNames.StockMovementTypes, s.MovementType); r["DocumentType"] = s.DocumentType;
                r["DocumentNumber"] = s.DocumentNumber; r["DocumentLine"] = s.DocumentLine; r["SourceID"] = s.SourceID; r["SystemID"] = s.SystemID;
                r["MovementPostingDate"] = s.MovementPostingDate; r["MovementPostingTime"] = s.MovementPostingTime; r["TaxPointDate"] = s.TaxPointDate;
                foreach (var l in s.Lines)
                {
                    var lr = Rows("StockMovementLines").Add();
                    lr["MovementReference"] = s.MovementReference; lr["LineNumber"] = l.LineNumber; lr["ProductCode"] = l.ProductCode;
                    lr["StockAccountNo"] = l.StockAccountNo; lr["Quantity"] = l.Quantity; lr["UnitOfMeasure"] = Code(ListNames.UnitsOfMeasure, l.UnitOfMeasure);
                    lr["UOMToUOMPhysicalStockConversionFactor"] = l.UOMToUOMPhysicalStockConversionFactor; lr["BookValue"] = l.BookValue;
                    lr["MovementSubType"] = l.MovementSubType; lr["AccountID"] = Code(ListNames.Accounts, l.AccountID); lr["TransactionID"] = l.TransactionID;
                    lr["CustomerID"] = l.CustomerID; lr["SupplierID"] = l.SupplierID; lr["MovementComments"] = l.MovementComments;
                    if (l.TaxInformation.FirstOrDefault() is { } tax) Tax(lr, tax);
                    if (l.ShipTo is not null || l.ShipFrom is not null) Lossy("Movement lines: ShipTo/ShipFrom");
                }
            }
        }
    }
}
