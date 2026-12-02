using ClosedXML.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Validation;
using L = SaftTransform.Core.Excel.ExcelLayout;

namespace SaftTransform.Core.Excel;

public sealed class ImportResult
{
    public required AuditFile File { get; init; }
    public IssueList Issues { get; init; } = new();
    /// <summary>Number of data rows read per sheet key.</summary>
    public Dictionary<string, int> RowCounts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string? SourcePath { get; init; }
}

/// <summary>Reads a filled template (see <see cref="TemplateWriter"/>) into an <see cref="AuditFile"/>.</summary>
public static class ExcelImporter
{
    public static ImportResult Import(string path, ReportType? expected = null, ReferenceData? reference = null)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var wb = new XLWorkbook(fs);
        return Import(wb, path, expected, reference);
    }

    public static ImportResult Import(XLWorkbook wb, string? path = null, ReportType? expected = null, ReferenceData? reference = null)
    {
        reference ??= ReferenceData.Current;
        var issues = new IssueList();
        var detected = DetectType(wb);
        var type = detected ?? expected ?? ReportType.Monthly;
        if (expected is not null && detected is not null && expected != detected)
            issues.Warning("IMP-TYPE",
                $"Файлът е шаблон за {detected.Value.DisplayBg()} отчет, а е избран {expected.Value.DisplayBg()}. Използва се типът от файла.",
                $"The workbook is a {detected.Value.DisplayEn()} template but {expected.Value.DisplayEn()} was selected. The workbook type is used.");
        if (detected is null)
            issues.Info("IMP-TYPE0", $"Типът на отчета не е посочен във файла — приема се {type.DisplayBg()}.",
                $"The workbook does not state the report type — {type.DisplayEn()} is assumed.");

        var file = new AuditFile { ReportType = type };
        var result = new ImportResult { File = file, Issues = issues, SourcePath = path };
        var ctx = new ImportContext(wb, reference, issues);
        file.Layout = ctx.Layout;

        foreach (var def in Catalog.For(type))
        {
            var rows = def.Kind == SheetKind.Form ? ReadForm(ctx, def) : ReadTable(ctx, def).ToList();
            result.RowCounts[def.Key] = def.Kind == SheetKind.Form ? (rows.Count > 0 ? 1 : 0) : rows.Count;
            Map(ctx, def, rows, file);
        }

        LinkLines(ctx, file);
        file.Header.HeaderComment ??= type.HeaderComment();
        return result;
    }

    /// <summary>Report type from the document property, the header sheet, or the sheets present.</summary>
    public static ReportType? DetectType(XLWorkbook wb)
    {
        var prop = wb.CustomProperties.FirstOrDefault(p => p.Name == L.ReportTypeProperty);
        if (prop is not null && ReportTypeExtensions.FromHeaderComment(prop.Value?.ToString()) is { } t) return t;

        var header = FindSheet(wb, Catalog.Get("Header"));
        if (header is not null)
        {
            var form = FormCells(header);
            if (form.TryGetValue("HeaderComment", out var cell) && CellParser.Text(CellParser.Value(cell)) is { } v
                && ReportTypeExtensions.FromHeaderComment(L.ExtractCode(v)) is { } t2)
                return t2;
        }
        if (FindSheet(wb, Catalog.Get("GeneralLedger")) is not null) return ReportType.Monthly;
        if (FindSheet(wb, Catalog.Get("StockMovements")) is not null || FindSheet(wb, Catalog.Get("PhysicalStock")) is not null) return ReportType.OnDemand;
        if (FindSheet(wb, Catalog.Get("Assets")) is not null) return ReportType.Annual;
        return null;
    }

    // ------------------------------------------------------------------ sheet reading

    internal static IXLWorksheet? FindSheet(XLWorkbook wb, SheetDef def)
    {
        foreach (var ws in wb.Worksheets)
        {
            var n = ws.Name.Trim();
            if (n.Equals(def.Name, StringComparison.OrdinalIgnoreCase) || n.Equals(def.Key, StringComparison.OrdinalIgnoreCase)) return ws;
        }
        return null;
    }

    private static IEnumerable<SheetRow> ReadTable(ImportContext ctx, SheetDef def)
    {
        var ws = FindSheet(ctx.Workbook, def);
        if (ws is null)
        {
            if (!def.Optional)
                ctx.Issues.Warning("IMP-SHEET", $"Липсва лист „{def.Name}“.", $"Sheet '{def.Name}' ({def.TitleEn}) is missing.", def.Name);
            yield break;
        }

        // Find the row with the technical keys (normally row 6).
        var keys = new HashSet<string>(def.Columns.Select(c => c.Key), StringComparer.OrdinalIgnoreCase);
        int keyRow = 0, best = 0;
        Dictionary<int, string> colToKey = new();
        for (int r = 1; r <= 15; r++)
        {
            var map = new Dictionary<int, string>();
            foreach (var cell in ws.Row(r).CellsUsed(XLCellsUsedOptions.Contents))
            {
                var t = CellParser.Text(CellParser.Value(cell));
                if (t is not null && keys.Contains(t) && !map.ContainsValue(t)) map[cell.Address.ColumnNumber] = keys.First(k => k.Equals(t, StringComparison.OrdinalIgnoreCase));
            }
            if (map.Count > best) { best = map.Count; keyRow = r; colToKey = map; }
        }
        if (best == 0)
        {
            ctx.Issues.Error("IMP-KEYS", $"Лист „{def.Name}“: не е намерен редът с техническите ключове (ред {L.KeyRow}). Използвайте шаблона без да изтривате заглавните редове.",
                $"Sheet '{def.Name}': the technical key row (row {L.KeyRow}) was not found. Use the template without deleting its header rows.", def.Name);
            yield break;
        }
        ctx.Layout.SetColumns(ws.Name, colToKey);
        var missing = def.Columns.Where(c => c.Need == Need.Required && !colToKey.ContainsValue(c.Key)).ToList();
        foreach (var c in missing)
            ctx.Issues.Warning("IMP-COL", $"Лист „{def.Name}“: липсва колона „{c.Bg}“ ({c.Key}).", $"Sheet '{def.Name}': column '{c.En}' ({c.Key}) is missing.", def.Name, c.Key);

        foreach (var xlRow in ws.RowsUsed(XLCellsUsedOptions.Contents))
        {
            var r = xlRow.RowNumber();
            if (r <= keyRow) continue;
            var cells = new Dictionary<string, IXLCell>(StringComparer.OrdinalIgnoreCase);
            foreach (var cell in xlRow.CellsUsed(XLCellsUsedOptions.Contents))
                if (colToKey.TryGetValue(cell.Address.ColumnNumber, out var key) && !CellParser.IsBlank(CellParser.Value(cell)))
                    cells[key] = cell;
            if (cells.Count == 0) continue;
            yield return new SheetRow(ctx, def, ws.Name, r, cells);
        }
    }

    /// <summary>Key → value cell of a form sheet (columns "KEY" / "VALUE").</summary>
    private static Dictionary<string, IXLCell> FormCells(IXLWorksheet ws)
    {
        int keyCol = L.FormKeyCol, valueCol = L.FormValueCol, markerRow = L.FormMarkerRow;
        for (int r = 1; r <= 10; r++)
            foreach (var cell in ws.Row(r).CellsUsed(XLCellsUsedOptions.Contents))
            {
                var t = CellParser.Text(CellParser.Value(cell));
                if (t == L.FormKeyMarker) { keyCol = cell.Address.ColumnNumber; markerRow = r; }
                else if (t == L.FormValueMarker) valueCol = cell.Address.ColumnNumber;
            }
        var result = new Dictionary<string, IXLCell>(StringComparer.OrdinalIgnoreCase);
        var last = ws.LastRowUsed(XLCellsUsedOptions.Contents)?.RowNumber() ?? 0;
        for (int r = markerRow + 1; r <= last; r++)
        {
            var key = CellParser.Text(CellParser.Value(ws.Cell(r, keyCol)));
            if (string.IsNullOrEmpty(key)) continue;
            result.TryAdd(key, ws.Cell(r, valueCol));
        }
        return result;
    }

    private static List<SheetRow> ReadForm(ImportContext ctx, SheetDef def)
    {
        var ws = FindSheet(ctx.Workbook, def);
        if (ws is null)
        {
            ctx.Issues.Error("IMP-SHEET", $"Липсва лист „{def.Name}“ с данните за фирмата.", $"Sheet '{def.Name}' with the company details is missing.", def.Name);
            return new();
        }
        var all = FormCells(ws);
        foreach (var (key, cell) in all) ctx.Layout.HeaderCells[key] = $"{ws.Name}!{cell.Address}";
        var cells = all
            .Where(kv => def.Column(kv.Key) is not null && !CellParser.IsBlank(CellParser.Value(kv.Value)))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        return new List<SheetRow> { new(ctx, def, ws.Name, 0, cells) };
    }

    // ------------------------------------------------------------------ mapping

    private static void Map(ImportContext ctx, SheetDef def, List<SheetRow> rows, AuditFile f)
    {
        var m = f.MasterFiles;
        switch (def.Key)
        {
            case "Header":
                if (rows.Count > 0) MapHeader(rows[0], f);
                break;
            case "BankAccounts":
                foreach (var r in rows) f.Header.Company.BankAccounts.Add(ReadBankAccount(r));
                break;
            case "BeneficialOwners":
                foreach (var r in rows)
                    f.Header.Ownership.BeneficialOwners.Add(new BeneficialOwner
                    {
                        SourceRef = r.Ref,
                        NameCyrillicBG = r.Text("NameCyrillicBG"), EGN = r.Text("EGN"), NameLatinForeign = r.Text("NameLatinForeign"),
                        CountryForeign = r.Code("CountryForeign"), CountryForeignCode = r.Code("CountryForeignCode"),
                    });
                break;
            case "UltimateOwners":
                foreach (var r in rows)
                    f.Header.Ownership.UltimateOwners.Add(new UltimateOwner
                    {
                        SourceRef = r.Ref,
                        NameCyrillicBG = r.Text("NameCyrillicBG"), UICBG = r.Text("UICBG"), NameCyrillicForeign = r.Text("NameCyrillicForeign"),
                        NameLatinForeign = r.Text("NameLatinForeign"), CountryForeign = r.Code("CountryForeign"),
                    });
                break;
            case "Accounts":
                foreach (var r in rows)
                    m.GeneralLedgerAccounts.Add(new GeneralLedgerAccount
                    {
                        SourceRef = r.Ref,
                        TaxpayerAccountID = r.Text("TaxpayerAccountID"), AccountID = r.Code("AccountID"), AccountDescription = r.Text("AccountDescription"),
                        AccountType = r.Code("AccountType"), GroupingCategory = r.Text("GroupingCategory"), GroupingCode = r.Text("GroupingCode"),
                        AccountCreationDate = r.Date("AccountCreationDate"),
                        OpeningDebitBalance = r.Dec("OpeningDebitBalance"), OpeningCreditBalance = r.Dec("OpeningCreditBalance"),
                        ClosingDebitBalance = r.Dec("ClosingDebitBalance"), ClosingCreditBalance = r.Dec("ClosingCreditBalance"),
                    });
                break;
            case "Customers":
                foreach (var r in rows)
                    m.Customers.Add(new Customer
                    {
                        SourceRef = r.Ref, Company = ReadCompany(r), CustomerID = r.Text("CustomerID"),
                        SelfBillingIndicator = r.Code("SelfBillingIndicator"), AccountID = r.Code("AccountID"),
                        OpeningDebitBalance = r.Dec("OpeningDebitBalance"), OpeningCreditBalance = r.Dec("OpeningCreditBalance"),
                        ClosingDebitBalance = r.Dec("ClosingDebitBalance"), ClosingCreditBalance = r.Dec("ClosingCreditBalance"),
                    });
                break;
            case "Suppliers":
                foreach (var r in rows)
                    m.Suppliers.Add(new Supplier
                    {
                        SourceRef = r.Ref, Company = ReadCompany(r), SupplierID = r.Text("SupplierID"),
                        SelfBillingIndicator = r.Code("SelfBillingIndicator"), AccountID = r.Code("AccountID"),
                        OpeningDebitBalance = r.Dec("OpeningDebitBalance"), OpeningCreditBalance = r.Dec("OpeningCreditBalance"),
                        ClosingDebitBalance = r.Dec("ClosingDebitBalance"), ClosingCreditBalance = r.Dec("ClosingCreditBalance"),
                    });
                break;
            case "TaxTable":
                foreach (var r in rows)
                {
                    var type = r.Code("TaxType") ?? DeriveTaxType(r.Code("TaxCode"));
                    var entry = m.TaxTable.FirstOrDefault(e => string.Equals(e.TaxType, type, StringComparison.OrdinalIgnoreCase));
                    if (entry is null)
                    {
                        entry = new TaxTableEntry { TaxType = type, Description = r.Text("TaxTypeDescription") };
                        m.TaxTable.Add(entry);
                    }
                    entry.Description ??= r.Text("TaxTypeDescription");
                    var flat = r.Dec("FlatTaxRateAmount");
                    entry.TaxCodeDetails.Add(new TaxCodeDetail
                    {
                        SourceRef = r.Ref,
                        TaxCode = r.Code("TaxCode"), Description = r.Text("Description"), EffectiveDate = r.Date("EffectiveDate"),
                        ExpirationDate = r.Date("ExpirationDate"), TaxPercentage = r.Dec("TaxPercentage"),
                        FlatTaxRate = flat is null ? null : new Amount(flat.Value), BaseRate = r.Dec("BaseRate"),
                        Country = r.Code("Country") ?? "BG", Region = r.Code("Region"),
                    });
                }
                break;
            case "UOMTable":
                foreach (var r in rows)
                    m.UOMTable.Add(new UomEntry { SourceRef = r.Ref, UnitOfMeasure = r.Code("UnitOfMeasure"), Description = r.Text("Description") });
                break;
            case "AnalysisTypes":
                foreach (var r in rows)
                    m.AnalysisTypeTable.Add(new AnalysisTypeEntry
                    {
                        SourceRef = r.Ref, AnalysisType = r.Text("AnalysisType"), AnalysisTypeDescription = r.Text("AnalysisTypeDescription"),
                        AnalysisID = r.Text("AnalysisID"), AnalysisIDDescription = r.Text("AnalysisIDDescription"),
                    });
                break;
            case "MovementTypes":
                foreach (var r in rows)
                    m.MovementTypeTable.Add(new MovementTypeEntry { SourceRef = r.Ref, MovementType = r.Code("MovementType"), Description = r.Text("Description") });
                break;
            case "Products":
                foreach (var r in rows)
                {
                    var p = new Product
                    {
                        SourceRef = r.Ref, ProductCode = r.Text("ProductCode"), Description = r.Text("Description"),
                        GoodsServicesID = r.Code("GoodsServicesID"), ProductGroup = r.Text("ProductGroup"),
                        ProductCommodityCode = r.Code("ProductCommodityCode"), ProductNumberCode = r.Text("ProductNumberCode"),
                        ValuationMethod = r.Text("ValuationMethod"), UOMBase = r.Text("UOMBase"), UOMStandard = r.Code("UOMStandard"),
                        UOMToUOMBaseConversionFactor = r.Dec("UOMToUOMBaseConversionFactor"),
                    };
                    if (r.HasAny("TaxType", "TaxCode"))
                        p.Taxes.Add(new ProductTax { TaxType = r.Code("TaxType") ?? DeriveTaxType(r.Code("TaxCode")), TaxCode = r.Code("TaxCode") });
                    m.Products.Add(p);
                }
                break;
            case "PhysicalStock":
                foreach (var r in rows)
                    m.PhysicalStock.Add(new PhysicalStockEntry
                    {
                        SourceRef = r.Ref, WarehouseID = r.Text("WarehouseID"), LocationID = r.Text("LocationID"), ProductCode = r.Text("ProductCode"),
                        StockAccountNo = r.Text("StockAccountNo"), ProductType = r.Code("ProductType"), ProductStatus = r.Text("ProductStatus"),
                        StockAccountCommodityCode = r.Code("StockAccountCommodityCode"), OwnerID = r.Text("OwnerID"),
                        UOMPhysicalStock = r.Code("UOMPhysicalStock"), UOMToUOMBaseConversionFactor = r.Dec("UOMToUOMBaseConversionFactor"),
                        UnitPriceBegin = r.Dec("UnitPriceBegin"), UnitPriceEnd = r.Dec("UnitPriceEnd"),
                        OpeningStockQuantity = r.Dec("OpeningStockQuantity"), OpeningStockValue = r.Dec("OpeningStockValue"),
                        ClosingStockQuantity = r.Dec("ClosingStockQuantity"), ClosingStockValue = r.Dec("ClosingStockValue"),
                        StockCharacteristic = r.Text("StockCharacteristic"), StockCharacteristicValue = r.Text("StockCharacteristicValue"),
                    });
                break;
            case "Owners":
                foreach (var r in rows)
                    m.Owners.Add(new Owner { SourceRef = r.Ref, Company = ReadCompany(r), OwnerID = r.Text("OwnerID"), AccountID = r.Code("AccountID") });
                break;
            case "Assets":
                foreach (var r in rows) m.Assets.Add(ReadAsset(r));
                break;
            case "GeneralLedger":
                MapGeneralLedger(ctx, rows, f);
                break;
            case "CorrespondingAccounts":
                MapCorrespondingAccounts(rows, f);
                break;
            case "SalesInvoices":
            case "PurchaseInvoices":
                MapInvoiceHeaders(ctx, rows, def.Key == "SalesInvoices", f);
                break;
            case "SalesInvoiceLines":
            case "PurchaseInvoiceLines":
                ctx.PendingInvoiceLines[def.Key == "SalesInvoiceLines"] = rows;
                break;
            case "Payments":
                MapPayments(ctx, rows, f);
                break;
            case "PaymentLines":
                ctx.PendingPaymentLines = rows;
                break;
            case "StockMovements":
                MapStockMovements(ctx, rows, f);
                break;
            case "StockMovementLines":
                ctx.PendingMovementLines = rows;
                break;
            case "AssetTransactions":
                foreach (var r in rows) f.SourceDocuments.AssetTransactions.Transactions.Add(ReadAssetTransaction(r));
                break;
        }
    }

    internal static string? DeriveTaxType(string? taxCode) =>
        taxCode is null ? null : taxCode == "000000" ? "000" : taxCode.Length >= 3 && taxCode.All(char.IsDigit) ? taxCode[..3] : null;

    private static void MapHeader(SheetRow r, AuditFile f)
    {
        var h = f.Header;
        h.HeaderComment = r.Code("HeaderComment");
        h.SelectionCriteria.SelectionStartDate = r.Date("SelectionStartDate");
        h.SelectionCriteria.SelectionEndDate = r.Date("SelectionEndDate");
        h.AuditFileDateCreated = r.Date("AuditFileDateCreated");
        h.AuditFileVersion = r.Text("AuditFileVersion") ?? h.AuditFileVersion;
        h.SoftwareCompanyName = r.Text("SoftwareCompanyName");
        h.SoftwareID = r.Text("SoftwareID");
        h.SoftwareVersion = r.Text("SoftwareVersion");
        h.DefaultCurrencyCode = r.Code("DefaultCurrencyCode") ?? h.DefaultCurrencyCode;
        h.TaxAccountingBasis = r.Code("TaxAccountingBasis") ?? h.TaxAccountingBasis;
        h.TaxEntity = r.Text("TaxEntity");
        h.AuditFileRegion = r.Code("AuditFileRegion");
        h.SegmentIndex = r.Int("SegmentIndex");
        h.TotalSegmentsInSequence = r.Int("TotalSegmentsInSequence");

        var co = h.Company;
        co.RegistrationNumber = r.Text("RegistrationNumber");
        co.Name = r.Text("Name");
        var vat = r.Text("VatNumber");
        if (vat is not null)
            co.TaxRegistrations.Add(new TaxRegistration { TaxRegistrationNumber = vat, TaxType = r.Code("VatTaxType"), TaxAuthority = r.Text("TaxAuthority") });
        h.Ownership.IsPartOfGroup = r.Code("IsPartOfGroup");
        var addr = ReadAddress(r, "");
        if (!addr.IsEmpty) co.Addresses.Add(addr);
        var contact = ReadContact(r);
        if (contact is not null) co.Contacts.Add(contact);
    }

    private static Address ReadAddress(SheetRow r, string prefix) => new()
    {
        StreetName = r.Text(prefix + "StreetName"), Number = r.Text(prefix + "Number"),
        AdditionalAddressDetail = r.Text(prefix + "AdditionalAddressDetail"), Building = r.Text(prefix + "Building"),
        City = r.Text(prefix + "City"), PostalCode = r.Text(prefix + "PostalCode"), Region = r.Code(prefix + "Region"),
        Country = r.Code(prefix + "Country"), AddressType = r.Code(prefix + "AddressType"),
    };

    private static Contact? ReadContact(SheetRow r)
    {
        if (!r.HasAny("ContactFirstName", "ContactLastName", "ContactPosition", "Telephone", "Fax", "Email", "Website")) return null;
        var c = new Contact { Fax = r.Text("Fax") };
        if (r.HasAny("ContactFirstName", "ContactLastName", "ContactPosition"))
        {
            c.ContactPerson = new PersonName { FirstName = r.Text("ContactFirstName"), LastName = r.Text("ContactLastName") };
            if (r.Text("ContactPosition") is { } pos) c.ContactPerson.OtherTitles.Add(pos);
        }
        if (r.Text("Telephone") is { } tel) c.Telephone.Add(tel);
        if (r.Text("Email") is { } mail) c.Email.Add(mail);
        if (r.Text("Website") is { } web) c.Website.Add(web);
        return c;
    }

    private static CompanyInfo ReadCompany(SheetRow r)
    {
        var c = new CompanyInfo
        {
            RegistrationNumber = r.Text("RegistrationNumber"), Name = r.Text("Name"), NameLatin = r.Text("NameLatin"),
            RelatedParty = r.Code("RelatedParty"), RelatedPartyStartDate = r.Date("RelatedPartyStartDate"), RelatedPartyEndDate = r.Date("RelatedPartyEndDate"),
        };
        var a = ReadAddress(r, "");
        if (!a.IsEmpty) c.Addresses.Add(a);
        if (ReadContact(r) is { } contact) c.Contacts.Add(contact);
        if (r.Text("VatNumber") is { } vat) c.TaxRegistrations.Add(new TaxRegistration { TaxRegistrationNumber = vat, TaxType = r.Code("VatTaxType") });
        if (r.Text("IBANNumber") is { } iban) c.BankAccounts.Add(new BankAccount { IBANNumber = iban });
        return c;
    }

    private static BankAccount ReadBankAccount(SheetRow r)
    {
        var b = new BankAccount { SourceRef = r.Ref, IBANNumber = r.Text("IBANNumber"), AccountNumber = r.Text("AccountNumber"), AccountName = r.Text("AccountName") };
        if (r.HasAny("BankRegistrationNumber", "BankName", "BankNameLatin", "BankCountry"))
        {
            b.SortCode = new SortCode { RegistrationNumber = r.Text("BankRegistrationNumber"), Name = r.Text("BankName"), NameLatin = r.Text("BankNameLatin") };
            if (r.Code("BankCountry") is { } country) b.SortCode.AddressCountry.Add(country);
        }
        return b;
    }

    private static readonly string[] SapKeys =
    {
        "SapValuationClass", "AcquisitionAndProductionCostsBegin", "AcquisitionAndProductionCostsEnd", "AssetLifeYear", "AssetLifeMonth",
        "BookValueBegin", "DepreciationMethod", "DepreciationPercentage", "SapDepreciationForPeriod", "SapAccumulatedDepreciation", "BookValueEnd",
        "DapValuationClass", "CategoryTaxDepreciable", "TaxDepreciableValue", "TaxValueAsset", "DapDepreciationForPeriod",
    };

    private static readonly string[] NdaKeys =
    {
        "NDAAcquisitionAndProductionCostsBegin", "NDAAcquisitionAndProductionCostsEnd", "NDAInvestmentSupport", "NDABookValueBegin",
        "RevaluationForPeriod", "NDABookValueEnd",
    };

    private static Asset ReadAsset(SheetRow r)
    {
        var a = new Asset
        {
            SourceRef = r.Ref, AssetID = r.Text("AssetID"), AccountID = r.Code("AccountID"), Description = r.Text("Description"),
            PurchaseOrderDate = r.Date("PurchaseOrderDate"), DateOfAcquisition = r.Date("DateOfAcquisition"), StartUpDate = r.Date("StartUpDate"),
        };
        if (r.HasAny("SupplierName", "SupplierID", "SupplierStreetName", "SupplierNumber", "SupplierCity", "SupplierPostalCode", "SupplierRegion", "SupplierCountry"))
            a.Suppliers.Add(new AssetSupplier
            {
                SupplierName = r.Text("SupplierName"), SupplierID = r.Text("SupplierID"),
                PostalAddress = new Address
                {
                    StreetName = r.Text("SupplierStreetName"), Number = r.Text("SupplierNumber"), City = r.Text("SupplierCity"),
                    PostalCode = r.Text("SupplierPostalCode"), Region = r.Code("SupplierRegion"), Country = r.Code("SupplierCountry"),
                },
            });

        var kind = r.Code("ValuationKind")?.ToUpperInvariant();
        var nda = kind == "N" || (kind is null && r.HasAny(NdaKeys) && !r.HasAny(SapKeys));
        if (nda)
        {
            a.NonDepreciable = new NonDepreciableAssetDetails
            {
                AcquisitionAndProductionCostsBegin = r.Dec("NDAAcquisitionAndProductionCostsBegin"),
                AcquisitionAndProductionCostsEnd = r.Dec("NDAAcquisitionAndProductionCostsEnd"),
                InvestmentSupport = r.Dec("NDAInvestmentSupport"), BookValueBegin = r.Dec("NDABookValueBegin"),
                RevaluationForPeriod = r.Dec("RevaluationForPeriod"), BookValueEnd = r.Dec("NDABookValueEnd"),
            };
            return a;
        }
        var sap = new ValuationSap
        {
            ValuationClass = r.Text("SapValuationClass"),
            AcquisitionAndProductionCostsBegin = r.Dec("AcquisitionAndProductionCostsBegin"),
            AcquisitionAndProductionCostsEnd = r.Dec("AcquisitionAndProductionCostsEnd"),
            InvestmentSupport = r.Dec("InvestmentSupport"), AssetLifeYear = r.Dec("AssetLifeYear"), AssetLifeMonth = r.Dec("AssetLifeMonth"),
            AssetAddition = r.Dec("AssetAddition"), Transfers = r.Dec("Transfers"), AssetDisposal = r.Dec("AssetDisposal"),
            BookValueBegin = r.Dec("BookValueBegin"), DepreciationMethod = r.Text("DepreciationMethod"),
            DepreciationPercentage = r.Dec("DepreciationPercentage"), DepreciationForPeriod = r.Dec("SapDepreciationForPeriod"),
            AppreciationForPeriod = r.Dec("AppreciationForPeriod"), AccumulatedDepreciation = r.Dec("SapAccumulatedDepreciation"),
            BookValueEnd = r.Dec("BookValueEnd"),
        };
        if (r.HasAny("ExtraordinaryDepreciationMethod", "ExtraordinaryDepreciationAmountForPeriod"))
            sap.ExtraordinaryDepreciations.Add(new ExtraordinaryDepreciation
            {
                Method = r.Text("ExtraordinaryDepreciationMethod"), AmountForPeriod = r.Dec("ExtraordinaryDepreciationAmountForPeriod"),
            });
        var dap = new ValuationDap
        {
            ValuationClass = r.Text("DapValuationClass"), CategoryTaxDepreciable = r.Int("CategoryTaxDepreciable"),
            TaxDepreciableValue = r.Dec("TaxDepreciableValue"), AccruedTaxDepreciation = r.Dec("AccruedTaxDepreciation"),
            TaxValueAsset = r.Dec("TaxValueAsset"), AnnualTaxDepreciationRate = r.Dec("AnnualTaxDepreciationRate"),
            MonthChangeAssetValue = r.Text("MonthChangeAssetValue"), MonthSuspensionResumptionAccrual = r.Text("MonthSuspensionResumptionAccrual"),
            MonthWriteOffAccounting = r.Text("MonthWriteOffAccounting"), MonthWriteOffTax = r.Text("MonthWriteOffTax"),
            NumberMonthsDepreciationDuring = r.Int("NumberMonthsDepreciationDuring"), DepreciationForPeriod = r.Dec("DapDepreciationForPeriod"),
            AccumulatedDepreciation = r.Dec("DapAccumulatedDepreciation"), TaxValueEndPeriod = r.Dec("TaxValueEndPeriod"),
        };
        a.Valuations = new AssetValuations { Sap = { sap }, Dap = { dap } };
        return a;
    }

    private static AssetTransaction ReadAssetTransaction(SheetRow r)
    {
        var t = new AssetTransaction
        {
            SourceRef = r.Ref, AssetTransactionID = r.Text("AssetTransactionID"), AssetID = r.Text("AssetID"),
            AssetTransactionType = r.Code("AssetTransactionType"), Description = r.Text("Description"),
            AssetTransactionDate = r.Date("AssetTransactionDate"), TransactionID = r.Text("TransactionID"),
            AssetValuationType = r.Text("AssetValuationType"),
            AcquisitionAndProductionCostsOnTransaction = r.Dec("AcquisitionAndProductionCostsOnTransaction"),
            BookValueOnTransaction = r.Dec("BookValueOnTransaction"), AssetTransactionAmount = r.Dec("AssetTransactionAmount"),
        };
        if (r.HasAny("CounterpartyName", "CounterpartyID", "CounterpartyStreetName", "CounterpartyNumber", "CounterpartyCity", "CounterpartyPostalCode", "CounterpartyRegion", "CounterpartyCountry"))
            t.SupplierCustomer = new AssetCounterparty
            {
                Name = r.Text("CounterpartyName"), ID = r.Text("CounterpartyID"),
                PostalAddress = new Address
                {
                    StreetName = r.Text("CounterpartyStreetName"), Number = r.Text("CounterpartyNumber"), City = r.Text("CounterpartyCity"),
                    PostalCode = r.Text("CounterpartyPostalCode"), Region = r.Code("CounterpartyRegion"), Country = r.Code("CounterpartyCountry"),
                },
            };
        return t;
    }

    private static Amount? ReadAmount(SheetRow r, string valueKey, string currencyKey = "CurrencyCode", string currencyAmountKey = "CurrencyAmount", string rateKey = "ExchangeRate")
    {
        var v = r.Dec(valueKey);
        if (v is null) return null;
        return new Amount { Value = v, CurrencyCode = r.Code(currencyKey), CurrencyAmount = r.Dec(currencyAmountKey), ExchangeRate = r.Dec(rateKey) };
    }

    private static TaxInformation? ReadTax(SheetRow r)
    {
        if (!r.HasAny("TaxType", "TaxCode", "TaxPercentage", "TaxBase", "TaxAmount", "TaxExemptionReason", "TaxDeclarationPeriod")) return null;
        var code = r.Code("TaxCode");
        var amount = r.Dec("TaxAmount");
        return new TaxInformation
        {
            TaxType = r.Code("TaxType") ?? DeriveTaxType(code), TaxCode = code, TaxPercentage = r.Dec("TaxPercentage"),
            TaxBase = r.Dec("TaxBase"), TaxAmount = amount is null ? null : new Amount { Value = amount },
            TaxExemptionReason = r.Text("TaxExemptionReason"), TaxDeclarationPeriod = r.Text("TaxDeclarationPeriod"),
        };
    }

    private static Analysis? ReadAnalysis(SheetRow r) =>
        r.HasAny("AnalysisType", "AnalysisID") ? new Analysis { AnalysisType = r.Text("AnalysisType"), AnalysisID = r.Text("AnalysisID") } : null;

    // ------------------------------------------------------------------ general ledger

    private static void MapGeneralLedger(ImportContext ctx, List<SheetRow> rows, AuditFile f)
    {
        var journals = new Dictionary<string, Journal>(StringComparer.OrdinalIgnoreCase);
        var transactions = new Dictionary<string, (GlTransaction Tx, string JournalKey)>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in rows)
        {
            var txId = r.Text("TransactionID");
            if (txId is null)
            {
                ctx.Issues.Error("IMP-GL-TX", "Редът няма номер на статията (TransactionID).", "The row has no transaction ID.", r.Ref, "TransactionID");
                continue;
            }
            var journalKey = r.Text("JournalID") ?? "";
            if (!transactions.TryGetValue(txId, out var entry))
            {
                if (!journals.TryGetValue(journalKey, out var journal))
                {
                    journal = new Journal { JournalID = r.Text("JournalID"), Description = r.Text("JournalDescription"), Type = r.Text("JournalType") };
                    journals[journalKey] = journal;
                    f.GeneralLedgerEntries.Journals.Add(journal);
                }
                journal.Description ??= r.Text("JournalDescription");
                journal.Type ??= r.Text("JournalType");
                var tx = new GlTransaction
                {
                    SourceRef = r.Ref, TransactionID = txId, Period = r.Int("Period"), PeriodYear = r.Int("PeriodYear"),
                    TransactionDate = r.Date("TransactionDate"), SourceID = r.Text("SourceID"), TransactionType = r.Text("TransactionType"),
                    Description = r.Text("TransactionDescription"), BatchID = r.Text("BatchID"), SystemEntryDate = r.Date("SystemEntryDate"),
                    GLPostingDate = r.Date("GLPostingDate"), CustomerID = r.Text("TransactionCustomerID"), SupplierID = r.Text("TransactionSupplierID"),
                    SystemID = r.Text("SystemID"),
                };
                journal.Transactions.Add(tx);
                entry = (tx, journalKey);
                transactions[txId] = entry;
            }
            else
            {
                var tx = entry.Tx;
                if (!string.Equals(entry.JournalKey, journalKey, StringComparison.OrdinalIgnoreCase) && journalKey.Length > 0)
                    ctx.Issues.Warning("IMP-GL-JR", $"Статия {txId} е в различни дневници ({entry.JournalKey} / {journalKey}) — използва се първият.",
                        $"Transaction {txId} appears in different journals ({entry.JournalKey} / {journalKey}) — the first is used.", r.Ref, "JournalID");
                var date = r.Date("TransactionDate");
                if (date is not null && tx.TransactionDate is not null && date != tx.TransactionDate)
                    ctx.Issues.Warning("IMP-GL-DT", $"Статия {txId}: различна дата на документа на редовете ({L.FormatDate(tx.TransactionDate.Value)} / {L.FormatDate(date.Value)}). Проверете дали номерът на статията е уникален.",
                        $"Transaction {txId}: rows have different document dates. Check that the transaction ID is unique.", r.Ref, "TransactionDate");
                tx.Period ??= r.Int("Period");
                tx.PeriodYear ??= r.Int("PeriodYear");
                tx.TransactionDate ??= date;
                tx.SourceID ??= r.Text("SourceID");
                tx.TransactionType ??= r.Text("TransactionType");
                tx.Description ??= r.Text("TransactionDescription");
                tx.BatchID ??= r.Text("BatchID");
                tx.SystemEntryDate ??= r.Date("SystemEntryDate");
                tx.GLPostingDate ??= r.Date("GLPostingDate");
                tx.CustomerID ??= r.Text("TransactionCustomerID");
                tx.SupplierID ??= r.Text("TransactionSupplierID");
                tx.SystemID ??= r.Text("SystemID");
            }

            var t = entry.Tx;
            var recordId = r.Text("RecordID");
            var debit = ReadAmount(r, "DebitAmount");
            var credit = ReadAmount(r, "CreditAmount");
            var tax = ReadTax(r);
            var analysis = ReadAnalysis(r);

            // Continuation row: same RecordID, no amount → extra tax / analysis for the existing line.
            if (recordId is not null && t.Lines.FirstOrDefault(l => string.Equals(l.RecordID, recordId, StringComparison.OrdinalIgnoreCase)) is { } existing)
            {
                if (debit is null && credit is null && r.Text("TaxpayerAccountID") is null)
                {
                    if (tax is not null) existing.TaxInformation.Add(tax);
                    if (analysis is not null) existing.Analysis.Add(analysis);
                    continue;
                }
                ctx.Issues.Error("IMP-GL-REC", $"Статия {t.TransactionID}: дублиран номер на ред {recordId}.",
                    $"Transaction {t.TransactionID}: duplicate line number (RecordID) {recordId}.", r.Ref, "RecordID", recordId);
            }

            if (debit is not null && credit is not null)
            {
                if (debit.Value == 0m) debit = null;
                else if (credit.Value == 0m) credit = null;
                else
                    ctx.Issues.Error("IMP-GL-DC", "Попълнени са и Дебит, и Кредит. Всеки ред съдържа само една от двете суми.",
                        "Both Debit and Credit are filled. Each line holds only one of the two amounts.", r.Ref, "DebitAmount");
            }
            if (debit is null && credit is null)
                ctx.Issues.Error("IMP-GL-AMT", "Редът няма сума (Дебит или Кредит).", "The line has no amount (Debit or Credit).", r.Ref, "DebitAmount");

            var line = new GlTransactionLine
            {
                SourceRef = r.Ref, RecordID = recordId, TaxpayerAccountID = r.Text("TaxpayerAccountID"), AccountID = r.Code("AccountID"),
                ValueDate = r.Date("ValueDate"), SourceDocumentID = r.Text("SourceDocumentID"), CustomerID = r.Text("CustomerID"),
                SupplierID = r.Text("SupplierID"), Description = r.Text("Description"), DebitAmount = debit,
                CreditAmount = debit is null ? credit : null,
            };
            if (debit is not null && credit is not null) line.CreditAmount = null;
            if (tax is not null) line.TaxInformation.Add(tax);
            if (analysis is not null) line.Analysis.Add(analysis);
            t.Lines.Add(line);
        }
    }

    private static void MapCorrespondingAccounts(List<SheetRow> rows, AuditFile f)
    {
        var map = new Dictionary<string, CorrespondingAccountReport>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            var account = r.Code("AccountID") ?? "";
            var period = r.Int("Period");
            var year = r.Int("PeriodYear");
            var key = $"{account}|{period}|{year}";
            if (!map.TryGetValue(key, out var rep))
            {
                rep = new CorrespondingAccountReport
                {
                    SourceRef = r.Ref, AccountID = r.Code("AccountID"), Period = period, PeriodYear = year,
                    DebitOpeningBalance = r.Dec("DebitOpeningBalance"), CreditOpeningBalance = r.Dec("CreditOpeningBalance"),
                    TotalDebitClosingBalance = r.Dec("TotalDebitClosingBalance"), TotalCreditClosingBalance = r.Dec("TotalCreditClosingBalance"),
                };
                map[key] = rep;
                f.CorrespondingAccounts.Add(rep);
            }
            rep.DebitOpeningBalance ??= r.Dec("DebitOpeningBalance");
            rep.CreditOpeningBalance ??= r.Dec("CreditOpeningBalance");
            rep.TotalDebitClosingBalance ??= r.Dec("TotalDebitClosingBalance");
            rep.TotalCreditClosingBalance ??= r.Dec("TotalCreditClosingBalance");
            if (r.HasAny("CorrespondingAccountID", "DebitTurnover", "CreditTurnover"))
                rep.CorrespondingAccounts.Add(new CorrespondingAccount
                {
                    CorrespondingAccountID = r.Code("CorrespondingAccountID"), DebitTurnover = r.Dec("DebitTurnover"), CreditTurnover = r.Dec("CreditTurnover"),
                });
        }
    }

    // ------------------------------------------------------------------ invoices

    private static void MapInvoiceHeaders(ImportContext ctx, List<SheetRow> rows, bool sales, AuditFile f)
    {
        var section = sales ? f.SourceDocuments.SalesInvoices : f.SourceDocuments.PurchaseInvoices;
        var partyKey = sales ? "CustomerID" : "SupplierID";
        var nameKey = sales ? "CustomerName" : "SupplierName";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            var inv = new Invoice
            {
                SourceRef = r.Ref, InvoiceNo = r.Text("InvoiceNo"), AccountID = r.Code("AccountID"), InvoiceDate = r.Date("InvoiceDate"),
                InvoiceType = r.Code("InvoiceType"), SelfBillingIndicator = r.Code("SelfBillingIndicator"), TransactionID = r.Text("TransactionID"),
                Period = r.Int("Period"), PeriodYear = r.Int("PeriodYear"), GLPostingDate = r.Date("GLPostingDate"),
                BranchStoreNumber = r.Text("BranchStoreNumber"), PaymentTerms = r.Text("PaymentTerms"), SourceID = r.Text("SourceID"),
                BatchID = r.Text("BatchID"), SystemID = r.Text("SystemID"), ReceiptNumbers = r.Text("ReceiptNumbers"),
            };
            var party = new InvoiceParty
            {
                ID = r.Text(partyKey), Name = r.Text(nameKey),
                BillingAddress = new Address
                {
                    StreetName = r.Text("BillingStreetName"), Number = r.Text("BillingNumber"), City = r.Text("BillingCity"),
                    PostalCode = r.Text("BillingPostalCode"), Country = r.Code("BillingCountry"),
                },
            };
            if (sales) inv.CustomerInfo = party; else inv.SupplierInfo = party;

            if (r.HasAny("SettlementAmount", "SettlementDate", "PaymentMechanism", "SettlementDiscount"))
            {
                var amt = r.Dec("SettlementAmount");
                inv.Settlements.Add(new Settlement
                {
                    SettlementAmount = amt is null ? null : new Amount(amt.Value), SettlementDate = r.Date("SettlementDate"),
                    PaymentMechanism = r.Code("PaymentMechanism"), SettlementDiscount = r.Text("SettlementDiscount"),
                });
            }
            if (r.HasAny("NetTotal", "GrossTotal", "ShippingCostsAmountTotal"))
                inv.DocumentTotals = new DocumentTotals
                {
                    NetTotal = r.Dec("NetTotal"), GrossTotal = r.Dec("GrossTotal"), ShippingCostsAmountTotal = r.Dec("ShippingCostsAmountTotal"),
                };

            var key = $"{inv.InvoiceNo}|{party.ID}";
            if (inv.InvoiceNo is not null && !seen.Add(key))
                ctx.Issues.Error("IMP-INV-DUP", $"Документ {inv.InvoiceNo} на {party.ID} е въведен повече от веднъж.",
                    $"Document {inv.InvoiceNo} of {party.ID} is entered more than once.", r.Ref, "InvoiceNo", inv.InvoiceNo);
            section.Invoices.Add(inv);
        }
    }

    private static void LinkInvoiceLines(ImportContext ctx, List<SheetRow> rows, bool sales, AuditFile f)
    {
        var section = sales ? f.SourceDocuments.SalesInvoices : f.SourceDocuments.PurchaseInvoices;
        var partyKey = sales ? "CustomerID" : "SupplierID";
        var byNo = section.Invoices.Where(i => i.InvoiceNo is not null)
            .GroupBy(i => i.InvoiceNo!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (var r in rows)
        {
            var no = r.Text("InvoiceNo");
            var partyId = r.Text(partyKey);
            if (no is null)
            {
                ctx.Issues.Error("IMP-INVL-NO", "Редът няма номер на документа.", "The line has no document number.", r.Ref, "InvoiceNo");
                continue;
            }
            Invoice? inv = null;
            if (byNo.TryGetValue(no, out var candidates))
            {
                if (partyId is not null)
                    inv = candidates.FirstOrDefault(i => string.Equals((sales ? i.CustomerInfo : i.SupplierInfo)?.ID, partyId, StringComparison.OrdinalIgnoreCase));
                else if (candidates.Count == 1)
                    inv = candidates[0];
                else
                {
                    ctx.Issues.Error("IMP-INVL-AMB", $"Документ {no} съществува при няколко контрагента — попълнете идентификатора на контрагента в реда.",
                        $"Document {no} exists for several parties — fill in the party ID on the line.", r.Ref, partyKey, no);
                    continue;
                }
            }
            if (inv is null)
            {
                ctx.Issues.Error("IMP-INVL-ORPH", $"Няма заглавна част за документ {no}{(partyId is null ? "" : " / " + partyId)}.",
                    $"No document header found for {no}{(partyId is null ? "" : " / " + partyId)}.", r.Ref, "InvoiceNo", no);
                continue;
            }

            var lineNo = r.Text("LineNumber");
            var tax = ReadTax(r);
            var analysis = ReadAnalysis(r);
            if (lineNo is not null && inv.Lines.FirstOrDefault(l => string.Equals(l.LineNumber, lineNo, StringComparison.OrdinalIgnoreCase)) is { } existing)
            {
                if (r.Dec("InvoiceLineAmount") is null && r.Text("ProductCode") is null)
                {
                    if (tax is not null) existing.TaxInformation.Add(tax);
                    if (analysis is not null) existing.Analysis.Add(analysis);
                    continue;
                }
                ctx.Issues.Error("IMP-INVL-DUP", $"Документ {no}: дублиран номер на ред {lineNo}.", $"Document {no}: duplicate line number {lineNo}.", r.Ref, "LineNumber", lineNo);
            }

            var line = new InvoiceLine
            {
                SourceRef = r.Ref, LineNumber = lineNo, AccountID = r.Code("AccountID"), ProductCode = r.Text("ProductCode"),
                ProductDescription = r.Text("ProductDescription"), GoodsServicesID = r.Code("GoodsServicesID"), Quantity = r.Dec("Quantity"),
                InvoiceUOM = r.Code("InvoiceUOM"), UOMToUOMBaseConversionFactor = r.Dec("UOMToUOMBaseConversionFactor"),
                UnitPrice = r.Dec("UnitPrice"), TaxPointDate = r.Date("TaxPointDate"), Description = r.Text("Description"),
                InvoiceLineAmount = ReadAmount(r, "InvoiceLineAmount"), DebitCreditIndicator = r.Code("DebitCreditIndicator"),
                CreditNoteReference = r.Text("CreditNoteReference"), CreditNoteReason = r.Text("CreditNoteReason"),
            };
            if (r.Dec("ShippingCostsAmount") is { } ship) line.ShippingCostsAmount = new Amount(ship);
            if (r.HasAny("DeliveryDate", "DeliveryFromDate", "DeliveryToDate"))
                line.Delivery = new Delivery { DeliveryDate = r.Date("DeliveryDate"), FromDate = r.Date("DeliveryFromDate"), ToDate = r.Date("DeliveryToDate") };
            if (r.HasAny("OrderNumber", "OrderDate"))
                line.OrderReferences.Add(new OrderReference { OriginatingON = r.Text("OrderNumber"), OrderDate = r.Date("OrderDate") });
            if (tax is not null) line.TaxInformation.Add(tax);
            if (analysis is not null) line.Analysis.Add(analysis);
            inv.Lines.Add(line);
        }

        foreach (var inv in section.Invoices.Where(i => i.Lines.Count == 0))
            ctx.Issues.Error("IMP-INV-NOLINES", $"Документ {inv.InvoiceNo} няма редове в лист „{(sales ? "Редове продажби" : "Редове покупки")}“.",
                $"Document {inv.InvoiceNo} has no lines on the {(sales ? "sales" : "purchase")} lines sheet.", inv.SourceRef, "InvoiceNo", inv.InvoiceNo);
    }

    // ------------------------------------------------------------------ payments

    private static void MapPayments(ImportContext ctx, List<SheetRow> rows, AuditFile f)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            var p = new Payment
            {
                SourceRef = r.Ref, PaymentRefNo = r.Text("PaymentRefNo"), TransactionID = r.Text("TransactionID"),
                TransactionDate = r.Date("TransactionDate"), PaymentMethod = r.Code("PaymentMethod"), Description = r.Text("Description"),
                Period = r.Int("Period"), PeriodYear = r.Int("PeriodYear"), BatchID = r.Text("BatchID"), SystemID = r.Text("SystemID"),
                SourceID = r.Text("SourceID"),
            };
            if (r.HasAny("PaymentMechanism", "SettlementAmount", "SettlementDate", "SettlementDiscount"))
            {
                var amt = r.Dec("SettlementAmount");
                p.Settlement = new Settlement
                {
                    PaymentMechanism = r.Code("PaymentMechanism"), SettlementAmount = amt is null ? null : new Amount(amt.Value),
                    SettlementDate = r.Date("SettlementDate"), SettlementDiscount = r.Text("SettlementDiscount"),
                };
            }
            if (r.HasAny("NetTotal", "GrossTotal"))
                p.DocumentTotals = new DocumentTotals { NetTotal = r.Dec("NetTotal"), GrossTotal = r.Dec("GrossTotal") };
            if (p.PaymentRefNo is not null && !seen.Add(p.PaymentRefNo))
                ctx.Issues.Error("IMP-PAY-DUP", $"Номерът на плащане {p.PaymentRefNo} се повтаря. Редовете се свързват по този номер — направете го уникален (напр. с наставка).",
                    $"Payment reference {p.PaymentRefNo} is repeated. Lines are linked by it — make it unique (e.g. add a suffix).", r.Ref, "PaymentRefNo", p.PaymentRefNo);
            f.SourceDocuments.Payments.Payments.Add(p);
        }
    }

    private static void LinkPaymentLines(ImportContext ctx, List<SheetRow> rows, AuditFile f)
    {
        var byRef = new Dictionary<string, Payment>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in f.SourceDocuments.Payments.Payments)
            if (p.PaymentRefNo is not null) byRef.TryAdd(p.PaymentRefNo, p);
        foreach (var r in rows)
        {
            var refNo = r.Text("PaymentRefNo");
            if (refNo is null || !byRef.TryGetValue(refNo, out var p))
            {
                ctx.Issues.Error("IMP-PAYL-ORPH", $"Няма плащане с номер {refNo} в лист „Плащания“.", $"No payment with reference {refNo} on the Payments sheet.", r.Ref, "PaymentRefNo", refNo);
                continue;
            }
            var line = new PaymentLine
            {
                SourceRef = r.Ref, LineNumber = r.Text("LineNumber"), SourceDocumentID = r.Text("SourceDocumentID"), AccountID = r.Code("AccountID"),
                CustomerID = r.Text("CustomerID"), SupplierID = r.Text("SupplierID"), Description = r.Text("Description"),
                TaxPointDate = r.Date("TaxPointDate"), DebitCreditIndicator = r.Code("DebitCreditIndicator"),
                PaymentLineAmount = ReadAmount(r, "PaymentLineAmount"),
            };
            if (ReadTax(r) is { } tax) line.TaxInformation.Add(tax);
            if (ReadAnalysis(r) is { } an) line.Analysis.Add(an);
            p.Lines.Add(line);
        }
        foreach (var p in f.SourceDocuments.Payments.Payments.Where(p => p.Lines.Count == 0))
            ctx.Issues.Error("IMP-PAY-NOLINES", $"Плащане {p.PaymentRefNo} няма редове в лист „Редове плащания“.",
                $"Payment {p.PaymentRefNo} has no lines on the payment lines sheet.", p.SourceRef, "PaymentRefNo", p.PaymentRefNo);
    }

    // ------------------------------------------------------------------ stock movements

    private static void MapStockMovements(ImportContext ctx, List<SheetRow> rows, AuditFile f)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            var s = new StockMovement
            {
                SourceRef = r.Ref, MovementReference = r.Text("MovementReference"), MovementDate = r.Date("MovementDate"),
                MovementType = r.Code("MovementType"), DocumentType = r.Text("DocumentType"), DocumentNumber = r.Text("DocumentNumber"),
                DocumentLine = r.Text("DocumentLine"), SourceID = r.Text("SourceID"), SystemID = r.Text("SystemID"),
                MovementPostingDate = r.Date("MovementPostingDate"), MovementPostingTime = r.Time("MovementPostingTime"),
                TaxPointDate = r.Date("TaxPointDate"),
            };
            if (s.MovementReference is not null && !seen.Add(s.MovementReference))
                ctx.Issues.Error("IMP-MG-DUP", $"Номерът на движението {s.MovementReference} се повтаря.", $"Movement reference {s.MovementReference} is repeated.", r.Ref, "MovementReference", s.MovementReference);
            f.SourceDocuments.MovementOfGoods.StockMovements.Add(s);
        }
    }

    private static void LinkMovementLines(ImportContext ctx, List<SheetRow> rows, AuditFile f)
    {
        var byRef = new Dictionary<string, StockMovement>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in f.SourceDocuments.MovementOfGoods.StockMovements)
            if (s.MovementReference is not null) byRef.TryAdd(s.MovementReference, s);
        foreach (var r in rows)
        {
            var refNo = r.Text("MovementReference");
            if (refNo is null || !byRef.TryGetValue(refNo, out var s))
            {
                ctx.Issues.Error("IMP-MGL-ORPH", $"Няма движение с номер {refNo} в лист „Складови движения“.", $"No movement {refNo} on the stock movements sheet.", r.Ref, "MovementReference", refNo);
                continue;
            }
            var line = new StockMovementLine
            {
                SourceRef = r.Ref, LineNumber = r.Text("LineNumber"), ProductCode = r.Text("ProductCode"), StockAccountNo = r.Text("StockAccountNo"),
                Quantity = r.Dec("Quantity"), UnitOfMeasure = r.Code("UnitOfMeasure"),
                UOMToUOMPhysicalStockConversionFactor = r.Dec("UOMToUOMPhysicalStockConversionFactor"), BookValue = r.Dec("BookValue"),
                MovementSubType = r.Text("MovementSubType"), AccountID = r.Code("AccountID"), TransactionID = r.Text("TransactionID"),
                CustomerID = r.Text("CustomerID"), SupplierID = r.Text("SupplierID"), MovementComments = r.Text("MovementComments"),
            };
            if (ReadTax(r) is { } tax) line.TaxInformation.Add(tax);
            s.Lines.Add(line);
        }
        foreach (var s in f.SourceDocuments.MovementOfGoods.StockMovements.Where(s => s.Lines.Count == 0))
            ctx.Issues.Error("IMP-MG-NOLINES", $"Движение {s.MovementReference} няма редове.", $"Movement {s.MovementReference} has no lines.", s.SourceRef, "MovementReference", s.MovementReference);
    }

    private static void LinkLines(ImportContext ctx, AuditFile f)
    {
        foreach (var (sales, rows) in ctx.PendingInvoiceLines) LinkInvoiceLines(ctx, rows, sales, f);
        if (f.ReportType == ReportType.Monthly) LinkPaymentLines(ctx, ctx.PendingPaymentLines ?? new(), f);
        if (f.ReportType == ReportType.OnDemand) LinkMovementLines(ctx, ctx.PendingMovementLines ?? new(), f);
    }
}

/// <summary>State shared while importing one workbook.</summary>
internal sealed class ImportContext
{
    public ImportContext(XLWorkbook wb, ReferenceData reference, IssueList issues)
    {
        Workbook = wb;
        Reference = reference;
        Issues = issues;
        Lists = Catalog.AllLists(reference);
    }

    public XLWorkbook Workbook { get; }
    public SourceLayout Layout { get; } = new();
    public ReferenceData Reference { get; }
    public IssueList Issues { get; }
    public IReadOnlyDictionary<string, IReadOnlyList<CodeItem>> Lists { get; }
    public Dictionary<bool, List<SheetRow>> PendingInvoiceLines { get; } = new();
    public List<SheetRow>? PendingPaymentLines { get; set; }
    public List<SheetRow>? PendingMovementLines { get; set; }

    private readonly Dictionary<string, (Dictionary<string, string> ByCode, Dictionary<string, string> ByName)> _index = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Canonical code for a list value: exact or case-insensitive code, zero-padded code, or the item name.</summary>
    public string Canonical(string list, string value)
    {
        if (!Lists.TryGetValue(list, out var items)) return value;
        if (!_index.TryGetValue(list, out var idx))
        {
            var byCode = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in items)
            {
                byCode.TryAdd(i.Code, i.Code);
                if (!string.IsNullOrWhiteSpace(i.Name)) byName.TryAdd(i.Name.Trim(), i.Code);
                if (!string.IsNullOrWhiteSpace(i.NameEn)) byName.TryAdd(i.NameEn.Trim(), i.Code);
            }
            idx = (byCode, byName);
            _index[list] = idx;
        }
        if (idx.ByCode.TryGetValue(value, out var c)) return c;
        if (value.Length is > 0 and < 8 && value != "0" && value.All(char.IsDigit))
            for (int len = value.Length + 1; len <= 8; len++)
                if (idx.ByCode.TryGetValue(value.PadLeft(len, '0'), out c)) return c;
        if (idx.ByName.TryGetValue(value, out c)) return c;
        return value;
    }
}

/// <summary>One data row of a sheet (or the whole Header form) with typed accessors that report parse errors.</summary>
internal sealed class SheetRow
{
    private readonly ImportContext _ctx;
    private readonly SheetDef _def;
    private readonly Dictionary<string, IXLCell> _cells;

    public SheetRow(ImportContext ctx, SheetDef def, string sheet, int row, Dictionary<string, IXLCell> cells)
    {
        _ctx = ctx;
        _def = def;
        Sheet = sheet;
        Number = row;
        _cells = cells;
    }

    public string Sheet { get; }
    public int Number { get; }

    /// <summary>"Sheet!Row" for table rows; for the form the first cell is used.</summary>
    public string Ref => Number > 0 ? $"{Sheet}!{Number}" : _cells.Values.FirstOrDefault() is { } c ? $"{Sheet}!{c.Address}" : Sheet;

    private string CellRef(string key, IXLCell cell) => $"{Sheet}!{cell.Address}";

    public bool Has(string key) => _cells.ContainsKey(key);

    public bool HasAny(params string[] keys) => keys.Any(_cells.ContainsKey);

    private void ParseError(string key, IXLCell cell, string bg, string en, string? value) =>
        _ctx.Issues.Error("IMP-FMT", $"{Label(key, true)}: {bg}", $"{Label(key, false)}: {en}", CellRef(key, cell), key, value);

    private string Label(string key, bool bg) => _def.Column(key) is { } c ? (bg ? c.Bg : c.En) : key;

    public string? Text(string key)
    {
        if (!_cells.TryGetValue(key, out var cell)) return null;
        var t = CellParser.Text(CellParser.Value(cell));
        if (t is null) return null;
        if (_def.Column(key)?.List is { } list && t.Contains(L.Separator, StringComparison.Ordinal))
            t = _ctx.Canonical(list, L.ExtractCode(t));
        return t;
    }

    public string? Code(string key)
    {
        if (!_cells.TryGetValue(key, out var cell)) return null;
        var t = CellParser.Text(CellParser.Value(cell));
        if (t is null) return null;
        var code = L.ExtractCode(t);
        return _def.Column(key)?.List is { } list ? _ctx.Canonical(list, code) : code;
    }

    public decimal? Dec(string key)
    {
        if (!_cells.TryGetValue(key, out var cell)) return null;
        var v = CellParser.Value(cell);
        var col = _def.Column(key);
        switch (v.Type)
        {
            case XLDataType.Number:
                var d = CellParser.ToDecimal(v.GetNumber());
                if (col?.Type == ColType.Percent && CellParser.IsPercentFormat(cell)) d *= 100m;
                return d;
            case XLDataType.Text:
                var t = CellParser.CleanText(v.GetText());
                if (t.Length == 0) return null;
                if (col?.List is not null && t.Contains(L.Separator, StringComparison.Ordinal)) t = L.ExtractCode(t);
                if (CellParser.TryParseNumber(t, out var parsed)) return parsed;
                ParseError(key, cell, "невалидно число.", "invalid number.", t);
                return null;
            case XLDataType.Boolean:
                return v.GetBoolean() ? 1 : 0;
            case XLDataType.Blank:
                return null;
            default:
                ParseError(key, cell, "очаква се число.", "a number is expected.", CellParser.Text(v));
                return null;
        }
    }

    public long? Int(string key)
    {
        var d = Dec(key);
        if (d is null) return null;
        if (d != decimal.Truncate(d.Value))
        {
            ParseError(key, _cells[key], "очаква се цяло число.", "a whole number is expected.", d.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return (long)decimal.Round(d.Value);
        }
        return (long)d.Value;
    }

    public DateOnly? Date(string key)
    {
        if (!_cells.TryGetValue(key, out var cell)) return null;
        var v = CellParser.Value(cell);
        switch (v.Type)
        {
            case XLDataType.DateTime:
                return DateOnly.FromDateTime(v.GetDateTime());
            case XLDataType.Number:
                var n = v.GetNumber();
                if (n is >= 1 and < 2958466) return DateOnly.FromDateTime(DateTime.FromOADate(n));
                break;
            case XLDataType.Text:
                if (CellParser.TryParseDate(v.GetText(), out var d)) return d;
                break;
            case XLDataType.Blank:
                return null;
        }
        ParseError(key, cell, "невалидна дата (очаква се дд.мм.гггг).", "invalid date (dd.mm.yyyy expected).", CellParser.Text(v));
        return null;
    }

    public TimeOnly? Time(string key)
    {
        if (!_cells.TryGetValue(key, out var cell)) return null;
        var v = CellParser.Value(cell);
        switch (v.Type)
        {
            case XLDataType.TimeSpan:
                return TimeOnly.FromTimeSpan(v.GetTimeSpan());
            case XLDataType.DateTime:
                return TimeOnly.FromDateTime(v.GetDateTime());
            case XLDataType.Number:
                var n = v.GetNumber();
                if (n is >= 0 and < 1) return TimeOnly.FromTimeSpan(TimeSpan.FromDays(n));
                break;
            case XLDataType.Text:
                if (CellParser.TryParseTime(v.GetText(), out var t)) return t;
                break;
            case XLDataType.Blank:
                return null;
        }
        ParseError(key, cell, "невалиден час (очаква се чч:мм:сс).", "invalid time (hh:mm:ss expected).", CellParser.Text(v));
        return null;
    }
}
