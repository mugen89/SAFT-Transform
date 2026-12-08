using System.Text;
using System.Xml;
using SaftTransform.Core.Model;
using F = SaftTransform.Core.Xml.SaftFormat;

namespace SaftTransform.Core.Xml;

/// <summary>
/// Serialises an <see cref="AuditFile"/> to Bulgarian SAF-T XML (schema 1.0.3) in exact XSD element order.
/// Optional elements without a value are omitted; mandatory elements are always written so that
/// missing data shows up in XSD validation instead of being silently dropped.
/// Control totals left empty in the model are calculated here.
/// </summary>
public sealed class SaftXmlWriter
{
    private readonly XmlWriter _w;

    private SaftXmlWriter(XmlWriter w) => _w = w;

    public static XmlWriterSettings Settings(bool indent = true) => new()
    {
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        Indent = indent,
        IndentChars = "\t",
        NewLineChars = "\r\n",
        CheckCharacters = true,
    };

    public static void Write(AuditFile file, Stream output, bool indent = true)
    {
        using var xw = XmlWriter.Create(output, Settings(indent));
        new SaftXmlWriter(xw).WriteAuditFile(file);
        xw.Flush();
    }

    public static byte[] ToBytes(AuditFile file, bool indent = true)
    {
        using var ms = new MemoryStream();
        Write(file, ms, indent);
        return ms.ToArray();
    }

    public static void WriteFile(AuditFile file, string path, bool indent = true)
    {
        using var fs = File.Create(path);
        Write(file, fs, indent);
    }

    // ------------------------------------------------------------------ primitives

    private void Start(string name) => _w.WriteStartElement(F.Prefix, name, F.Namespace);
    private void End() => _w.WriteEndElement();

    private void Req(string name, string? value)
    {
        Start(name);
        _w.WriteString(Clean(value ?? ""));
        End();
    }

    private void Opt(string name, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        Req(name, value);
    }

    private void ReqDate(string name, DateOnly? d) => Req(name, d is null ? "" : F.Date(d.Value));
    private void OptDate(string name, DateOnly? d) { if (d is not null) Req(name, F.Date(d.Value)); }
    private void ReqMoney(string name, decimal? v) => Req(name, v is null ? "" : F.Money(v.Value));
    private void OptMoney(string name, decimal? v) { if (v is not null) Req(name, F.Money(v.Value)); }
    private void ReqQty(string name, decimal? v) => Req(name, v is null ? "" : F.Quantity(v.Value));
    private void ReqDec(string name, decimal? v) => Req(name, v is null ? "" : F.Decimal(v.Value));
    private void OptDec(string name, decimal? v) { if (v is not null) Req(name, F.Decimal(v.Value)); }
    private void ReqInt(string name, long? v) => Req(name, v is null ? "" : F.Integer(v.Value));
    private void OptInt(string name, long? v) { if (v is not null) Req(name, F.Integer(v.Value)); }

    /// <summary>Removes characters that are not allowed in XML 1.0.</summary>
    private static string Clean(string s)
    {
        if (s.All(XmlConvert.IsXmlChar)) return s;
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) if (XmlConvert.IsXmlChar(c)) sb.Append(c);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ document

    private void WriteAuditFile(AuditFile f)
    {
        _w.WriteStartDocument();
        Start("AuditFile");
        _w.WriteAttributeString("xmlns", F.Prefix, null, F.Namespace);
        _w.WriteAttributeString("xmlns", "xsi", null, "http://www.w3.org/2001/XMLSchema-instance");

        WriteHeader(f.Header);

        switch (f.ReportType)
        {
            case ReportType.Monthly:
                WriteMasterFilesMonthly(f.MasterFiles);
                if (f.CorrespondingAccounts.Count > 0) WriteCorrespondingAccounts(f.CorrespondingAccounts);
                WriteGeneralLedgerEntries(f.GeneralLedgerEntries);
                Start("SourceDocumentsMonthly");
                WriteInvoices("SalesInvoices", f.SourceDocuments.SalesInvoices, sales: true);
                WritePayments(f.SourceDocuments.Payments);
                WriteInvoices("PurchaseInvoices", f.SourceDocuments.PurchaseInvoices, sales: false);
                End();
                break;
            case ReportType.OnDemand:
                WriteMasterFilesOnDemand(f.MasterFiles);
                Start("SourceDocumentsOnDemand");
                WriteMovementOfGoods(f.SourceDocuments.MovementOfGoods);
                End();
                break;
            case ReportType.Annual:
                WriteMasterFilesAnnual(f.MasterFiles);
                Start("SourceDocumentsAnnual");
                WriteAssetTransactions(f.SourceDocuments.AssetTransactions);
                End();
                break;
        }

        End();
        _w.WriteEndDocument();
    }

    // ------------------------------------------------------------------ header

    private void WriteHeader(Header h)
    {
        Start("Header");
        Req("AuditFileVersion", h.AuditFileVersion);
        Opt("AuditFileCountry", h.AuditFileCountry);
        Opt("AuditFileRegion", h.AuditFileRegion);
        ReqDate("AuditFileDateCreated", h.AuditFileDateCreated);
        Req("SoftwareCompanyName", h.SoftwareCompanyName);
        Req("SoftwareID", h.SoftwareID);
        Req("SoftwareVersion", h.SoftwareVersion);

        Start("Company");
        Req("RegistrationNumber", h.Company.RegistrationNumber);
        Req("Name", h.Company.Name);
        foreach (var a in h.Company.Addresses) WriteAddress("Address", a);
        foreach (var c in h.Company.Contacts) WriteContact("Contact", c);
        foreach (var t in h.Company.TaxRegistrations) WriteTaxRegistration(t);
        foreach (var b in h.Company.BankAccounts) WriteBankAccount(b);
        End();

        WriteOwnership(h.Ownership);

        Req("DefaultCurrencyCode", h.DefaultCurrencyCode);
        WriteSelectionCriteria(h.SelectionCriteria);
        Opt("HeaderComment", h.HeaderComment);
        OptInt("SegmentIndex", h.SegmentIndex);
        OptInt("TotalSegmentsInsequence", h.TotalSegmentsInSequence);
        Req("TaxAccountingBasis", h.TaxAccountingBasis);
        Opt("TaxEntity", h.TaxEntity);
        End();
    }

    private void WriteOwnership(Ownership o)
    {
        Start("Ownership");
        Req("IsPartOfGroup", o.IsPartOfGroup);
        foreach (var b in o.BeneficialOwners) Req("BeneficialOwnerNameCyrillicBG", b.NameCyrillicBG);
        foreach (var b in o.BeneficialOwners) Req("BeneficialOwnerEGN", b.EGN);
        foreach (var b in o.BeneficialOwners) Req("BeneficialOwnerNameLatinForeign", b.NameLatinForeign);
        foreach (var b in o.BeneficialOwners) Req("BeneficialCountryForeign", b.CountryForeign);
        foreach (var b in o.BeneficialOwners) Req("BeneficialCountryForeignCode", b.CountryForeignCode);
        var ult = o.UltimateOwners.Count > 0 ? o.UltimateOwners : new List<UltimateOwner> { new() };
        foreach (var u in ult) Req("UltimateOwnerNameCyrillicBG", u.NameCyrillicBG);
        foreach (var u in ult) Req("UltimateOwnerUICBG", u.UICBG);
        foreach (var u in ult) Req("UltimateOwnerNameCyrillicForeign", u.NameCyrillicForeign);
        foreach (var u in ult) Req("UltimateOwnerNameLatinForeign", u.NameLatinForeign);
        foreach (var u in ult) Req("CountryForeign", u.CountryForeign);
        End();
    }

    private void WriteSelectionCriteria(SelectionCriteria s)
    {
        Start("SelectionCriteria");
        Opt("TaxReportingJurisdiction", s.TaxReportingJurisdiction);
        Opt("CompanyEntity", s.CompanyEntity);
        if (s.SelectionStartDate is not null || s.SelectionEndDate is not null || s.PeriodStart is null)
        {
            ReqDate("SelectionStartDate", s.SelectionStartDate);
            ReqDate("SelectionEndDate", s.SelectionEndDate);
        }
        else
        {
            ReqInt("PeriodStart", s.PeriodStart);
            ReqInt("PeriodStartYear", s.PeriodStartYear);
            ReqInt("PeriodEnd", s.PeriodEnd);
            ReqInt("PeriodEndYear", s.PeriodEndYear);
        }
        Opt("DocumentType", s.DocumentType);
        foreach (var o in s.OtherCriteria) Opt("OtherCriteria", o);
        End();
    }

    // ------------------------------------------------------------------ structures

    private void WriteAddress(string element, Address a)
    {
        Start(element);
        Opt("StreetName", a.StreetName);
        Opt("Number", a.Number);
        Opt("AdditionalAddressDetail", a.AdditionalAddressDetail);
        Opt("Building", a.Building);
        Req("City", a.City);
        Opt("PostalCode", a.PostalCode);
        Opt("Region", a.Region);
        Req("Country", a.Country);
        Opt("AddressType", a.AddressType);
        End();
    }

    private void WritePersonName(PersonName p)
    {
        Start("ContactPerson");
        Opt("Title", p.Title);
        Req("FirstName", p.FirstName);
        Opt("Initials", p.Initials);
        Opt("LastNamePrefix", p.LastNamePrefix);
        Req("LastName", p.LastName);
        Opt("BirthName", p.BirthName);
        Opt("Salutation", p.Salutation);
        foreach (var t in p.OtherTitles) Opt("OtherTitles", t);
        End();
    }

    private void WriteContact(string element, Contact c)
    {
        Start(element);
        if (c.ContactPerson is not null) WritePersonName(c.ContactPerson);
        foreach (var t in c.Telephone) Opt("Telephone", t);
        Opt("Fax", c.Fax);
        foreach (var e in c.Email) Opt("Email", e);
        foreach (var s in c.Website) Opt("Website", s);
        End();
    }

    private void WriteTaxRegistration(TaxRegistration t)
    {
        Start("TaxRegistration");
        Req("TaxRegistrationNumber", t.TaxRegistrationNumber);
        Opt("TaxType", t.TaxType);
        Opt("TaxNumber", t.TaxNumber);
        Opt("TaxAuthority", t.TaxAuthority);
        OptDate("TaxVerificationDate", t.TaxVerificationDate);
        End();
    }

    private void WriteBankAccount(BankAccount b)
    {
        Start("BankAccount");
        if (!string.IsNullOrWhiteSpace(b.IBANNumber) || b.SortCode is null)
        {
            Req("IBANNumber", b.IBANNumber);
        }
        else
        {
            Req("AccountNumber", b.AccountNumber);
            Opt("AccountName", b.AccountName);
            Start("SortCode");
            Req("RegistrationNumber", b.SortCode.RegistrationNumber);
            if (!string.IsNullOrEmpty(b.SortCode.Name) || string.IsNullOrEmpty(b.SortCode.NameLatin)) Req("Name", b.SortCode.Name);
            else Req("NameLatin", b.SortCode.NameLatin);
            var countries = b.SortCode.AddressCountry.Count > 0 ? b.SortCode.AddressCountry : new List<string> { "" };
            foreach (var c in countries) Req("AddressCountry", c);
            foreach (var c in b.SortCode.Contacts) WriteContact("Contact", c);
            End();
        }
        End();
    }

    private void WriteCompany(CompanyInfo c)
    {
        Start("CompanyStructure");
        Req("RegistrationNumber", c.RegistrationNumber);
        if (!string.IsNullOrEmpty(c.Name) || string.IsNullOrEmpty(c.NameLatin)) Req("Name", c.Name);
        else Req("NameLatin", c.NameLatin);
        var addresses = c.Addresses.Count > 0 ? c.Addresses : new List<Address> { new() };
        foreach (var a in addresses) WriteAddress("Address", a);
        foreach (var x in c.Contacts) WriteContact("Contact", x);
        foreach (var t in c.TaxRegistrations) WriteTaxRegistration(t);
        foreach (var b in c.BankAccounts) WriteBankAccount(b);
        Req("RelatedParty", c.RelatedParty);
        OptDate("RelatedPartyStartDate", c.RelatedPartyStartDate);
        OptDate("RelatedPartyEndDate", c.RelatedPartyEndDate);
        End();
    }

    private void WriteAmount(string element, Amount? a)
    {
        Start(element);
        ReqMoney("Amount", a?.Value);
        Req("CurrencyCode", a?.CurrencyCode);
        ReqMoney("CurrencyAmount", a?.CurrencyAmount);
        if (a?.ExchangeRate is not null) Req("ExchangeRate", F.ExchangeRate(a.ExchangeRate.Value));
        End();
    }

    private void WriteTaxInformation(string element, TaxInformation t)
    {
        Start(element);
        Req("TaxType", t.TaxType);
        Req("TaxCode", t.TaxCode);
        OptDec("TaxPercentage", t.TaxPercentage);
        OptDec("TaxBase", t.TaxBase);
        Opt("TaxBaseDescription", t.TaxBaseDescription);
        WriteAmount("TaxAmount", t.TaxAmount);
        Opt("TaxExemptionReason", t.TaxExemptionReason);
        Opt("TaxDeclarationPeriod", t.TaxDeclarationPeriod);
        End();
    }

    private void WriteAnalysis(Analysis a)
    {
        Start("Analysis");
        Req("AnalysisType", a.AnalysisType);
        Req("AnalysisID", a.AnalysisID);
        if (a.AnalysisAmount is not null) WriteAmount("AnalysisAmount", a.AnalysisAmount);
        End();
    }

    private void WriteShippingPoint(string element, ShippingPoint? s)
    {
        if (s is null) return;
        Start(element);
        Opt("DeliveryID", s.DeliveryID);
        OptDate("DeliveryDate", s.DeliveryDate);
        Opt("WarehouseID", s.WarehouseID);
        Opt("LocationID", s.LocationID);
        Opt("UCR", s.UCR);
        if (s.Address is not null && !s.Address.IsEmpty) WriteAddress("Address", s.Address);
        End();
    }

    private void WriteBalances(decimal? openDr, decimal? openCr, decimal? closeDr, decimal? closeCr)
    {
        if (openCr is not null && openDr is null) ReqMoney("OpeningCreditBalance", openCr);
        else ReqMoney("OpeningDebitBalance", openDr ?? 0m);
        if (closeCr is not null && closeDr is null) ReqMoney("ClosingCreditBalance", closeCr);
        else ReqMoney("ClosingDebitBalance", closeDr ?? 0m);
    }

    // ------------------------------------------------------------------ master files

    private void WriteMasterFilesMonthly(MasterFiles m)
    {
        Start("MasterFilesMonthly");

        Start("GeneralLedgerAccounts");
        foreach (var a in m.GeneralLedgerAccounts)
        {
            Start("Account");
            Req("AccountID", a.AccountID);
            Req("AccountDescription", a.AccountDescription);
            Req("TaxpayerAccountID", a.TaxpayerAccountID);
            Opt("GroupingCategory", a.GroupingCategory);
            Opt("GroupingCode", a.GroupingCode);
            Req("AccountType", a.AccountType);
            OptDate("AccountCreationDate", a.AccountCreationDate);
            WriteBalances(a.OpeningDebitBalance, a.OpeningCreditBalance, a.ClosingDebitBalance, a.ClosingCreditBalance);
            End();
        }
        End();

        Start("Customers");
        foreach (var c in m.Customers)
        {
            Start("Customer");
            WriteCompany(c.Company);
            Req("CustomerID", c.CustomerID);
            Opt("SelfBillingIndicator", c.SelfBillingIndicator);
            Req("AccountID", c.AccountID);
            WriteBalances(c.OpeningDebitBalance, c.OpeningCreditBalance, c.ClosingDebitBalance, c.ClosingCreditBalance);
            End();
        }
        End();

        Start("Suppliers");
        foreach (var s in m.Suppliers)
        {
            Start("Supplier");
            WriteCompany(s.Company);
            Req("SupplierID", s.SupplierID);
            Opt("SelfBillingIndicator", s.SelfBillingIndicator);
            Req("AccountID", s.AccountID);
            WriteBalances(s.OpeningDebitBalance, s.OpeningCreditBalance, s.ClosingDebitBalance, s.ClosingCreditBalance);
            End();
        }
        End();

        WriteTaxTable(m.TaxTable, mandatory: true);
        WriteUomTable(m.UOMTable);

        if (m.AnalysisTypeTable.Count > 0)
        {
            Start("AnalysisTypeTable");
            foreach (var a in m.AnalysisTypeTable)
            {
                Start("AnalysisTypeTableEntry");
                Req("AnalysisType", a.AnalysisType);
                Req("AnalysisTypeDescription", a.AnalysisTypeDescription);
                Req("AnalysisID", a.AnalysisID);
                Req("AnalysisIDDescription", a.AnalysisIDDescription);
                End();
            }
            End();
        }

        WriteProducts(m.Products);
        WriteOwners(m.Owners);
        End();
    }

    private void WriteMasterFilesOnDemand(MasterFiles m)
    {
        Start("MasterFilesOnDemand");
        WriteTaxTable(m.TaxTable, mandatory: false);

        Start("MovementTypeTable");
        foreach (var t in m.MovementTypeTable)
        {
            Start("MovementTypeTableEntry");
            Req("MovementType", t.MovementType);
            Req("Description", t.Description);
            End();
        }
        End();

        WriteUomTable(m.UOMTable);
        WriteProducts(m.Products);

        Start("PhysicalStock");
        foreach (var p in m.PhysicalStock)
        {
            Start("PhysicalStockEntry");
            Req("WarehouseID", p.WarehouseID);
            Opt("LocationID", p.LocationID);
            Req("ProductCode", p.ProductCode);
            Opt("StockAccountNo", p.StockAccountNo);
            Req("ProductType", p.ProductType);
            Opt("ProductStatus", p.ProductStatus);
            Req("StockAccountCommodityCode", p.StockAccountCommodityCode);
            Req("OwnerID", p.OwnerID);
            Req("UOMPhysicalStock", p.UOMPhysicalStock);
            ReqDec("UOMToUOMBaseConversionFactor", p.UOMToUOMBaseConversionFactor);
            ReqMoney("UnitPriceBegin", p.UnitPriceBegin);
            ReqMoney("UnitPriceEnd", p.UnitPriceEnd);
            ReqQty("OpeningStockQuantity", p.OpeningStockQuantity);
            ReqMoney("OpeningStockValue", p.OpeningStockValue);
            ReqQty("ClosingStockQuantity", p.ClosingStockQuantity);
            ReqMoney("ClosingStockValue", p.ClosingStockValue);
            if (!string.IsNullOrEmpty(p.StockCharacteristic) || !string.IsNullOrEmpty(p.StockCharacteristicValue))
            {
                Start("StockCharacteristics");
                Opt("StockCharacteristic", p.StockCharacteristic);
                Opt("StockCharacteristicValue", p.StockCharacteristicValue);
                End();
            }
            End();
        }
        End();

        WriteOwners(m.Owners);
        End();
    }

    private void WriteMasterFilesAnnual(MasterFiles m)
    {
        Start("MasterFilesAnnual");
        WriteOwners(m.Owners);

        Start("Assets");
        foreach (var a in m.Assets) WriteAsset(a);
        End();
        End();
    }

    private void WriteTaxTable(List<TaxTableEntry> entries, bool mandatory)
    {
        if (!mandatory && entries.Count == 0) return;
        Start("TaxTable");
        foreach (var e in entries)
        {
            Start("TaxTableEntry");
            Req("TaxType", e.TaxType);
            Req("Description", e.Description);
            foreach (var d in e.TaxCodeDetails)
            {
                Start("TaxCodeDetails");
                Req("TaxCode", d.TaxCode);
                OptDate("EffectiveDate", d.EffectiveDate);
                OptDate("ExpirationDate", d.ExpirationDate);
                Opt("Description", d.Description);
                if (d.FlatTaxRate is not null && d.TaxPercentage is null) WriteAmount("FlatTaxRate", d.FlatTaxRate);
                else OptDec("TaxPercentage", d.TaxPercentage);
                if (d.BaseRate is not null) Req("BaseRate", F.BaseRate(d.BaseRate.Value));
                Req("Country", string.IsNullOrEmpty(d.Country) ? "BG" : d.Country);
                Opt("Region", d.Region);
                End();
            }
            End();
        }
        End();
    }

    private void WriteUomTable(List<UomEntry> entries)
    {
        Start("UOMTable");
        foreach (var u in entries)
        {
            Start("UOMTableEntry");
            Req("UnitOfMeasure", u.UnitOfMeasure);
            Req("Description", u.Description);
            End();
        }
        End();
    }

    private void WriteProducts(List<Product> products)
    {
        Start("Products");
        foreach (var p in products)
        {
            Start("Product");
            Req("ProductCode", p.ProductCode);
            Opt("GoodsServicesID", p.GoodsServicesID);
            Opt("ProductGroup", p.ProductGroup);
            Req("Description", p.Description);
            Req("ProductCommodityCode", p.ProductCommodityCode);
            Opt("ProductNumberCode", p.ProductNumberCode);
            Opt("ValuationMethod", p.ValuationMethod);
            Req("UOMBase", p.UOMBase);
            Req("UOMStandard", p.UOMStandard);
            ReqDec("UOMToUOMBaseConversionFactor", p.UOMToUOMBaseConversionFactor);
            foreach (var t in p.Taxes)
            {
                Start("Tax");
                Req("TaxType", t.TaxType);
                Req("TaxCode", t.TaxCode);
                End();
            }
            End();
        }
        End();
    }

    private void WriteOwners(List<Owner> owners)
    {
        if (owners.Count == 0) return;
        Start("Owners");
        foreach (var o in owners)
        {
            Start("Owner");
            WriteCompany(o.Company);
            Req("OwnerID", o.OwnerID);
            Req("AccountID", o.AccountID);
            End();
        }
        End();
    }

    private void WriteAsset(Asset a)
    {
        Start("Asset");
        Req("AssetID", a.AssetID);
        Req("AccountID", a.AccountID);
        Req("Description", a.Description);
        var suppliers = a.Suppliers.Count > 0 ? a.Suppliers : new List<AssetSupplier> { new() };
        foreach (var s in suppliers)
        {
            Start("AssetSupplier");
            Req("SupplierName", s.SupplierName);
            Req("SupplierID", s.SupplierID);
            WriteAddress("PostalAddress", s.PostalAddress);
            End();
        }
        OptDate("PurchaseOrderDate", a.PurchaseOrderDate);
        ReqDate("DateOfAcquisition", a.DateOfAcquisition);
        OptDate("StartUpDate", a.StartUpDate);

        if (a.NonDepreciable is not null && a.Valuations is null)
        {
            var n = a.NonDepreciable;
            Start("NonDepreciableAssetDetails");
            ReqMoney("NDAAcquisitionAndProductionCostsBegin", n.AcquisitionAndProductionCostsBegin);
            ReqMoney("NDAAcquisitionAndProductionCostsEnd", n.AcquisitionAndProductionCostsEnd);
            ReqMoney("NDAInvestmentSupport", n.InvestmentSupport);
            ReqMoney("NDABookValueBegin", n.BookValueBegin);
            ReqMoney("RevaluationForPeriod", n.RevaluationForPeriod);
            ReqMoney("NDABookValueEnd", n.BookValueEnd);
            End();
        }
        else
        {
            var v = a.Valuations ?? new AssetValuations();
            Start("Valuations");
            foreach (var s in v.Sap.Count > 0 ? v.Sap : new List<ValuationSap> { new() })
            {
                Start("ValuationSAP");
                Req("ValuationClass", s.ValuationClass);
                ReqMoney("AcquisitionAndProductionCostsBegin", s.AcquisitionAndProductionCostsBegin);
                ReqMoney("AcquisitionAndProductionCostsEnd", s.AcquisitionAndProductionCostsEnd);
                ReqMoney("InvestmentSupport", s.InvestmentSupport);
                if (s.AssetLifeMonth is not null && s.AssetLifeYear is null) ReqDec("AssetLifeMonth", s.AssetLifeMonth);
                else ReqDec("AssetLifeYear", s.AssetLifeYear);
                ReqMoney("AssetAddition", s.AssetAddition);
                ReqMoney("Transfers", s.Transfers);
                ReqMoney("AssetDisposal", s.AssetDisposal);
                ReqMoney("BookValueBegin", s.BookValueBegin);
                Req("DepreciationMethod", s.DepreciationMethod);
                ReqDec("DepreciationPercentage", s.DepreciationPercentage);
                ReqMoney("DepreciationForPeriod", s.DepreciationForPeriod);
                ReqMoney("AppreciationForPeriod", s.AppreciationForPeriod);
                Start("ExtraordinaryDepreciationsForPeriod");
                foreach (var e in s.ExtraordinaryDepreciations.Count > 0 ? s.ExtraordinaryDepreciations : new List<ExtraordinaryDepreciation> { new() })
                {
                    Start("ExtraordinaryDepreciationForPeriod");
                    Req("ExtraordinaryDepreciationMethod", e.Method);
                    ReqMoney("ExtraordinaryDepreciationAmountForPeriod", e.AmountForPeriod);
                    End();
                }
                End();
                ReqMoney("AccumulatedDepreciation", s.AccumulatedDepreciation);
                ReqMoney("BookValueEnd", s.BookValueEnd);
                End();
            }
            foreach (var d in v.Dap.Count > 0 ? v.Dap : new List<ValuationDap> { new() })
            {
                Start("ValuationDAP");
                Req("ValuationClass", d.ValuationClass);
                ReqInt("CategoryTaxDepreciable", d.CategoryTaxDepreciable);
                ReqMoney("TaxDepreciableValue", d.TaxDepreciableValue);
                ReqMoney("AccruedTaxDepreciation", d.AccruedTaxDepreciation);
                ReqMoney("TaxValueAsset", d.TaxValueAsset);
                ReqDec("AnnualTaxDepreciationRate", d.AnnualTaxDepreciationRate);
                Req("MonthChangeAssetValue", d.MonthChangeAssetValue);
                Req("MonthSuspensionResumptionAccrual", d.MonthSuspensionResumptionAccrual);
                Req("MonthWriteOffAccounting", d.MonthWriteOffAccounting);
                Req("MonthWriteOffTax", d.MonthWriteOffTax);
                ReqInt("NumberMonthsDepreciationDuring", d.NumberMonthsDepreciationDuring);
                ReqMoney("DepreciationForPeriod", d.DepreciationForPeriod);
                ReqMoney("AccumulatedDepreciation", d.AccumulatedDepreciation);
                ReqMoney("TaxValueEndPeriod", d.TaxValueEndPeriod);
                End();
            }
            End();
        }
        End();
    }

    // ------------------------------------------------------------------ corresponding accounts / GL

    private void WriteCorrespondingAccounts(List<CorrespondingAccountReport> reports)
    {
        Start("CorrespondingAccountsReport");
        foreach (var r in reports)
        {
            Start("CorrespondingAccountReport");
            ReqInt("LineNo", r.LineNo);
            ReqInt("Period", r.Period);
            ReqInt("PeriodYear", r.PeriodYear);
            Req("AccountID", r.AccountID);
            ReqMoney("DebitOpeningBalance", r.DebitOpeningBalance ?? 0m);
            ReqMoney("CreditOpeningBalance", r.CreditOpeningBalance ?? 0m);
            foreach (var c in r.CorrespondingAccounts)
            {
                Start("CorrespondingAccountStructure");
                Req("CorrespondingAccountID", c.CorrespondingAccountID);
                ReqMoney("DebitTurnover", c.DebitTurnover ?? 0m);
                ReqMoney("CreditTurnover", c.CreditTurnover ?? 0m);
                End();
            }
            ReqMoney("TotalDebitClosingBalance", r.TotalDebitClosingBalance ?? 0m);
            ReqMoney("TotalCreditClosingBalance", r.TotalCreditClosingBalance ?? 0m);
            End();
        }
        End();
    }

    private void WriteGeneralLedgerEntries(GeneralLedgerEntries gl)
    {
        var calc = Totals.ForGeneralLedger(gl);
        Start("GeneralLedgerEntries");
        ReqInt("NumberOfEntries", gl.Declared.NumberOfEntries ?? calc.NumberOfEntries);
        ReqMoney("TotalDebit", gl.Declared.TotalDebit ?? calc.TotalDebit);
        ReqMoney("TotalCredit", gl.Declared.TotalCredit ?? calc.TotalCredit);
        foreach (var j in gl.Journals)
        {
            Start("Journal");
            Opt("JournalID", j.JournalID);
            Opt("Description", j.Description);
            Opt("Type", j.Type);
            foreach (var t in j.Transactions)
            {
                Start("Transaction");
                Req("TransactionID", t.TransactionID);
                ReqInt("Period", t.Period);
                ReqInt("PeriodYear", t.PeriodYear);
                ReqDate("TransactionDate", t.TransactionDate);
                Opt("SourceID", t.SourceID);
                Opt("TransactionType", t.TransactionType);
                Req("Description", t.Description);
                Opt("BatchID", t.BatchID);
                ReqDate("SystemEntryDate", t.SystemEntryDate);
                ReqDate("GLPostingDate", t.GLPostingDate);
                Req("CustomerID", t.CustomerID);
                Req("SupplierID", t.SupplierID);
                Opt("SystemID", t.SystemID);
                foreach (var l in t.Lines)
                {
                    Start("TransactionLine");
                    Req("RecordID", l.RecordID);
                    Req("AccountID", l.AccountID);
                    Req("TaxpayerAccountID", l.TaxpayerAccountID);
                    foreach (var a in l.Analysis) WriteAnalysis(a);
                    OptDate("ValueDate", l.ValueDate);
                    Opt("SourceDocumentID", l.SourceDocumentID);
                    Req("CustomerID", l.CustomerID);
                    Req("SupplierID", l.SupplierID);
                    Req("Description", l.Description);
                    if (l.CreditAmount is not null && l.DebitAmount is null) WriteAmount("CreditAmount", l.CreditAmount);
                    else WriteAmount("DebitAmount", l.DebitAmount);
                    foreach (var ti in l.TaxInformation) WriteTaxInformation("TaxInformation", ti);
                    End();
                }
                End();
            }
            End();
        }
        End();
    }

    // ------------------------------------------------------------------ source documents

    private void WriteInvoices(string element, InvoiceSection section, bool sales)
    {
        var calc = Totals.ForInvoices(section);
        Start(element);
        ReqInt("NumberOfEntries", section.Declared.NumberOfEntries ?? calc.NumberOfEntries);
        ReqMoney("TotalDebit", section.Declared.TotalDebit ?? calc.TotalDebit);
        ReqMoney("TotalCredit", section.Declared.TotalCredit ?? calc.TotalCredit);
        foreach (var inv in section.Invoices) WriteInvoice(inv, sales);
        End();
    }

    private void WriteInvoice(Invoice i, bool sales)
    {
        Start("Invoice");
        Req("InvoiceNo", i.InvoiceNo);
        var supplierBlock = i.UsesSupplierInfo(sales);
        var party = i.PartyInfo(sales);
        Start(supplierBlock ? "SupplierInfo" : "CustomerInfo");
        Req(supplierBlock ? "SupplierID" : "CustomerID", party?.ID);
        Req("Name", party?.Name);
        WriteAddress("BillingAddress", party?.BillingAddress ?? new Address());
        End();
        Req("AccountID", i.AccountID);
        Opt("BranchStoreNumber", i.BranchStoreNumber);
        OptInt("Period", i.Period);
        OptInt("PeriodYear", i.PeriodYear);
        ReqDate("InvoiceDate", i.InvoiceDate);
        Req("InvoiceType", i.InvoiceType);
        WriteShippingPoint("ShipTo", i.ShipTo);
        WriteShippingPoint("ShipFrom", i.ShipFrom);
        Opt("PaymentTerms", i.PaymentTerms);
        Req("SelfBillingIndicator", i.SelfBillingIndicator);
        Opt("SourceID", i.SourceID);
        OptDate("GLPostingDate", i.GLPostingDate);
        Opt("BatchID", i.BatchID);
        Opt("SystemID", i.SystemID);
        Req("TransactionID", i.TransactionID);
        Opt("ReceiptNumbers", i.ReceiptNumbers);

        foreach (var l in i.Lines)
        {
            Start("InvoiceLine");
            Opt("LineNumber", l.LineNumber);
            Req("AccountID", l.AccountID);
            foreach (var a in l.Analysis) WriteAnalysis(a);
            foreach (var o in l.OrderReferences)
            {
                Start("OrderReferences");
                Opt("OriginatingON", o.OriginatingON);
                OptDate("OrderDate", o.OrderDate);
                End();
            }
            WriteShippingPoint("ShipTo", l.ShipTo);
            WriteShippingPoint("ShipFrom", l.ShipFrom);
            Opt("GoodsServicesID", l.GoodsServicesID);
            Req("ProductCode", l.ProductCode);
            Opt("ProductDescription", l.ProductDescription);
            if (l.Delivery is not null && !l.Delivery.IsEmpty)
            {
                Start("Delivery");
                if (l.Delivery.MovementReferences.Count > 0)
                    foreach (var m in l.Delivery.MovementReferences) Req("MovementReference", m);
                else if (l.Delivery.DeliveryDate is not null)
                    ReqDate("DeliveryDate", l.Delivery.DeliveryDate);
                else
                {
                    Start("DeliveryPeriod");
                    ReqDate("FromDate", l.Delivery.FromDate);
                    ReqDate("ToDate", l.Delivery.ToDate);
                    End();
                }
                End();
            }
            ReqQty("Quantity", l.Quantity);
            Opt("InvoiceUOM", l.InvoiceUOM);
            OptDec("UOMToUOMBaseConversionFactor", l.UOMToUOMBaseConversionFactor);
            ReqMoney("UnitPrice", l.UnitPrice);
            ReqDate("TaxPointDate", l.TaxPointDate);
            if (!string.IsNullOrEmpty(l.CreditNoteReference) || !string.IsNullOrEmpty(l.CreditNoteReason))
            {
                Start("References");
                Start("CreditNote");
                Opt("Reference", l.CreditNoteReference);
                Opt("Reason", l.CreditNoteReason);
                End();
                End();
            }
            Req("Description", l.Description);
            WriteAmount("InvoiceLineAmount", l.InvoiceLineAmount);
            Req("DebitCreditIndicator", l.DebitCreditIndicator);
            if (l.ShippingCostsAmount is not null) WriteAmount("ShippingCostsAmount", l.ShippingCostsAmount);
            foreach (var t in l.TaxInformation) WriteTaxInformation("TaxInformation", t);
            End();
        }

        foreach (var s in i.Settlements)
        {
            Start("InvoiceSettlement");
            Opt("SettlementDiscount", s.SettlementDiscount);
            WriteAmount("SettlementAmount", s.SettlementAmount);
            OptDate("SettlementDate", s.SettlementDate);
            Opt("PaymentMechanism", s.PaymentMechanism);
            End();
        }

        if (i.DocumentTotals is not null)
        {
            var t = i.DocumentTotals;
            Start("InvoiceDocumentTotals");
            foreach (var ti in t.TaxInformationTotals) WriteTaxInformation("TaxInformationTotals", ti);
            OptMoney("ShippingCostsAmountTotal", t.ShippingCostsAmountTotal);
            ReqMoney("NetTotal", t.NetTotal);
            ReqMoney("GrossTotal", t.GrossTotal);
            End();
        }
        End();
    }

    private void WritePayments(PaymentSection section)
    {
        var calc = Totals.ForPayments(section);
        Start("Payments");
        ReqInt("NumberOfEntries", section.Declared.NumberOfEntries ?? calc.NumberOfEntries);
        ReqMoney("TotalDebit", section.Declared.TotalDebit ?? calc.TotalDebit);
        ReqMoney("TotalCredit", section.Declared.TotalCredit ?? calc.TotalCredit);
        foreach (var p in section.Payments)
        {
            Start("Payment");
            Req("PaymentRefNo", p.PaymentRefNo);
            OptInt("Period", p.Period);
            OptInt("PeriodYear", p.PeriodYear);
            Req("TransactionID", p.TransactionID);
            ReqDate("TransactionDate", p.TransactionDate);
            Req("PaymentMethod", p.PaymentMethod);
            Req("Description", p.Description);
            Opt("BatchID", p.BatchID);
            Opt("SystemID", p.SystemID);
            Opt("SourceID", p.SourceID);
            foreach (var l in p.Lines)
            {
                Start("PaymentLine");
                Opt("LineNumber", l.LineNumber);
                Opt("SourceDocumentID", l.SourceDocumentID);
                Req("AccountID", l.AccountID);
                foreach (var a in l.Analysis) WriteAnalysis(a);
                Req("CustomerID", l.CustomerID);
                Req("SupplierID", l.SupplierID);
                OptDate("TaxPointDate", l.TaxPointDate);
                Opt("Description", l.Description);
                Req("DebitCreditIndicator", l.DebitCreditIndicator);
                WriteAmount("PaymentLineAmount", l.PaymentLineAmount);
                foreach (var t in l.TaxInformation) WriteTaxInformation("TaxInformation", t);
                End();
            }
            if (p.Settlement is not null)
            {
                var s = p.Settlement;
                Start("PaymentSettlement");
                Opt("SettlementDiscount", s.SettlementDiscount);
                if (s.SettlementAmount is not null) WriteAmount("SettlementAmount", s.SettlementAmount);
                OptDate("SettlementDate", s.SettlementDate);
                Opt("PaymentMechanism", s.PaymentMechanism);
                End();
            }
            if (p.DocumentTotals is not null)
            {
                var t = p.DocumentTotals;
                Start("PaymentDocumentTotals");
                foreach (var ti in t.TaxInformationTotals) WriteTaxInformation("TaxInformationTotals", ti);
                OptMoney("NetTotal", t.NetTotal);
                ReqMoney("GrossTotal", t.GrossTotal);
                End();
            }
            End();
        }
        End();
    }

    private void WriteMovementOfGoods(MovementOfGoods m)
    {
        var calc = Totals.ForMovements(m);
        Start("MovementOfGoods");
        ReqInt("NumberOfMovementLines", m.DeclaredNumberOfMovementLines ?? calc.Lines);
        ReqQty("TotalQuantityReceived", m.DeclaredTotalQuantityReceived ?? calc.Received);
        ReqQty("TotalQuantityIssued", m.DeclaredTotalQuantityIssued ?? calc.Issued);
        foreach (var s in m.StockMovements)
        {
            Start("StockMovement");
            Req("MovementReference", s.MovementReference);
            ReqDate("MovementDate", s.MovementDate);
            OptDate("MovementPostingDate", s.MovementPostingDate);
            if (s.MovementPostingTime is not null) Req("MovementPostingTime", F.Time(s.MovementPostingTime.Value));
            OptDate("TaxPointDate", s.TaxPointDate);
            Req("MovementType", s.MovementType);
            Req("SourceID", s.SourceID);
            Req("SystemID", s.SystemID);
            Start("DocumentReference");
            Req("DocumentType", s.DocumentType);
            Req("DocumentNumber", s.DocumentNumber);
            Opt("DocumentLine", s.DocumentLine);
            End();
            foreach (var l in s.Lines)
            {
                Start("StockMovementLine");
                Req("LineNumber", l.LineNumber);
                Req("AccountID", l.AccountID);
                Req("TransactionID", l.TransactionID);
                Req("CustomerID", l.CustomerID);
                Req("SupplierID", l.SupplierID);
                WriteShippingPoint("ShipTo", l.ShipTo);
                WriteShippingPoint("ShipFrom", l.ShipFrom);
                Req("ProductCode", l.ProductCode);
                Opt("StockAccountNo", l.StockAccountNo);
                ReqQty("Quantity", l.Quantity);
                Req("UnitOfMeasure", l.UnitOfMeasure);
                ReqDec("UOMToUOMPhysicalStockConversionFactor", l.UOMToUOMPhysicalStockConversionFactor);
                ReqMoney("BookValue", l.BookValue);
                Req("MovementSubType", l.MovementSubType);
                Opt("MovementComments", l.MovementComments);
                foreach (var t in l.TaxInformation) WriteTaxInformation("TaxInformation", t);
                End();
            }
            End();
        }
        End();
    }

    private void WriteAssetTransactions(AssetTransactionSection s)
    {
        Start("AssetTransactions");
        ReqInt("NumberOfAssetTransactions", s.DeclaredNumberOfAssetTransactions ?? s.Transactions.Count);
        foreach (var t in s.Transactions)
        {
            Start("AssetTransaction");
            Req("AssetTransactionID", t.AssetTransactionID);
            Req("AssetID", t.AssetID);
            Req("AssetTransactionType", t.AssetTransactionType);
            Opt("Description", t.Description);
            ReqDate("AssetTransactionDate", t.AssetTransactionDate);
            if (t.SupplierCustomer is not null)
            {
                Start("AssetSupplierCustomer");
                Req("SupplierCustomerName", t.SupplierCustomer.Name);
                Req("SupplierCustomerID", t.SupplierCustomer.ID);
                WriteAddress("PostalAddress", t.SupplierCustomer.PostalAddress);
                End();
            }
            Req("TransactionID", t.TransactionID);
            Start("AssetTransactionValuations");
            Start("AssetTransactionValuation");
            Opt("AssetValuationType", t.AssetValuationType);
            OptMoney("AcquisitionAndProductionCostsOnTransaction", t.AcquisitionAndProductionCostsOnTransaction);
            ReqMoney("BookValueOnTransaction", t.BookValueOnTransaction);
            ReqMoney("AssetTransactionAmount", t.AssetTransactionAmount);
            End();
            End();
            End();
        }
        End();
    }
}
