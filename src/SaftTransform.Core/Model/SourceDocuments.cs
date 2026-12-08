namespace SaftTransform.Core.Model;

/// <summary>Union of SourceDocumentsMonthly / OnDemand / Annual.</summary>
public sealed class SourceDocuments
{
    public InvoiceSection SalesInvoices { get; set; } = new();
    public InvoiceSection PurchaseInvoices { get; set; } = new();
    public PaymentSection Payments { get; set; } = new();
    public MovementOfGoods MovementOfGoods { get; set; } = new();
    public AssetTransactionSection AssetTransactions { get; set; } = new();
}

public sealed class InvoiceSection
{
    public ControlTotals Declared { get; set; } = new();
    public List<Invoice> Invoices { get; set; } = new();
}

/// <summary>Customer or supplier block of an invoice (CustomerInfo / SupplierInfo).</summary>
public sealed class InvoiceParty
{
    public string? ID { get; set; }
    public string? Name { get; set; }
    public Address BillingAddress { get; set; } = new();
}

/// <summary>InvoiceStructure (S.I).</summary>
public sealed class Invoice
{
    public string? InvoiceNo { get; set; }
    /// <summary>Filled for sales invoices (choice with <see cref="SupplierInfo"/>).</summary>
    public InvoiceParty? CustomerInfo { get; set; }
    /// <summary>Filled for purchase invoices.</summary>
    public InvoiceParty? SupplierInfo { get; set; }
    public string? AccountID { get; set; }
    public string? BranchStoreNumber { get; set; }
    public long? Period { get; set; }
    public long? PeriodYear { get; set; }
    public DateOnly? InvoiceDate { get; set; }
    /// <summary>Nom_Invoice_Types code (01 invoice, 02 debit note, 03 credit note, ...).</summary>
    public string? InvoiceType { get; set; }
    public ShippingPoint? ShipTo { get; set; }
    public ShippingPoint? ShipFrom { get; set; }
    public string? PaymentTerms { get; set; }
    public string? SelfBillingIndicator { get; set; }
    public string? SourceID { get; set; }
    public DateOnly? GLPostingDate { get; set; }
    public string? BatchID { get; set; }
    public string? SystemID { get; set; }
    public string? TransactionID { get; set; }
    public string? ReceiptNumbers { get; set; }
    public List<InvoiceLine> Lines { get; set; } = new();
    public List<Settlement> Settlements { get; set; } = new();
    public DocumentTotals? DocumentTotals { get; set; }

    public string? SourceRef { get; set; }

    /// <summary>
    /// The XSD lets any invoice carry either block (a choice). A section's own block is used (CustomerInfo for sales,
    /// SupplierInfo for purchases) unless the invoice has only the other one, e.g. a protocol in the sales section whose
    /// party is the supplier (NRA note S.I.3).
    /// </summary>
    public bool UsesSupplierInfo(bool sales) => sales ? CustomerInfo is null && SupplierInfo is not null : !(SupplierInfo is null && CustomerInfo is not null);

    /// <summary>The party block the invoice is written with (<see cref="UsesSupplierInfo"/>); null when it has none.</summary>
    public InvoiceParty? PartyInfo(bool sales) => UsesSupplierInfo(sales) ? SupplierInfo : CustomerInfo;
}

public sealed class OrderReference
{
    public string? OriginatingON { get; set; }
    public DateOnly? OrderDate { get; set; }
}

/// <summary>InvoiceLine/Delivery — one of: movement references, a delivery date, or a delivery period.</summary>
public sealed class Delivery
{
    public List<string> MovementReferences { get; set; } = new();
    public DateOnly? DeliveryDate { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }

    public bool IsEmpty => MovementReferences.Count == 0 && DeliveryDate is null && FromDate is null && ToDate is null;
}

/// <summary>InvoiceLine (S.I.20).</summary>
public sealed class InvoiceLine
{
    public string? LineNumber { get; set; }
    public string? AccountID { get; set; }
    public List<Analysis> Analysis { get; set; } = new();
    public List<OrderReference> OrderReferences { get; set; } = new();
    public ShippingPoint? ShipTo { get; set; }
    public ShippingPoint? ShipFrom { get; set; }
    public string? GoodsServicesID { get; set; }
    public string? ProductCode { get; set; }
    public string? ProductDescription { get; set; }
    public Delivery? Delivery { get; set; }
    public decimal? Quantity { get; set; }
    public string? InvoiceUOM { get; set; }
    public decimal? UOMToUOMBaseConversionFactor { get; set; }
    public decimal? UnitPrice { get; set; }
    public DateOnly? TaxPointDate { get; set; }
    public string? CreditNoteReference { get; set; }
    public string? CreditNoteReason { get; set; }
    public string? Description { get; set; }
    public Amount? InvoiceLineAmount { get; set; }
    /// <summary>D or C.</summary>
    public string? DebitCreditIndicator { get; set; }
    public Amount? ShippingCostsAmount { get; set; }
    public List<TaxInformation> TaxInformation { get; set; } = new();

    public string? SourceRef { get; set; }
}

/// <summary>InvoiceSettlement / PaymentSettlement.</summary>
public sealed class Settlement
{
    public string? SettlementDiscount { get; set; }
    public Amount? SettlementAmount { get; set; }
    public DateOnly? SettlementDate { get; set; }
    /// <summary>Nom_PaymentMethod mechanism code (10, 20, 30, 42, 48, 68, 97, 98, 99).</summary>
    public string? PaymentMechanism { get; set; }
}

/// <summary>InvoiceDocumentTotals / PaymentDocumentTotals.</summary>
public sealed class DocumentTotals
{
    public List<TaxInformation> TaxInformationTotals { get; set; } = new();
    public decimal? ShippingCostsAmountTotal { get; set; }
    public decimal? NetTotal { get; set; }
    public decimal? GrossTotal { get; set; }
}

public sealed class PaymentSection
{
    public ControlTotals Declared { get; set; } = new();
    public List<Payment> Payments { get; set; } = new();
}

/// <summary>Payments/Payment (SD.P.4).</summary>
public sealed class Payment
{
    public string? PaymentRefNo { get; set; }
    public long? Period { get; set; }
    public long? PeriodYear { get; set; }
    public string? TransactionID { get; set; }
    public DateOnly? TransactionDate { get; set; }
    /// <summary>01 cash, 02 offsetting, 03 non-cash.</summary>
    public string? PaymentMethod { get; set; }
    public string? Description { get; set; }
    public string? BatchID { get; set; }
    public string? SystemID { get; set; }
    public string? SourceID { get; set; }
    public List<PaymentLine> Lines { get; set; } = new();
    public Settlement? Settlement { get; set; }
    public DocumentTotals? DocumentTotals { get; set; }

    public string? SourceRef { get; set; }
}

/// <summary>PaymentLine (SD.P.15).</summary>
public sealed class PaymentLine
{
    public string? LineNumber { get; set; }
    public string? SourceDocumentID { get; set; }
    public string? AccountID { get; set; }
    public List<Analysis> Analysis { get; set; } = new();
    public string? CustomerID { get; set; }
    public string? SupplierID { get; set; }
    public DateOnly? TaxPointDate { get; set; }
    public string? Description { get; set; }
    public string? DebitCreditIndicator { get; set; }
    public Amount? PaymentLineAmount { get; set; }
    public List<TaxInformation> TaxInformation { get; set; } = new();

    public string? SourceRef { get; set; }
}

/// <summary>MovementOfGoods (SD.MG).</summary>
public sealed class MovementOfGoods
{
    public long? DeclaredNumberOfMovementLines { get; set; }
    public decimal? DeclaredTotalQuantityReceived { get; set; }
    public decimal? DeclaredTotalQuantityIssued { get; set; }
    public List<StockMovement> StockMovements { get; set; } = new();
}

/// <summary>StockMovement (SD.MG.4).</summary>
public sealed class StockMovement
{
    public string? MovementReference { get; set; }
    public DateOnly? MovementDate { get; set; }
    public DateOnly? MovementPostingDate { get; set; }
    public TimeOnly? MovementPostingTime { get; set; }
    public DateOnly? TaxPointDate { get; set; }
    /// <summary>Stock movement nomenclature code (10 purchase, 30 sale, ...).</summary>
    public string? MovementType { get; set; }
    public string? SourceID { get; set; }
    public string? SystemID { get; set; }
    public string? DocumentType { get; set; }
    public string? DocumentNumber { get; set; }
    public string? DocumentLine { get; set; }
    public List<StockMovementLine> Lines { get; set; } = new();

    public string? SourceRef { get; set; }
}

/// <summary>StockMovementLine (SD.MG.14).</summary>
public sealed class StockMovementLine
{
    public string? LineNumber { get; set; }
    public string? AccountID { get; set; }
    public string? TransactionID { get; set; }
    public string? CustomerID { get; set; }
    public string? SupplierID { get; set; }
    public ShippingPoint? ShipTo { get; set; }
    public ShippingPoint? ShipFrom { get; set; }
    public string? ProductCode { get; set; }
    public string? StockAccountNo { get; set; }
    /// <summary>Incoming quantities are positive, outgoing negative.</summary>
    public decimal? Quantity { get; set; }
    public string? UnitOfMeasure { get; set; }
    public decimal? UOMToUOMPhysicalStockConversionFactor { get; set; }
    public decimal? BookValue { get; set; }
    public string? MovementSubType { get; set; }
    public string? MovementComments { get; set; }
    public List<TaxInformation> TaxInformation { get; set; } = new();

    public string? SourceRef { get; set; }
}

public sealed class AssetTransactionSection
{
    public long? DeclaredNumberOfAssetTransactions { get; set; }
    public List<AssetTransaction> Transactions { get; set; } = new();
}

/// <summary>AssetTransaction (SD.AT.2).</summary>
public sealed class AssetTransaction
{
    public string? AssetTransactionID { get; set; }
    public string? AssetID { get; set; }
    /// <summary>AssetMovementTypes code (10 acquisition, 20 sale, 30 depreciation, ...).</summary>
    public string? AssetTransactionType { get; set; }
    public string? Description { get; set; }
    public DateOnly? AssetTransactionDate { get; set; }
    public AssetCounterparty? SupplierCustomer { get; set; }
    public string? TransactionID { get; set; }
    public string? AssetValuationType { get; set; }
    public decimal? AcquisitionAndProductionCostsOnTransaction { get; set; }
    public decimal? BookValueOnTransaction { get; set; }
    public decimal? AssetTransactionAmount { get; set; }

    public string? SourceRef { get; set; }
}

public sealed class AssetCounterparty
{
    public string? Name { get; set; }
    public string? ID { get; set; }
    public Address PostalAddress { get; set; } = new();
}
