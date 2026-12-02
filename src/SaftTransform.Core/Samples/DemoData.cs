using SaftTransform.Core.Building;
using SaftTransform.Core.Model;

namespace SaftTransform.Core.Samples;

/// <summary>
/// A small fictional company („Демо Търговия ЕООД“) for each report type, with valid identifiers (check digits),
/// balanced books and documents that match the general ledger. Used for the example workbooks and as the
/// zero-error test fixture. Every name, identifier and amount here is invented.
/// The identifiers pass the check-digit rules but are kept out of real ranges: EIKs 999 00000x and an ЕГН
/// with the birth date 31.12.2099, so the examples can be published without naming a real company or person.
/// </summary>
public static class DemoData
{
    public const string CompanyEik = "999000009";
    public const string CompanyName = "Демо Търговия ЕООД";
    public const string OwnId = "10" + CompanyEik;

    private const string Customer1 = "10999000017";   // Клиент Пример ООД (EIK 999000017)
    private const string Customer2 = "11DE123456789"; // Beispiel Handel GmbH (EU VAT DE123456789)
    private const string Supplier1 = "10999000024";   // Доставчик Пример АД (EIK 999000024)
    private const string Supplier2 = "10999000031";   // Счетоводна къща Пример ЕООД (EIK 999000031)
    private const string CarDealer = "10999000049";   // Авто Пример ЕООД (EIK 999000049)

    private static readonly DateOnly Created = new(2026, 12, 2);

    public static AuditFile Create(ReportType type) => type switch
    {
        ReportType.Monthly => Monthly(),
        ReportType.OnDemand => OnDemand(),
        ReportType.Annual => Annual(),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    // ------------------------------------------------------------------ monthly (November 2026)

    public static AuditFile Monthly()
    {
        var f = new AuditFile { ReportType = ReportType.Monthly, Header = Header(ReportType.Monthly, new(2026, 11, 1), new(2026, 11, 30)) };
        var m = f.MasterFiles;

        // Chart of accounts: opening + debit turnover − credit turnover = closing (net, one side).
        m.GeneralLedgerAccounts.AddRange(new[]
        {
            Account("101", "Основен капитал", "Passive", openC: 5000m, closeC: 5000m),
            Account("122", "Неразпределена печалба от минали години", "Passive", openC: 5000m, closeC: 5000m),
            Account("304", "Стоки", "Active", openD: 2000m, closeD: 4000m),
            Account("401", "Задължения към доставчици", "Passive", closeC: 480m),
            Account("411", "Вземания от клиенти", "Active", closeD: 1500m),
            Account("4531", "ДДС за покупките", "Active", closeD: 480m),
            Account("4532", "ДДС за продажбите", "Passive", closeC: 600m),
            Account("503", "Разплащателна сметка в евро", "Active", openD: 8000m, closeD: 9200m),
            Account("60206", "Разходи за счетоводни услуги", "Active", closeD: 400m),
            Account("702", "Приходи от продажби на стоки", "Passive", closeC: 3000m),
            Account("703", "Приходи от продажби на услуги", "Passive", closeC: 1500m),
        });

        var c1 = Company("999000017", "Клиент Пример ООД", Addr("бул. „Руски“", "15", "Пловдив", "4000", "BG-16"), "BG999000017");
        var c2 = Company("DE123456789", "Beispiel Handel GmbH", Addr("Musterstraße", "1", "Berlin", "10115", null, "DE"), "DE123456789", "100020");
        var s1 = Company("999000024", "Доставчик Пример АД", Addr("ул. „Индустриална“", "7", "София", "1784", "BG-22"), "BG999000024");
        var s2 = Company("999000031", "Счетоводна къща Пример ЕООД", Addr("ул. „Морска“", "3", "Варна", "9000", "BG-03"), "BG999000031");
        m.Customers.Add(new Customer { CustomerID = Customer1, Company = c1, AccountID = "411", SelfBillingIndicator = "N", OpeningDebitBalance = 0m, ClosingDebitBalance = 0m });
        m.Customers.Add(new Customer { CustomerID = Customer2, Company = c2, AccountID = "411", SelfBillingIndicator = "N", OpeningDebitBalance = 0m, ClosingDebitBalance = 1500m });
        m.Suppliers.Add(new Supplier { SupplierID = Supplier1, Company = s1, AccountID = "401", SelfBillingIndicator = "N", OpeningCreditBalance = 0m, ClosingCreditBalance = 0m });
        m.Suppliers.Add(new Supplier { SupplierID = Supplier2, Company = s2, AccountID = "401", SelfBillingIndicator = "N", OpeningCreditBalance = 0m, ClosingCreditBalance = 480m });

        m.TaxTable.Add(new TaxTableEntry
        {
            TaxType = "100", Description = "Данък върху добавената стойност",
            TaxCodeDetails =
            {
                TaxCode("100211", "Данъчна основа на облагаемите доставки със ставка 20 %", 20m),
                TaxCode("100215", "ДО на ВОД на стоки", 0m),
                TaxCode("100331", "Данъчна основа на получените доставки с право на пълен данъчен кредит", 20m),
            },
        });
        m.UOMTable.Add(new UomEntry { UnitOfMeasure = "H87", Description = "бройка" });
        m.UOMTable.Add(new UomEntry { UnitOfMeasure = "HUR", Description = "час" });
        m.Products.Add(Product("P001", "01", "Лаптоп 14\"", "84713000", "H87"));
        m.Products.Add(Product("S001", "02", "Монтаж и настройка (час)", "00000000", "HUR"));
        m.Products.Add(Product("U900", "02", "Счетоводно обслужване (месечно)", "00000000", "H87"));

        // General ledger: one journal, six entries.
        var j = new Journal { JournalID = "1", Description = "Общ дневник", Type = "GJ" };
        f.GeneralLedgerEntries.Journals.Add(j);
        j.Transactions.Add(Tx("000101", new(2026, 11, 3), "Покупка на стоки — ф-ра 0000001234", "0", Supplier1,
            Line("304", "0000001234", "0", Supplier1, "Лаптопи 2 бр.", debit: 2000m),
            Line("4531", "0000001234", "0", Supplier1, "ДДС по ф-ра 0000001234", debit: 400m),
            Line("401", "0000001234", "0", Supplier1, "Задължение по ф-ра 0000001234", credit: 2400m)));
        j.Transactions.Add(Tx("000102", new(2026, 11, 10), "Продажба — ф-ра 0000000001", Customer1, "0",
            Line("411", "0000000001", Customer1, "0", "Вземане по ф-ра 0000000001", debit: 3600m),
            Line("702", "0000000001", Customer1, "0", "Продажба на лаптоп", credit: 1500m),
            Line("703", "0000000001", Customer1, "0", "Монтаж и настройка", credit: 1500m),
            Line("4532", "0000000001", Customer1, "0", "ДДС по ф-ра 0000000001", credit: 600m)));
        j.Transactions.Add(Tx("000103", new(2026, 11, 17), "ВОД на стоки — ф-ра 0000000002", Customer2, "0",
            Line("411", "0000000002", Customer2, "0", "Вземане по ф-ра 0000000002", debit: 1500m),
            Line("702", "0000000002", Customer2, "0", "Продажба на лаптоп (ВОД)", credit: 1500m)));
        j.Transactions.Add(Tx("000104", new(2026, 11, 20), "Счетоводни услуги — ф-ра 0000005678", "0", Supplier2,
            Line("60206", "0000005678", "0", Supplier2, "Счетоводно обслужване 11.2026", debit: 400m),
            Line("4531", "0000005678", "0", Supplier2, "ДДС по ф-ра 0000005678", debit: 80m),
            Line("401", "0000005678", "0", Supplier2, "Задължение по ф-ра 0000005678", credit: 480m)));
        j.Transactions.Add(Tx("000105", new(2026, 11, 24), "Получено плащане по ф-ра 0000000001", Customer1, "0",
            Line("503", "BS-20261124-1", Customer1, "0", "Постъпление от Клиент Пример ООД", debit: 3600m),
            Line("411", "BS-20261124-1", Customer1, "0", "Погасяване на ф-ра 0000000001", credit: 3600m)));
        j.Transactions.Add(Tx("000106", new(2026, 11, 25), "Плащане по ф-ра 0000001234", "0", Supplier1,
            Line("401", "BS-20261125-1", "0", Supplier1, "Погасяване на ф-ра 0000001234", debit: 2400m),
            Line("503", "BS-20261125-1", "0", Supplier1, "Плащане към Доставчик Пример АД", credit: 2400m)));

        // Sales invoices (D = the line increases the receivable).
        var sd = f.SourceDocuments;
        sd.SalesInvoices.Invoices.Add(Invoice("0000000001", true, Customer1, c1, "411", new(2026, 11, 10), "000102",
            new[]
            {
                InvLine("1", "702", "P001", "Лаптоп 14\"", 1m, "H87", 1500m, new(2026, 11, 10), "100211", 20m),
                InvLine("2", "703", "S001", "Монтаж и настройка", 10m, "HUR", 150m, new(2026, 11, 10), "100211", 20m),
            }, paid: new(2026, 11, 24)));
        sd.SalesInvoices.Invoices.Add(Invoice("0000000002", true, Customer2, c2, "411", new(2026, 11, 17), "000103",
            new[] { InvLine("1", "702", "P001", "Лаптоп 14\" (ВОД)", 1m, "H87", 1500m, new(2026, 11, 17), "100215", 0m) }));

        // Purchase invoices.
        sd.PurchaseInvoices.Invoices.Add(Invoice("0000001234", false, Supplier1, s1, "401", new(2026, 11, 3), "000101",
            new[] { InvLine("1", "304", "P001", "Лаптоп 14\"", 2m, "H87", 1000m, new(2026, 11, 3), "100331", 20m) }, paid: new(2026, 11, 25)));
        sd.PurchaseInvoices.Invoices.Add(Invoice("0000005678", false, Supplier2, s2, "401", new(2026, 11, 20), "000104",
            new[] { InvLine("1", "60206", "U900", "Счетоводно обслужване 11.2026", 1m, "H87", 400m, new(2026, 11, 20), "100331", 20m) }));

        // Payments: AccountID = the counterparty's settlement account; D = money in, C = money out.
        sd.Payments.Payments.Add(Payment("BS-20261124-1", "000105", new(2026, 11, 24), "Получено плащане по ф-ра 0000000001",
            new PaymentLine
            {
                LineNumber = "1", SourceDocumentID = "0000000001", AccountID = "411", CustomerID = Customer1, SupplierID = "0",
                Description = "Плащане от Клиент Пример ООД", DebitCreditIndicator = "D", PaymentLineAmount = Eur(3600m),
            }));
        sd.Payments.Payments.Add(Payment("BS-20261125-1", "000106", new(2026, 11, 25), "Плащане по ф-ра 0000001234",
            new PaymentLine
            {
                LineNumber = "1", SourceDocumentID = "0000001234", AccountID = "401", CustomerID = "0", SupplierID = Supplier1,
                Description = "Плащане към Доставчик Пример АД", DebitCreditIndicator = "C", PaymentLineAmount = Eur(2400m),
            }));
        return f;
    }

    // ------------------------------------------------------------------ on demand (stock, November 2026)

    public static AuditFile OnDemand()
    {
        var f = new AuditFile { ReportType = ReportType.OnDemand, Header = Header(ReportType.OnDemand, new(2026, 11, 1), new(2026, 11, 30)) };
        var m = f.MasterFiles;
        m.UOMTable.Add(new UomEntry { UnitOfMeasure = "H87", Description = "бройка" });
        m.MovementTypeTable.Add(new MovementTypeEntry { MovementType = "10", Description = "Покупка" });
        m.MovementTypeTable.Add(new MovementTypeEntry { MovementType = "30", Description = "Продажба" });
        m.Products.Add(Product("P001", "01", "Лаптоп 14\"", "84713000", "H87"));
        m.Products.Add(Product("P002", "01", "Смартфон", "85171300", "H87"));

        // Opening + movements = closing for each product; quantity × unit price = value.
        m.PhysicalStock.Add(Stock("P001", "84713000", 1000m, open: 2m, close: 2m));
        m.PhysicalStock.Add(Stock("P002", "85171300", 300m, open: 5m, close: 3m));

        var mg = f.SourceDocuments.MovementOfGoods;
        mg.StockMovements.Add(Movement("СД-0001", new(2026, 11, 3), "10", "0000001234",
            MoveLine("1", "000101", "0", Supplier1, "P001", 2m, 2000m, "Покупка")));
        mg.StockMovements.Add(Movement("СД-0002", new(2026, 11, 10), "30", "0000000001",
            MoveLine("1", "000102", Customer1, "0", "P001", -1m, 1000m, "Продажба")));
        mg.StockMovements.Add(Movement("СД-0003", new(2026, 11, 17), "30", "0000000002",
            MoveLine("1", "000103", Customer2, "0", "P001", -1m, 1000m, "Продажба")));
        mg.StockMovements.Add(Movement("СД-0004", new(2026, 11, 26), "30", "0000000003",
            MoveLine("1", "000107", Customer1, "0", "P002", -2m, 600m, "Продажба")));
        return f;
    }

    // ------------------------------------------------------------------ annual (fixed assets, 2025)

    public static AuditFile Annual()
    {
        var f = new AuditFile { ReportType = ReportType.Annual, Header = Header(ReportType.Annual, new(2025, 1, 1), new(2025, 12, 31)) };
        var m = f.MasterFiles;

        // Bought in 2024: historical cost 2 400.00, 50 % a year (accounting and tax category IV).
        m.Assets.Add(new Asset
        {
            AssetID = "ДМА-0001", AccountID = "203", Description = "Лаптоп Dell Latitude",
            Suppliers = { new AssetSupplier { SupplierName = "Доставчик Пример АД", SupplierID = Supplier1, PostalAddress = Addr("ул. „Индустриална“", "7", "София", "1784", "BG-22") } },
            DateOfAcquisition = new(2024, 3, 15), StartUpDate = new(2024, 3, 15),
            Valuations = new AssetValuations
            {
                Sap =
                {
                    new ValuationSap
                    {
                        ValuationClass = "Компютърна техника", AcquisitionAndProductionCostsBegin = 2400m, AcquisitionAndProductionCostsEnd = 2400m,
                        InvestmentSupport = 0m, AssetLifeYear = 2m, AssetAddition = 0m, Transfers = 0m, AssetDisposal = 0m,
                        BookValueBegin = 1500m, DepreciationMethod = "Линеен", DepreciationPercentage = 50m, DepreciationForPeriod = 1200m,
                        AppreciationForPeriod = 0m, AccumulatedDepreciation = 2100m, BookValueEnd = 300m,
                    },
                },
                Dap =
                {
                    new ValuationDap
                    {
                        ValuationClass = "Категория IV", CategoryTaxDepreciable = 4, TaxDepreciableValue = 2400m, AccruedTaxDepreciation = 900m,
                        TaxValueAsset = 1500m, AnnualTaxDepreciationRate = 50m, MonthChangeAssetValue = "0", MonthSuspensionResumptionAccrual = "0",
                        MonthWriteOffAccounting = "0", MonthWriteOffTax = "0", NumberMonthsDepreciationDuring = 12,
                        DepreciationForPeriod = 1200m, AccumulatedDepreciation = 2100m, TaxValueEndPeriod = 300m,
                    },
                },
            },
        });

        // Bought in February 2025 and used from March: 10 months of depreciation.
        m.Assets.Add(new Asset
        {
            AssetID = "ДМА-0002", AccountID = "206", Description = "Лек автомобил",
            Suppliers = { new AssetSupplier { SupplierName = "Авто Пример ЕООД", SupplierID = CarDealer, PostalAddress = Addr("бул. „Асеновградско шосе“", "20", "Пловдив", "4004", "BG-16") } },
            DateOfAcquisition = new(2025, 2, 10), StartUpDate = new(2025, 3, 1),
            Valuations = new AssetValuations
            {
                Sap =
                {
                    new ValuationSap
                    {
                        ValuationClass = "Транспортни средства", AcquisitionAndProductionCostsBegin = 0m, AcquisitionAndProductionCostsEnd = 30000m,
                        InvestmentSupport = 0m, AssetLifeYear = 8m, AssetAddition = 30000m, Transfers = 0m, AssetDisposal = 0m,
                        BookValueBegin = 30000m, DepreciationMethod = "Линеен", DepreciationPercentage = 12.5m, DepreciationForPeriod = 3125m,
                        AppreciationForPeriod = 0m, AccumulatedDepreciation = 3125m, BookValueEnd = 26875m,
                    },
                },
                Dap =
                {
                    new ValuationDap
                    {
                        ValuationClass = "Категория V", CategoryTaxDepreciable = 5, TaxDepreciableValue = 30000m, AccruedTaxDepreciation = 0m,
                        TaxValueAsset = 30000m, AnnualTaxDepreciationRate = 25m, MonthChangeAssetValue = "0", MonthSuspensionResumptionAccrual = "0",
                        MonthWriteOffAccounting = "0", MonthWriteOffTax = "0", NumberMonthsDepreciationDuring = 10,
                        DepreciationForPeriod = 6250m, AccumulatedDepreciation = 6250m, TaxValueEndPeriod = 23750m,
                    },
                },
            },
        });

        var at = f.SourceDocuments.AssetTransactions;
        at.Transactions.Add(new AssetTransaction
        {
            AssetTransactionID = "AT-0001", AssetID = "ДМА-0002", AssetTransactionType = "10", Description = "Придобиване на лек автомобил",
            AssetTransactionDate = new(2025, 2, 10), TransactionID = "000215",
            SupplierCustomer = new AssetCounterparty { Name = "Авто Пример ЕООД", ID = CarDealer, PostalAddress = Addr("бул. „Асеновградско шосе“", "20", "Пловдив", "4004", "BG-16") },
            AcquisitionAndProductionCostsOnTransaction = 30000m, BookValueOnTransaction = 30000m, AssetTransactionAmount = 30000m,
        });
        at.Transactions.Add(new AssetTransaction
        {
            AssetTransactionID = "AT-0002", AssetID = "ДМА-0001", AssetTransactionType = "30", Description = "Амортизация за 2025 г.",
            AssetTransactionDate = new(2025, 12, 31), TransactionID = "001245", BookValueOnTransaction = 300m, AssetTransactionAmount = 1200m,
        });
        at.Transactions.Add(new AssetTransaction
        {
            AssetTransactionID = "AT-0003", AssetID = "ДМА-0002", AssetTransactionType = "30", Description = "Амортизация за 2025 г.",
            AssetTransactionDate = new(2025, 12, 31), TransactionID = "001245", BookValueOnTransaction = 26875m, AssetTransactionAmount = 3125m,
        });
        return f;
    }

    // ------------------------------------------------------------------ builders

    private static Header Header(ReportType type, DateOnly start, DateOnly end) => new()
    {
        AuditFileDateCreated = Created,
        SoftwareCompanyName = PrepareOptions.DefaultSoftwareCompany,
        SoftwareID = PrepareOptions.DefaultSoftwareId,
        SoftwareVersion = PrepareOptions.DefaultSoftwareVersion,
        HeaderComment = type.HeaderComment(),
        TaxAccountingBasis = "A",
        DefaultCurrencyCode = "EUR",
        Company = new CompanyHeader
        {
            RegistrationNumber = CompanyEik,
            Name = CompanyName,
            Addresses = { Addr("ул. „Примерна“", "1", "София", "1000", "BG-22") },
            Contacts =
            {
                new Contact
                {
                    ContactPerson = new PersonName { FirstName = "Мария", LastName = "Петрова" },
                    Telephone = { "+359 2 123 4567" }, Email = { "office@demo-targovia.example" },
                },
            },
            TaxRegistrations = { new TaxRegistration { TaxRegistrationNumber = "BG" + CompanyEik, TaxType = "100010", TaxAuthority = "НАП" } },
            BankAccounts = { new BankAccount { IBANNumber = "BG80BNBG96611020345678", AccountName = "Разплащателна сметка в евро" } },
        },
        Ownership = new Ownership
        {
            IsPartOfGroup = "5",
            BeneficialOwners = { new BeneficialOwner { NameCyrillicBG = "Иван Петров Иванов", EGN = "9952310000" } },
        },
        SelectionCriteria = new SelectionCriteria { SelectionStartDate = start, SelectionEndDate = end },
    };

    private static Address Addr(string street, string number, string city, string postal, string? region, string country = "BG") =>
        new() { StreetName = street, Number = number, City = city, PostalCode = postal, Region = region, Country = country };

    private static CompanyInfo Company(string registrationNumber, string name, Address address, string vat, string vatType = "100010") => new()
    {
        RegistrationNumber = registrationNumber,
        Name = name,
        Addresses = { address },
        TaxRegistrations = { new TaxRegistration { TaxRegistrationNumber = vat, TaxType = vatType } },
        RelatedParty = "N",
    };

    private static GeneralLedgerAccount Account(string id, string description, string type,
        decimal? openD = null, decimal? openC = null, decimal? closeD = null, decimal? closeC = null) => new()
    {
        AccountID = id, TaxpayerAccountID = id, AccountDescription = description, AccountType = type,
        OpeningDebitBalance = openC is null ? openD ?? 0m : null, OpeningCreditBalance = openC,
        ClosingDebitBalance = closeC is null ? closeD ?? 0m : null, ClosingCreditBalance = closeC,
    };

    private static TaxCodeDetail TaxCode(string code, string description, decimal percentage) =>
        new() { TaxCode = code, Description = description, TaxPercentage = percentage, BaseRate = 1m, Country = "BG" };

    private static Product Product(string code, string goodsServices, string description, string cn, string uom) => new()
    {
        ProductCode = code, GoodsServicesID = goodsServices, Description = description, ProductCommodityCode = cn,
        UOMBase = uom, UOMStandard = uom, UOMToUOMBaseConversionFactor = 1m,
    };

    private static Amount Eur(decimal value) => new(value, "EUR", value, 1m);

    private static TaxInformation NoTax() => new() { TaxType = "000", TaxCode = "000000", TaxAmount = Eur(0m) };

    private static GlTransaction Tx(string id, DateOnly date, string description, string customer, string supplier, params GlTransactionLine[] lines)
    {
        var t = new GlTransaction
        {
            TransactionID = id, Period = date.Month, PeriodYear = date.Year, TransactionDate = date, Description = description,
            SystemEntryDate = date, GLPostingDate = date, CustomerID = customer, SupplierID = supplier, SourceID = "M.PETROVA",
        };
        var n = 1;
        foreach (var l in lines) { l.RecordID = (n++).ToString(); t.Lines.Add(l); }
        return t;
    }

    private static GlTransactionLine Line(string account, string document, string customer, string supplier, string description,
        decimal? debit = null, decimal? credit = null) => new()
    {
        AccountID = account, TaxpayerAccountID = account, SourceDocumentID = document, CustomerID = customer, SupplierID = supplier,
        Description = description, DebitAmount = debit is { } d ? Eur(d) : null, CreditAmount = credit is { } c ? Eur(c) : null,
        TaxInformation = { NoTax() },
    };

    private static InvoiceLine InvLine(string no, string account, string product, string description, decimal quantity, string uom,
        decimal unitPrice, DateOnly taxPoint, string taxCode, decimal rate)
    {
        var amount = quantity * unitPrice;
        return new InvoiceLine
        {
            LineNumber = no, AccountID = account, ProductCode = product, ProductDescription = description, Quantity = quantity,
            InvoiceUOM = uom, UnitPrice = unitPrice, TaxPointDate = taxPoint, Description = description,
            InvoiceLineAmount = Eur(amount), DebitCreditIndicator = "D",
            TaxInformation =
            {
                new TaxInformation
                {
                    TaxType = "100", TaxCode = taxCode, TaxPercentage = rate, TaxBase = amount,
                    TaxAmount = Eur(Math.Round(amount * rate / 100m, 2, MidpointRounding.AwayFromZero)),
                },
            },
        };
    }

    private static Invoice Invoice(string no, bool sales, string partyId, CompanyInfo party, string account, DateOnly date, string transactionId,
        IEnumerable<InvoiceLine> lines, DateOnly? paid = null)
    {
        var info = new InvoiceParty { ID = partyId, Name = party.Name, BillingAddress = party.Addresses[0] };
        var i = new Invoice
        {
            InvoiceNo = no, CustomerInfo = sales ? info : null, SupplierInfo = sales ? null : info, AccountID = account,
            Period = date.Month, PeriodYear = date.Year, InvoiceDate = date, InvoiceType = "01", SelfBillingIndicator = "N",
            SourceID = "M.PETROVA", GLPostingDate = date, TransactionID = transactionId,
        };
        i.Lines.AddRange(lines);
        var net = i.Lines.Sum(l => l.InvoiceLineAmount!.Value!.Value);
        var tax = i.Lines.SelectMany(l => l.TaxInformation).Sum(t => t.TaxAmount?.Value ?? 0m);
        i.DocumentTotals = new DocumentTotals { NetTotal = net, GrossTotal = net + tax };
        if (paid is { } p)
            i.Settlements.Add(new Settlement { SettlementAmount = Eur(net + tax), SettlementDate = p, PaymentMechanism = "42" });
        return i;
    }

    private static Payment Payment(string reference, string transactionId, DateOnly date, string description, PaymentLine line)
    {
        line.TaxPointDate = date;
        return new Payment
        {
            PaymentRefNo = reference, Period = date.Month, PeriodYear = date.Year, TransactionID = transactionId, TransactionDate = date,
            PaymentMethod = "03", Description = description, SystemID = reference, SourceID = "M.PETROVA", Lines = { line },
            Settlement = new Settlement { SettlementAmount = Eur(line.PaymentLineAmount!.Value!.Value), SettlementDate = date, PaymentMechanism = "42" },
        };
    }

    private static PhysicalStockEntry Stock(string product, string cn, decimal unitPrice, decimal open, decimal close) => new()
    {
        WarehouseID = "СКЛАД-1", ProductCode = product, StockAccountNo = "304", ProductType = "30", StockAccountCommodityCode = cn,
        OwnerID = OwnId, UOMPhysicalStock = "H87", UOMToUOMBaseConversionFactor = 1m, UnitPriceBegin = unitPrice, UnitPriceEnd = unitPrice,
        OpeningStockQuantity = open, OpeningStockValue = open * unitPrice, ClosingStockQuantity = close, ClosingStockValue = close * unitPrice,
    };

    private static StockMovement Movement(string reference, DateOnly date, string type, string document, params StockMovementLine[] lines)
    {
        var s = new StockMovement
        {
            MovementReference = reference, MovementDate = date, MovementPostingDate = date, TaxPointDate = date, MovementType = type,
            SourceID = "M.PETROVA", SystemID = reference, DocumentType = "01", DocumentNumber = document,
        };
        s.Lines.AddRange(lines);
        return s;
    }

    private static StockMovementLine MoveLine(string no, string transactionId, string customer, string supplier, string product,
        decimal quantity, decimal bookValue, string subType) => new()
    {
        LineNumber = no, AccountID = "304", TransactionID = transactionId, CustomerID = customer, SupplierID = supplier, ProductCode = product,
        Quantity = quantity, UnitOfMeasure = "H87", UOMToUOMPhysicalStockConversionFactor = 1m, BookValue = bookValue, MovementSubType = subType,
    };
}
