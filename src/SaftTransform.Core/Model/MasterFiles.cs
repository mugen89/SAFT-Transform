namespace SaftTransform.Core.Model;

/// <summary>
/// Union of all MasterFiles subsections. The writer emits only the subsections that belong to the
/// report type (MasterFilesMonthly / MasterFilesOnDemand / MasterFilesAnnual).
/// </summary>
public sealed class MasterFiles
{
    public List<GeneralLedgerAccount> GeneralLedgerAccounts { get; set; } = new();
    public List<Customer> Customers { get; set; } = new();
    public List<Supplier> Suppliers { get; set; } = new();
    public List<TaxTableEntry> TaxTable { get; set; } = new();
    public List<UomEntry> UOMTable { get; set; } = new();
    public List<AnalysisTypeEntry> AnalysisTypeTable { get; set; } = new();
    public List<MovementTypeEntry> MovementTypeTable { get; set; } = new();
    public List<Product> Products { get; set; } = new();
    public List<PhysicalStockEntry> PhysicalStock { get; set; } = new();
    public List<Owner> Owners { get; set; } = new();
    public List<Asset> Assets { get; set; } = new();
}

/// <summary>GeneralLedgerAccounts/Account (MF.GLA).</summary>
public sealed class GeneralLedgerAccount
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    /// <summary>Account code from the NRA account nomenclature (NRA_Nom_Accounts).</summary>
    public string? AccountID { get; set; }
    public string? AccountDescription { get; set; }
    /// <summary>The account code used in the taxpayer's own accounting system.</summary>
    public string? TaxpayerAccountID { get; set; }
    public string? GroupingCategory { get; set; }
    public string? GroupingCode { get; set; }
    /// <summary>Active / Passive / Bifunctional.</summary>
    public string? AccountType { get; set; }
    public DateOnly? AccountCreationDate { get; set; }
    public decimal? OpeningDebitBalance { get; set; }
    public decimal? OpeningCreditBalance { get; set; }
    public decimal? ClosingDebitBalance { get; set; }
    public decimal? ClosingCreditBalance { get; set; }
}

/// <summary>Customers/Customer (MF.C). One element per customer and receivable account.</summary>
public sealed class Customer
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public CompanyInfo Company { get; set; } = new();
    public string? CustomerID { get; set; }
    public string? SelfBillingIndicator { get; set; }
    public string? AccountID { get; set; }
    public decimal? OpeningDebitBalance { get; set; }
    public decimal? OpeningCreditBalance { get; set; }
    public decimal? ClosingDebitBalance { get; set; }
    public decimal? ClosingCreditBalance { get; set; }
}

/// <summary>Suppliers/Supplier (MF.S). One element per supplier and payable account.</summary>
public sealed class Supplier
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public CompanyInfo Company { get; set; } = new();
    public string? SupplierID { get; set; }
    public string? SelfBillingIndicator { get; set; }
    public string? AccountID { get; set; }
    public decimal? OpeningDebitBalance { get; set; }
    public decimal? OpeningCreditBalance { get; set; }
    public decimal? ClosingDebitBalance { get; set; }
    public decimal? ClosingCreditBalance { get; set; }
}

/// <summary>TaxTable/TaxTableEntry (MF.TT).</summary>
public sealed class TaxTableEntry
{
    public string? TaxType { get; set; }
    public string? Description { get; set; }
    public List<TaxCodeDetail> TaxCodeDetails { get; set; } = new();
}

public sealed class TaxCodeDetail
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public string? TaxCode { get; set; }
    public DateOnly? EffectiveDate { get; set; }
    public DateOnly? ExpirationDate { get; set; }
    public string? Description { get; set; }
    public decimal? TaxPercentage { get; set; }
    public Amount? FlatTaxRate { get; set; }
    public decimal? BaseRate { get; set; }
    public string? Country { get; set; } = "BG";
    public string? Region { get; set; }
}

/// <summary>UOMTable/UOMTableEntry (MF.UOM).</summary>
public sealed class UomEntry
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public string? UnitOfMeasure { get; set; }
    public string? Description { get; set; }
}

/// <summary>AnalysisTypeTable/AnalysisTypeTableEntry (MF.AT).</summary>
public sealed class AnalysisTypeEntry
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public string? AnalysisType { get; set; }
    public string? AnalysisTypeDescription { get; set; }
    public string? AnalysisID { get; set; }
    public string? AnalysisIDDescription { get; set; }
}

/// <summary>MovementTypeTable/MovementTypeTableEntry (MF.MT).</summary>
public sealed class MovementTypeEntry
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public string? MovementType { get; set; }
    public string? Description { get; set; }
}

/// <summary>Products/Product (MF.P).</summary>
public sealed class Product
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public string? ProductCode { get; set; }
    /// <summary>01 goods, 02 services.</summary>
    public string? GoodsServicesID { get; set; }
    public string? ProductGroup { get; set; }
    public string? Description { get; set; }
    /// <summary>8-digit CN code (NC8_TARIC), 0 when not applicable, 00000000 for services.</summary>
    public string? ProductCommodityCode { get; set; }
    public string? ProductNumberCode { get; set; }
    public string? ValuationMethod { get; set; }
    public string? UOMBase { get; set; }
    public string? UOMStandard { get; set; }
    public decimal? UOMToUOMBaseConversionFactor { get; set; }
    public List<ProductTax> Taxes { get; set; } = new();
}

public sealed class ProductTax
{
    public string? TaxType { get; set; }
    public string? TaxCode { get; set; }
}

/// <summary>PhysicalStock/PhysicalStockEntry (MF.PS).</summary>
public sealed class PhysicalStockEntry
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public string? WarehouseID { get; set; }
    public string? LocationID { get; set; }
    public string? ProductCode { get; set; }
    public string? StockAccountNo { get; set; }
    /// <summary>Nom_Inventory_Types: 10 materials, 20 production, 30 goods, 40 WIP, 50 investment in stock.</summary>
    public string? ProductType { get; set; }
    public string? ProductStatus { get; set; }
    public string? StockAccountCommodityCode { get; set; }
    public string? OwnerID { get; set; }
    public string? UOMPhysicalStock { get; set; }
    public decimal? UOMToUOMBaseConversionFactor { get; set; }
    public decimal? UnitPriceBegin { get; set; }
    public decimal? UnitPriceEnd { get; set; }
    public decimal? OpeningStockQuantity { get; set; }
    public decimal? OpeningStockValue { get; set; }
    public decimal? ClosingStockQuantity { get; set; }
    public decimal? ClosingStockValue { get; set; }
    /// <summary>StockCharacteristics/StockCharacteristic.</summary>
    public string? StockCharacteristic { get; set; }
    public string? StockCharacteristicValue { get; set; }
}

/// <summary>Owners/Owner (MF.O).</summary>
public sealed class Owner
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public CompanyInfo Company { get; set; } = new();
    public string? OwnerID { get; set; }
    public string? AccountID { get; set; }
}

/// <summary>Assets/Asset (MF.A). The same AssetID may appear in several Asset elements (see NRA notes to MF.A.9).</summary>
public sealed class Asset
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public string? AssetID { get; set; }
    public string? AccountID { get; set; }
    public string? Description { get; set; }
    public List<AssetSupplier> Suppliers { get; set; } = new();
    public DateOnly? PurchaseOrderDate { get; set; }
    public DateOnly? DateOfAcquisition { get; set; }
    public DateOnly? StartUpDate { get; set; }
    /// <summary>Depreciable asset: accounting (САП) and tax (ДАП) valuations. Choice with <see cref="NonDepreciable"/>.</summary>
    public AssetValuations? Valuations { get; set; }
    /// <summary>Non-depreciable asset (land, investment property, assets held for sale...).</summary>
    public NonDepreciableAssetDetails? NonDepreciable { get; set; }
}

public sealed class AssetSupplier
{
    public string? SupplierName { get; set; }
    public string? SupplierID { get; set; }
    public Address PostalAddress { get; set; } = new();
}

public sealed class AssetValuations
{
    /// <summary>Accounting depreciation plan (САП).</summary>
    public List<ValuationSap> Sap { get; set; } = new();
    /// <summary>Tax depreciation plan (ДАП).</summary>
    public List<ValuationDap> Dap { get; set; } = new();
}

public sealed class ValuationSap
{
    public string? ValuationClass { get; set; }
    public decimal? AcquisitionAndProductionCostsBegin { get; set; }
    public decimal? AcquisitionAndProductionCostsEnd { get; set; }
    public decimal? InvestmentSupport { get; set; }
    /// <summary>Useful life in years (choice with <see cref="AssetLifeMonth"/>).</summary>
    public decimal? AssetLifeYear { get; set; }
    public decimal? AssetLifeMonth { get; set; }
    public decimal? AssetAddition { get; set; }
    public decimal? Transfers { get; set; }
    public decimal? AssetDisposal { get; set; }
    public decimal? BookValueBegin { get; set; }
    public string? DepreciationMethod { get; set; }
    public decimal? DepreciationPercentage { get; set; }
    public decimal? DepreciationForPeriod { get; set; }
    public decimal? AppreciationForPeriod { get; set; }
    public List<ExtraordinaryDepreciation> ExtraordinaryDepreciations { get; set; } = new();
    public decimal? AccumulatedDepreciation { get; set; }
    public decimal? BookValueEnd { get; set; }
}

public sealed class ExtraordinaryDepreciation
{
    public string? Method { get; set; }
    public decimal? AmountForPeriod { get; set; }
}

public sealed class ValuationDap
{
    public string? ValuationClass { get; set; }
    /// <summary>0 (only in САП) or tax category I-VII (1-7) per art. 55 CITA.</summary>
    public long? CategoryTaxDepreciable { get; set; }
    public decimal? TaxDepreciableValue { get; set; }
    public decimal? AccruedTaxDepreciation { get; set; }
    public decimal? TaxValueAsset { get; set; }
    public decimal? AnnualTaxDepreciationRate { get; set; }
    public string? MonthChangeAssetValue { get; set; }
    public string? MonthSuspensionResumptionAccrual { get; set; }
    public string? MonthWriteOffAccounting { get; set; }
    public string? MonthWriteOffTax { get; set; }
    public long? NumberMonthsDepreciationDuring { get; set; }
    public decimal? DepreciationForPeriod { get; set; }
    public decimal? AccumulatedDepreciation { get; set; }
    public decimal? TaxValueEndPeriod { get; set; }
}

public sealed class NonDepreciableAssetDetails
{
    public decimal? AcquisitionAndProductionCostsBegin { get; set; }
    public decimal? AcquisitionAndProductionCostsEnd { get; set; }
    public decimal? InvestmentSupport { get; set; }
    public decimal? BookValueBegin { get; set; }
    public decimal? RevaluationForPeriod { get; set; }
    public decimal? BookValueEnd { get; set; }
}
