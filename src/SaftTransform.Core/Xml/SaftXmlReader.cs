using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using SaftTransform.Core.Model;
using F = SaftTransform.Core.Xml.SaftFormat;

namespace SaftTransform.Core.Xml;

/// <summary>
/// Reads a Bulgarian SAF-T XML file into an <see cref="AuditFile"/> (the reverse of <see cref="SaftXmlWriter"/>).
/// Declared control totals are kept so that they can be checked. Source references are "XML!line".
/// </summary>
public sealed class SaftXmlReader
{
    private readonly XNamespace _ns;

    private SaftXmlReader(XNamespace ns) => _ns = ns;

    public static AuditFile Read(string path)
    {
        using var fs = File.OpenRead(path);
        return Read(fs);
    }

    public static AuditFile Read(Stream stream)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
        using var xr = XmlReader.Create(stream, settings);
        var doc = XDocument.Load(xr, LoadOptions.SetLineInfo);
        var root = doc.Root ?? throw new InvalidDataException("The XML file is empty.");
        if (root.Name.LocalName != "AuditFile") throw new InvalidDataException($"The root element is <{root.Name.LocalName}>, not <AuditFile>.");
        return new SaftXmlReader(root.Name.Namespace).ReadAuditFile(root);
    }

    // ------------------------------------------------------------------ primitives

    private XElement? E(XElement? parent, string name) => parent?.Element(_ns + name);
    private IEnumerable<XElement> Es(XElement? parent, string name) => parent?.Elements(_ns + name) ?? Enumerable.Empty<XElement>();
    private string? S(XElement? parent, string name) => E(parent, name)?.Value;

    private static string Ref(XElement e) => e is IXmlLineInfo li && li.HasLineInfo() ? $"XML!{li.LineNumber}" : "XML";

    private DateOnly? D(XElement? parent, string name)
    {
        var s = S(parent, name)?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        if (DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return DateOnly.FromDateTime(dt);
        return null;
    }

    private TimeOnly? T(XElement? parent, string name)
    {
        var s = S(parent, name)?.Trim();
        return string.IsNullOrEmpty(s) ? null : TimeOnly.TryParse(s, CultureInfo.InvariantCulture, out var t) ? t : null;
    }

    private decimal? M(XElement? parent, string name)
    {
        var s = S(parent, name)?.Trim();
        return string.IsNullOrEmpty(s) ? null
            : decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private long? I(XElement? parent, string name)
    {
        var s = S(parent, name)?.Trim();
        return string.IsNullOrEmpty(s) ? null
            : long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v
            : decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (long)d : null;
    }

    private Amount? Amt(XElement? parent, string name)
    {
        var e = E(parent, name);
        if (e is null) return null;
        return new Amount { Value = M(e, "Amount"), CurrencyCode = S(e, "CurrencyCode"), CurrencyAmount = M(e, "CurrencyAmount"), ExchangeRate = M(e, "ExchangeRate") };
    }

    private Address Addr(XElement e) => new()
    {
        StreetName = S(e, "StreetName"), Number = S(e, "Number"), AdditionalAddressDetail = S(e, "AdditionalAddressDetail"),
        Building = S(e, "Building"), City = S(e, "City"), PostalCode = S(e, "PostalCode"), Region = S(e, "Region"),
        Country = S(e, "Country"), AddressType = S(e, "AddressType"),
    };

    private Contact Contact(XElement e)
    {
        var c = new Contact { Fax = S(e, "Fax") };
        if (E(e, "ContactPerson") is { } p)
        {
            c.ContactPerson = new PersonName
            {
                Title = S(p, "Title"), FirstName = S(p, "FirstName"), Initials = S(p, "Initials"), LastNamePrefix = S(p, "LastNamePrefix"),
                LastName = S(p, "LastName"), BirthName = S(p, "BirthName"), Salutation = S(p, "Salutation"),
                OtherTitles = Es(p, "OtherTitles").Select(x => x.Value).ToList(),
            };
        }
        c.Telephone = Es(e, "Telephone").Select(x => x.Value).ToList();
        c.Email = Es(e, "Email").Select(x => x.Value).ToList();
        c.Website = Es(e, "Website").Select(x => x.Value).ToList();
        return c;
    }

    private TaxRegistration TaxReg(XElement e) => new()
    {
        TaxRegistrationNumber = S(e, "TaxRegistrationNumber"), TaxType = S(e, "TaxType"), TaxNumber = S(e, "TaxNumber"),
        TaxAuthority = E(e, "TaxAuthority") is { } ta ? ta.Value : null, TaxVerificationDate = D(e, "TaxVerificationDate"),
    };

    private BankAccount Bank(XElement e)
    {
        var b = new BankAccount { SourceRef = Ref(e), IBANNumber = S(e, "IBANNumber"), AccountNumber = S(e, "AccountNumber"), AccountName = S(e, "AccountName") };
        if (E(e, "SortCode") is { } sc)
            b.SortCode = new SortCode
            {
                RegistrationNumber = S(sc, "RegistrationNumber"), Name = S(sc, "Name"), NameLatin = S(sc, "NameLatin"),
                AddressCountry = Es(sc, "AddressCountry").Select(x => x.Value).ToList(),
                Contacts = Es(sc, "Contact").Select(Contact).ToList(),
            };
        return b;
    }

    private CompanyInfo Company(XElement? e)
    {
        if (e is null) return new CompanyInfo();
        return new CompanyInfo
        {
            RegistrationNumber = S(e, "RegistrationNumber"), Name = S(e, "Name"), NameLatin = S(e, "NameLatin"),
            Addresses = Es(e, "Address").Select(Addr).ToList(),
            Contacts = Es(e, "Contact").Select(Contact).ToList(),
            TaxRegistrations = Es(e, "TaxRegistration").Select(TaxReg).ToList(),
            BankAccounts = Es(e, "BankAccount").Select(Bank).ToList(),
            RelatedParty = S(e, "RelatedParty"), RelatedPartyStartDate = D(e, "RelatedPartyStartDate"), RelatedPartyEndDate = D(e, "RelatedPartyEndDate"),
        };
    }

    private TaxInformation Tax(XElement e) => new()
    {
        TaxType = S(e, "TaxType"), TaxCode = S(e, "TaxCode"), TaxPercentage = M(e, "TaxPercentage"), TaxBase = M(e, "TaxBase"),
        TaxBaseDescription = S(e, "TaxBaseDescription"), TaxAmount = Amt(e, "TaxAmount"), TaxExemptionReason = S(e, "TaxExemptionReason"),
        TaxDeclarationPeriod = S(e, "TaxDeclarationPeriod"),
    };

    private Analysis Analysis(XElement e) => new() { AnalysisType = S(e, "AnalysisType"), AnalysisID = S(e, "AnalysisID"), AnalysisAmount = Amt(e, "AnalysisAmount") };

    private ShippingPoint? Ship(XElement? e)
    {
        if (e is null) return null;
        return new ShippingPoint
        {
            DeliveryID = S(e, "DeliveryID"), DeliveryDate = D(e, "DeliveryDate"), WarehouseID = S(e, "WarehouseID"), LocationID = S(e, "LocationID"),
            UCR = S(e, "UCR"), Address = E(e, "Address") is { } a ? Addr(a) : null,
        };
    }

    // ------------------------------------------------------------------ document

    private AuditFile ReadAuditFile(XElement root)
    {
        var f = new AuditFile();
        var header = E(root, "Header");
        f.Header = ReadHeader(header);
        f.ReportType = ReportTypeExtensions.FromHeaderComment(f.Header.HeaderComment)
            ?? (E(root, "MasterFilesOnDemand") is not null ? ReportType.OnDemand
                : E(root, "MasterFilesAnnual") is not null ? ReportType.Annual : ReportType.Monthly);

        var mf = E(root, "MasterFilesMonthly") ?? E(root, "MasterFilesOnDemand") ?? E(root, "MasterFilesAnnual");
        ReadMasterFiles(mf, f.MasterFiles);

        if (E(root, "CorrespondingAccountsReport") is { } car)
            foreach (var r in Es(car, "CorrespondingAccountReport"))
                f.CorrespondingAccounts.Add(new CorrespondingAccountReport
                {
                    SourceRef = Ref(r), LineNo = I(r, "LineNo"), Period = I(r, "Period"), PeriodYear = I(r, "PeriodYear"), AccountID = S(r, "AccountID"),
                    DebitOpeningBalance = M(r, "DebitOpeningBalance"), CreditOpeningBalance = M(r, "CreditOpeningBalance"),
                    CorrespondingAccounts = Es(r, "CorrespondingAccountStructure").Select(c => new CorrespondingAccount
                    {
                        CorrespondingAccountID = S(c, "CorrespondingAccountID"), DebitTurnover = M(c, "DebitTurnover"), CreditTurnover = M(c, "CreditTurnover"),
                    }).ToList(),
                    TotalDebitClosingBalance = M(r, "TotalDebitClosingBalance"), TotalCreditClosingBalance = M(r, "TotalCreditClosingBalance"),
                });

        if (E(root, "GeneralLedgerEntries") is { } gl) f.GeneralLedgerEntries = ReadGl(gl);

        var sd = E(root, "SourceDocumentsMonthly") ?? E(root, "SourceDocumentsOnDemand") ?? E(root, "SourceDocumentsAnnual");
        if (sd is not null)
        {
            if (E(sd, "SalesInvoices") is { } si) f.SourceDocuments.SalesInvoices = ReadInvoices(si, sales: true);
            if (E(sd, "PurchaseInvoices") is { } pi) f.SourceDocuments.PurchaseInvoices = ReadInvoices(pi, sales: false);
            if (E(sd, "Payments") is { } pay) f.SourceDocuments.Payments = ReadPayments(pay);
            if (E(sd, "MovementOfGoods") is { } mg) f.SourceDocuments.MovementOfGoods = ReadMovements(mg);
            if (E(sd, "AssetTransactions") is { } at) f.SourceDocuments.AssetTransactions = ReadAssetTransactions(at);
        }
        return f;
    }

    private Header ReadHeader(XElement? h)
    {
        var header = new Header
        {
            AuditFileVersion = S(h, "AuditFileVersion"), AuditFileCountry = S(h, "AuditFileCountry"), AuditFileRegion = S(h, "AuditFileRegion"),
            AuditFileDateCreated = D(h, "AuditFileDateCreated"), SoftwareCompanyName = S(h, "SoftwareCompanyName"), SoftwareID = S(h, "SoftwareID"),
            SoftwareVersion = S(h, "SoftwareVersion"), DefaultCurrencyCode = S(h, "DefaultCurrencyCode"), HeaderComment = E(h, "HeaderComment")?.Value,
            SegmentIndex = I(h, "SegmentIndex"), TotalSegmentsInSequence = I(h, "TotalSegmentsInsequence") ?? I(h, "TotalSegmentsInSequence"),
            TaxAccountingBasis = S(h, "TaxAccountingBasis"), TaxEntity = S(h, "TaxEntity"),
        };
        if (E(h, "Company") is { } c)
            header.Company = new CompanyHeader
            {
                RegistrationNumber = S(c, "RegistrationNumber"), Name = S(c, "Name"),
                Addresses = Es(c, "Address").Select(Addr).ToList(), Contacts = Es(c, "Contact").Select(Contact).ToList(),
                TaxRegistrations = Es(c, "TaxRegistration").Select(TaxReg).ToList(), BankAccounts = Es(c, "BankAccount").Select(Bank).ToList(),
            };
        if (E(h, "Ownership") is { } o)
        {
            header.Ownership.IsPartOfGroup = S(o, "IsPartOfGroup");
            var bn = Es(o, "BeneficialOwnerNameCyrillicBG").Select(x => x.Value).ToList();
            var be = Es(o, "BeneficialOwnerEGN").Select(x => x.Value).ToList();
            var bl = Es(o, "BeneficialOwnerNameLatinForeign").Select(x => x.Value).ToList();
            var bc = Es(o, "BeneficialCountryForeign").Select(x => x.Value).ToList();
            var bcc = Es(o, "BeneficialCountryForeignCode").Select(x => x.Value).ToList();
            var n = new[] { bn.Count, be.Count, bl.Count, bc.Count, bcc.Count }.Max();
            for (int i = 0; i < n; i++)
                header.Ownership.BeneficialOwners.Add(new BeneficialOwner
                {
                    NameCyrillicBG = At(bn, i), EGN = At(be, i), NameLatinForeign = At(bl, i), CountryForeign = At(bc, i), CountryForeignCode = At(bcc, i),
                });
            var un = Es(o, "UltimateOwnerNameCyrillicBG").Select(x => x.Value).ToList();
            var uu = Es(o, "UltimateOwnerUICBG").Select(x => x.Value).ToList();
            var uf = Es(o, "UltimateOwnerNameCyrillicForeign").Select(x => x.Value).ToList();
            var ul = Es(o, "UltimateOwnerNameLatinForeign").Select(x => x.Value).ToList();
            var uc = Es(o, "CountryForeign").Select(x => x.Value).ToList();
            n = new[] { un.Count, uu.Count, uf.Count, ul.Count, uc.Count }.Max();
            for (int i = 0; i < n; i++)
                header.Ownership.UltimateOwners.Add(new UltimateOwner
                {
                    NameCyrillicBG = At(un, i), UICBG = At(uu, i), NameCyrillicForeign = At(uf, i), NameLatinForeign = At(ul, i), CountryForeign = At(uc, i),
                });
        }
        if (E(h, "SelectionCriteria") is { } s)
            header.SelectionCriteria = new SelectionCriteria
            {
                TaxReportingJurisdiction = S(s, "TaxReportingJurisdiction"), CompanyEntity = S(s, "CompanyEntity"),
                SelectionStartDate = D(s, "SelectionStartDate"), SelectionEndDate = D(s, "SelectionEndDate"),
                PeriodStart = I(s, "PeriodStart"), PeriodStartYear = I(s, "PeriodStartYear"), PeriodEnd = I(s, "PeriodEnd"), PeriodEndYear = I(s, "PeriodEndYear"),
                DocumentType = S(s, "DocumentType"), OtherCriteria = Es(s, "OtherCriteria").Select(x => x.Value).ToList(),
            };
        return header;
    }

    private static string? At(List<string> list, int i) => i < list.Count ? list[i] : null;

    private void ReadMasterFiles(XElement? mf, MasterFiles m)
    {
        if (mf is null) return;
        foreach (var a in Es(E(mf, "GeneralLedgerAccounts"), "Account"))
            m.GeneralLedgerAccounts.Add(new GeneralLedgerAccount
            {
                SourceRef = Ref(a), AccountID = S(a, "AccountID"), AccountDescription = S(a, "AccountDescription"), TaxpayerAccountID = S(a, "TaxpayerAccountID"),
                GroupingCategory = S(a, "GroupingCategory"), GroupingCode = S(a, "GroupingCode"), AccountType = S(a, "AccountType"),
                AccountCreationDate = D(a, "AccountCreationDate"),
                OpeningDebitBalance = M(a, "OpeningDebitBalance"), OpeningCreditBalance = M(a, "OpeningCreditBalance"),
                ClosingDebitBalance = M(a, "ClosingDebitBalance"), ClosingCreditBalance = M(a, "ClosingCreditBalance"),
            });
        foreach (var c in Es(E(mf, "Customers"), "Customer"))
            m.Customers.Add(new Customer
            {
                SourceRef = Ref(c), Company = Company(E(c, "CompanyStructure")), CustomerID = S(c, "CustomerID"), SelfBillingIndicator = S(c, "SelfBillingIndicator"),
                AccountID = S(c, "AccountID"), OpeningDebitBalance = M(c, "OpeningDebitBalance"), OpeningCreditBalance = M(c, "OpeningCreditBalance"),
                ClosingDebitBalance = M(c, "ClosingDebitBalance"), ClosingCreditBalance = M(c, "ClosingCreditBalance"),
            });
        foreach (var s in Es(E(mf, "Suppliers"), "Supplier"))
            m.Suppliers.Add(new Supplier
            {
                SourceRef = Ref(s), Company = Company(E(s, "CompanyStructure")), SupplierID = S(s, "SupplierID"), SelfBillingIndicator = S(s, "SelfBillingIndicator"),
                AccountID = S(s, "AccountID"), OpeningDebitBalance = M(s, "OpeningDebitBalance"), OpeningCreditBalance = M(s, "OpeningCreditBalance"),
                ClosingDebitBalance = M(s, "ClosingDebitBalance"), ClosingCreditBalance = M(s, "ClosingCreditBalance"),
            });
        foreach (var t in Es(E(mf, "TaxTable"), "TaxTableEntry"))
            m.TaxTable.Add(new TaxTableEntry
            {
                TaxType = S(t, "TaxType"), Description = S(t, "Description"),
                TaxCodeDetails = Es(t, "TaxCodeDetails").Select(d => new TaxCodeDetail
                {
                    SourceRef = Ref(d), TaxCode = S(d, "TaxCode"), EffectiveDate = D(d, "EffectiveDate"), ExpirationDate = D(d, "ExpirationDate"),
                    Description = S(d, "Description"), TaxPercentage = M(d, "TaxPercentage"), FlatTaxRate = Amt(d, "FlatTaxRate"),
                    BaseRate = M(d, "BaseRate"), Country = S(d, "Country"), Region = S(d, "Region"),
                }).ToList(),
            });
        foreach (var u in Es(E(mf, "UOMTable"), "UOMTableEntry"))
            m.UOMTable.Add(new UomEntry { SourceRef = Ref(u), UnitOfMeasure = S(u, "UnitOfMeasure"), Description = S(u, "Description") });
        foreach (var a in Es(E(mf, "AnalysisTypeTable"), "AnalysisTypeTableEntry"))
            m.AnalysisTypeTable.Add(new AnalysisTypeEntry
            {
                SourceRef = Ref(a), AnalysisType = S(a, "AnalysisType"), AnalysisTypeDescription = S(a, "AnalysisTypeDescription"),
                AnalysisID = S(a, "AnalysisID"), AnalysisIDDescription = S(a, "AnalysisIDDescription"),
            });
        foreach (var t in Es(E(mf, "MovementTypeTable"), "MovementTypeTableEntry"))
            m.MovementTypeTable.Add(new MovementTypeEntry { SourceRef = Ref(t), MovementType = S(t, "MovementType"), Description = S(t, "Description") });
        foreach (var p in Es(E(mf, "Products"), "Product"))
            m.Products.Add(new Product
            {
                SourceRef = Ref(p), ProductCode = S(p, "ProductCode"), GoodsServicesID = S(p, "GoodsServicesID"), ProductGroup = S(p, "ProductGroup"),
                Description = S(p, "Description"), ProductCommodityCode = S(p, "ProductCommodityCode"), ProductNumberCode = S(p, "ProductNumberCode"),
                ValuationMethod = S(p, "ValuationMethod"), UOMBase = S(p, "UOMBase"), UOMStandard = S(p, "UOMStandard"),
                UOMToUOMBaseConversionFactor = M(p, "UOMToUOMBaseConversionFactor"),
                Taxes = Es(p, "Tax").Select(t => new ProductTax { TaxType = S(t, "TaxType"), TaxCode = S(t, "TaxCode") }).ToList(),
            });
        foreach (var p in Es(E(mf, "PhysicalStock"), "PhysicalStockEntry"))
        {
            var ch = E(p, "StockCharacteristics");
            m.PhysicalStock.Add(new PhysicalStockEntry
            {
                SourceRef = Ref(p), WarehouseID = S(p, "WarehouseID"), LocationID = S(p, "LocationID"), ProductCode = S(p, "ProductCode"),
                StockAccountNo = S(p, "StockAccountNo"), ProductType = S(p, "ProductType"), ProductStatus = S(p, "ProductStatus"),
                StockAccountCommodityCode = S(p, "StockAccountCommodityCode"), OwnerID = S(p, "OwnerID"), UOMPhysicalStock = S(p, "UOMPhysicalStock"),
                UOMToUOMBaseConversionFactor = M(p, "UOMToUOMBaseConversionFactor"), UnitPriceBegin = M(p, "UnitPriceBegin"), UnitPriceEnd = M(p, "UnitPriceEnd"),
                OpeningStockQuantity = M(p, "OpeningStockQuantity"), OpeningStockValue = M(p, "OpeningStockValue"),
                ClosingStockQuantity = M(p, "ClosingStockQuantity"), ClosingStockValue = M(p, "ClosingStockValue"),
                StockCharacteristic = S(ch, "StockCharacteristic"), StockCharacteristicValue = S(ch, "StockCharacteristicValue"),
            });
        }
        foreach (var o in Es(E(mf, "Owners"), "Owner"))
            m.Owners.Add(new Owner { SourceRef = Ref(o), Company = Company(E(o, "CompanyStructure")), OwnerID = S(o, "OwnerID"), AccountID = S(o, "AccountID") });
        foreach (var a in Es(E(mf, "Assets"), "Asset")) m.Assets.Add(ReadAsset(a));
    }

    private Asset ReadAsset(XElement a)
    {
        var asset = new Asset
        {
            SourceRef = Ref(a), AssetID = S(a, "AssetID"), AccountID = S(a, "AccountID"), Description = S(a, "Description"),
            Suppliers = Es(a, "AssetSupplier").Select(s => new AssetSupplier
            {
                SupplierName = S(s, "SupplierName"), SupplierID = S(s, "SupplierID"),
                PostalAddress = E(s, "PostalAddress") is { } pa ? Addr(pa) : new Address(),
            }).ToList(),
            PurchaseOrderDate = D(a, "PurchaseOrderDate"), DateOfAcquisition = D(a, "DateOfAcquisition"), StartUpDate = D(a, "StartUpDate"),
        };
        if (E(a, "NonDepreciableAssetDetails") is { } n)
        {
            asset.NonDepreciable = new NonDepreciableAssetDetails
            {
                AcquisitionAndProductionCostsBegin = M(n, "NDAAcquisitionAndProductionCostsBegin"), AcquisitionAndProductionCostsEnd = M(n, "NDAAcquisitionAndProductionCostsEnd"),
                InvestmentSupport = M(n, "NDAInvestmentSupport"), BookValueBegin = M(n, "NDABookValueBegin"),
                RevaluationForPeriod = M(n, "RevaluationForPeriod"), BookValueEnd = M(n, "NDABookValueEnd"),
            };
        }
        else if (E(a, "Valuations") is { } v)
        {
            asset.Valuations = new AssetValuations
            {
                Sap = Es(v, "ValuationSAP").Select(s => new ValuationSap
                {
                    ValuationClass = S(s, "ValuationClass"), AcquisitionAndProductionCostsBegin = M(s, "AcquisitionAndProductionCostsBegin"),
                    AcquisitionAndProductionCostsEnd = M(s, "AcquisitionAndProductionCostsEnd"), InvestmentSupport = M(s, "InvestmentSupport"),
                    AssetLifeYear = M(s, "AssetLifeYear"), AssetLifeMonth = M(s, "AssetLifeMonth"), AssetAddition = M(s, "AssetAddition"),
                    Transfers = M(s, "Transfers"), AssetDisposal = M(s, "AssetDisposal"), BookValueBegin = M(s, "BookValueBegin"),
                    DepreciationMethod = S(s, "DepreciationMethod"), DepreciationPercentage = M(s, "DepreciationPercentage"),
                    DepreciationForPeriod = M(s, "DepreciationForPeriod"), AppreciationForPeriod = M(s, "AppreciationForPeriod"),
                    ExtraordinaryDepreciations = Es(E(s, "ExtraordinaryDepreciationsForPeriod"), "ExtraordinaryDepreciationForPeriod")
                        .Select(x => new ExtraordinaryDepreciation { Method = S(x, "ExtraordinaryDepreciationMethod"), AmountForPeriod = M(x, "ExtraordinaryDepreciationAmountForPeriod") })
                        .ToList(),
                    AccumulatedDepreciation = M(s, "AccumulatedDepreciation"), BookValueEnd = M(s, "BookValueEnd"),
                }).ToList(),
                Dap = Es(v, "ValuationDAP").Select(d => new ValuationDap
                {
                    ValuationClass = S(d, "ValuationClass"), CategoryTaxDepreciable = I(d, "CategoryTaxDepreciable"),
                    TaxDepreciableValue = M(d, "TaxDepreciableValue"), AccruedTaxDepreciation = M(d, "AccruedTaxDepreciation"),
                    TaxValueAsset = M(d, "TaxValueAsset"), AnnualTaxDepreciationRate = M(d, "AnnualTaxDepreciationRate"),
                    MonthChangeAssetValue = S(d, "MonthChangeAssetValue"), MonthSuspensionResumptionAccrual = S(d, "MonthSuspensionResumptionAccrual"),
                    MonthWriteOffAccounting = S(d, "MonthWriteOffAccounting"), MonthWriteOffTax = S(d, "MonthWriteOffTax"),
                    NumberMonthsDepreciationDuring = I(d, "NumberMonthsDepreciationDuring"), DepreciationForPeriod = M(d, "DepreciationForPeriod"),
                    AccumulatedDepreciation = M(d, "AccumulatedDepreciation"), TaxValueEndPeriod = M(d, "TaxValueEndPeriod"),
                }).ToList(),
            };
        }
        return asset;
    }

    private GeneralLedgerEntries ReadGl(XElement gl)
    {
        var g = new GeneralLedgerEntries
        {
            Declared = new ControlTotals { NumberOfEntries = I(gl, "NumberOfEntries"), TotalDebit = M(gl, "TotalDebit"), TotalCredit = M(gl, "TotalCredit") },
        };
        foreach (var j in Es(gl, "Journal"))
        {
            var journal = new Journal { JournalID = S(j, "JournalID"), Description = S(j, "Description"), Type = S(j, "Type") };
            foreach (var t in Es(j, "Transaction"))
            {
                var tx = new GlTransaction
                {
                    SourceRef = Ref(t), TransactionID = S(t, "TransactionID"), Period = I(t, "Period"), PeriodYear = I(t, "PeriodYear"),
                    TransactionDate = D(t, "TransactionDate"), SourceID = S(t, "SourceID"), TransactionType = S(t, "TransactionType"),
                    Description = S(t, "Description"), BatchID = S(t, "BatchID"), SystemEntryDate = D(t, "SystemEntryDate"),
                    GLPostingDate = D(t, "GLPostingDate"), CustomerID = S(t, "CustomerID"), SupplierID = S(t, "SupplierID"), SystemID = S(t, "SystemID"),
                };
                foreach (var l in Es(t, "TransactionLine"))
                    tx.Lines.Add(new GlTransactionLine
                    {
                        SourceRef = Ref(l), RecordID = S(l, "RecordID"), AccountID = S(l, "AccountID"), TaxpayerAccountID = S(l, "TaxpayerAccountID"),
                        Analysis = Es(l, "Analysis").Select(Analysis).ToList(), ValueDate = D(l, "ValueDate"), SourceDocumentID = S(l, "SourceDocumentID"),
                        CustomerID = S(l, "CustomerID"), SupplierID = S(l, "SupplierID"), Description = S(l, "Description"),
                        DebitAmount = Amt(l, "DebitAmount"), CreditAmount = Amt(l, "CreditAmount"),
                        TaxInformation = Es(l, "TaxInformation").Select(Tax).ToList(),
                    });
                journal.Transactions.Add(tx);
            }
            g.Journals.Add(journal);
        }
        return g;
    }

    private InvoiceSection ReadInvoices(XElement section, bool sales)
    {
        var s = new InvoiceSection
        {
            Declared = new ControlTotals { NumberOfEntries = I(section, "NumberOfEntries"), TotalDebit = M(section, "TotalDebit"), TotalCredit = M(section, "TotalCredit") },
        };
        foreach (var i in Es(section, "Invoice"))
        {
            var inv = new Invoice
            {
                SourceRef = Ref(i), InvoiceNo = S(i, "InvoiceNo"), AccountID = S(i, "AccountID"), BranchStoreNumber = S(i, "BranchStoreNumber"),
                Period = I(i, "Period"), PeriodYear = I(i, "PeriodYear"), InvoiceDate = D(i, "InvoiceDate"), InvoiceType = S(i, "InvoiceType"),
                ShipTo = Ship(E(i, "ShipTo")), ShipFrom = Ship(E(i, "ShipFrom")), PaymentTerms = S(i, "PaymentTerms"),
                SelfBillingIndicator = S(i, "SelfBillingIndicator"), SourceID = S(i, "SourceID"), GLPostingDate = D(i, "GLPostingDate"),
                BatchID = S(i, "BatchID"), SystemID = S(i, "SystemID"), TransactionID = S(i, "TransactionID"), ReceiptNumbers = S(i, "ReceiptNumbers"),
            };
            if (E(i, "CustomerInfo") is { } ci)
                inv.CustomerInfo = new InvoiceParty { ID = S(ci, "CustomerID"), Name = S(ci, "Name"), BillingAddress = E(ci, "BillingAddress") is { } ba ? Addr(ba) : new Address() };
            if (E(i, "SupplierInfo") is { } si)
                inv.SupplierInfo = new InvoiceParty { ID = S(si, "SupplierID"), Name = S(si, "Name"), BillingAddress = E(si, "BillingAddress") is { } ba ? Addr(ba) : new Address() };
            foreach (var l in Es(i, "InvoiceLine"))
            {
                var line = new InvoiceLine
                {
                    SourceRef = Ref(l), LineNumber = S(l, "LineNumber"), AccountID = S(l, "AccountID"), Analysis = Es(l, "Analysis").Select(Analysis).ToList(),
                    OrderReferences = Es(l, "OrderReferences").Select(o => new OrderReference { OriginatingON = S(o, "OriginatingON"), OrderDate = D(o, "OrderDate") }).ToList(),
                    ShipTo = Ship(E(l, "ShipTo")), ShipFrom = Ship(E(l, "ShipFrom")), GoodsServicesID = S(l, "GoodsServicesID"),
                    ProductCode = S(l, "ProductCode"), ProductDescription = S(l, "ProductDescription"), Quantity = M(l, "Quantity"),
                    InvoiceUOM = S(l, "InvoiceUOM"), UOMToUOMBaseConversionFactor = M(l, "UOMToUOMBaseConversionFactor"), UnitPrice = M(l, "UnitPrice"),
                    TaxPointDate = D(l, "TaxPointDate"), Description = S(l, "Description"), InvoiceLineAmount = Amt(l, "InvoiceLineAmount"),
                    DebitCreditIndicator = S(l, "DebitCreditIndicator"), ShippingCostsAmount = Amt(l, "ShippingCostsAmount"),
                    TaxInformation = Es(l, "TaxInformation").Select(Tax).ToList(),
                };
                if (E(l, "Delivery") is { } d)
                {
                    line.Delivery = new Delivery
                    {
                        MovementReferences = Es(d, "MovementReference").Select(x => x.Value).ToList(), DeliveryDate = D(d, "DeliveryDate"),
                        FromDate = D(E(d, "DeliveryPeriod"), "FromDate"), ToDate = D(E(d, "DeliveryPeriod"), "ToDate"),
                    };
                }
                if (E(E(l, "References"), "CreditNote") is { } cn)
                {
                    line.CreditNoteReference = S(cn, "Reference");
                    line.CreditNoteReason = S(cn, "Reason");
                }
                inv.Lines.Add(line);
            }
            foreach (var st in Es(i, "InvoiceSettlement"))
                inv.Settlements.Add(new Settlement
                {
                    SettlementDiscount = S(st, "SettlementDiscount"), SettlementAmount = Amt(st, "SettlementAmount"),
                    SettlementDate = D(st, "SettlementDate"), PaymentMechanism = S(st, "PaymentMechanism"),
                });
            if (E(i, "InvoiceDocumentTotals") is { } dt)
                inv.DocumentTotals = new DocumentTotals
                {
                    TaxInformationTotals = Es(dt, "TaxInformationTotals").Select(Tax).ToList(), ShippingCostsAmountTotal = M(dt, "ShippingCostsAmountTotal"),
                    NetTotal = M(dt, "NetTotal"), GrossTotal = M(dt, "GrossTotal"),
                };
            s.Invoices.Add(inv);
        }
        return s;
    }

    private PaymentSection ReadPayments(XElement section)
    {
        var s = new PaymentSection
        {
            Declared = new ControlTotals { NumberOfEntries = I(section, "NumberOfEntries"), TotalDebit = M(section, "TotalDebit"), TotalCredit = M(section, "TotalCredit") },
        };
        foreach (var p in Es(section, "Payment"))
        {
            var pay = new Payment
            {
                SourceRef = Ref(p), PaymentRefNo = S(p, "PaymentRefNo"), Period = I(p, "Period"), PeriodYear = I(p, "PeriodYear"),
                TransactionID = S(p, "TransactionID"), TransactionDate = D(p, "TransactionDate"), PaymentMethod = S(p, "PaymentMethod"),
                Description = S(p, "Description"), BatchID = S(p, "BatchID"), SystemID = S(p, "SystemID"), SourceID = S(p, "SourceID"),
            };
            foreach (var l in Es(p, "PaymentLine"))
                pay.Lines.Add(new PaymentLine
                {
                    SourceRef = Ref(l), LineNumber = S(l, "LineNumber"), SourceDocumentID = S(l, "SourceDocumentID"), AccountID = S(l, "AccountID"),
                    Analysis = Es(l, "Analysis").Select(Analysis).ToList(), CustomerID = S(l, "CustomerID"), SupplierID = S(l, "SupplierID"),
                    TaxPointDate = D(l, "TaxPointDate"), Description = S(l, "Description"), DebitCreditIndicator = S(l, "DebitCreditIndicator"),
                    PaymentLineAmount = Amt(l, "PaymentLineAmount"), TaxInformation = Es(l, "TaxInformation").Select(Tax).ToList(),
                });
            if (E(p, "PaymentSettlement") is { } st)
                pay.Settlement = new Settlement
                {
                    SettlementDiscount = S(st, "SettlementDiscount"), SettlementAmount = Amt(st, "SettlementAmount"),
                    SettlementDate = D(st, "SettlementDate"), PaymentMechanism = S(st, "PaymentMechanism"),
                };
            if (E(p, "PaymentDocumentTotals") is { } dt)
                pay.DocumentTotals = new DocumentTotals
                {
                    TaxInformationTotals = Es(dt, "TaxInformationTotals").Select(Tax).ToList(), NetTotal = M(dt, "NetTotal"), GrossTotal = M(dt, "GrossTotal"),
                };
            s.Payments.Add(pay);
        }
        return s;
    }

    private MovementOfGoods ReadMovements(XElement mg)
    {
        var m = new MovementOfGoods
        {
            DeclaredNumberOfMovementLines = I(mg, "NumberOfMovementLines"),
            DeclaredTotalQuantityReceived = M(mg, "TotalQuantityReceived"),
            DeclaredTotalQuantityIssued = M(mg, "TotalQuantityIssued"),
        };
        foreach (var s in Es(mg, "StockMovement"))
        {
            var dr = E(s, "DocumentReference");
            var sm = new StockMovement
            {
                SourceRef = Ref(s), MovementReference = S(s, "MovementReference"), MovementDate = D(s, "MovementDate"),
                MovementPostingDate = D(s, "MovementPostingDate"), MovementPostingTime = T(s, "MovementPostingTime"), TaxPointDate = D(s, "TaxPointDate"),
                MovementType = S(s, "MovementType"), SourceID = S(s, "SourceID"), SystemID = S(s, "SystemID"),
                DocumentType = S(dr, "DocumentType"), DocumentNumber = S(dr, "DocumentNumber"), DocumentLine = S(dr, "DocumentLine"),
            };
            foreach (var l in Es(s, "StockMovementLine"))
                sm.Lines.Add(new StockMovementLine
                {
                    SourceRef = Ref(l), LineNumber = S(l, "LineNumber"), AccountID = S(l, "AccountID"), TransactionID = S(l, "TransactionID"),
                    CustomerID = S(l, "CustomerID"), SupplierID = S(l, "SupplierID"), ShipTo = Ship(E(l, "ShipTo")), ShipFrom = Ship(E(l, "ShipFrom")),
                    ProductCode = S(l, "ProductCode"), StockAccountNo = S(l, "StockAccountNo"), Quantity = M(l, "Quantity"),
                    UnitOfMeasure = S(l, "UnitOfMeasure"), UOMToUOMPhysicalStockConversionFactor = M(l, "UOMToUOMPhysicalStockConversionFactor"),
                    BookValue = M(l, "BookValue"), MovementSubType = S(l, "MovementSubType"), MovementComments = S(l, "MovementComments"),
                    TaxInformation = Es(l, "TaxInformation").Select(Tax).ToList(),
                });
            m.StockMovements.Add(sm);
        }
        return m;
    }

    private AssetTransactionSection ReadAssetTransactions(XElement at)
    {
        var s = new AssetTransactionSection { DeclaredNumberOfAssetTransactions = I(at, "NumberOfAssetTransactions") };
        foreach (var t in Es(at, "AssetTransaction"))
        {
            var v = E(E(t, "AssetTransactionValuations"), "AssetTransactionValuation");
            var tx = new AssetTransaction
            {
                SourceRef = Ref(t), AssetTransactionID = S(t, "AssetTransactionID"), AssetID = S(t, "AssetID"),
                AssetTransactionType = S(t, "AssetTransactionType"), Description = S(t, "Description"),
                AssetTransactionDate = D(t, "AssetTransactionDate"), TransactionID = S(t, "TransactionID"),
                AssetValuationType = S(v, "AssetValuationType"), AcquisitionAndProductionCostsOnTransaction = M(v, "AcquisitionAndProductionCostsOnTransaction"),
                BookValueOnTransaction = M(v, "BookValueOnTransaction"), AssetTransactionAmount = M(v, "AssetTransactionAmount"),
            };
            if (E(t, "AssetSupplierCustomer") is { } sc)
                tx.SupplierCustomer = new AssetCounterparty
                {
                    Name = S(sc, "SupplierCustomerName"), ID = S(sc, "SupplierCustomerID"),
                    PostalAddress = E(sc, "PostalAddress") is { } pa ? Addr(pa) : new Address(),
                };
            s.Transactions.Add(tx);
        }
        return s;
    }
}
