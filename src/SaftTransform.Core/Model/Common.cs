namespace SaftTransform.Core.Model;

/// <summary>The three kinds of Bulgarian SAF-T files (HeaderComment M / D / A).</summary>
public enum ReportType
{
    /// <summary>Monthly file: GL accounts, customers, suppliers, GL entries, invoices, payments.</summary>
    Monthly,
    /// <summary>On-demand file (stock): products, physical stock, movements of goods.</summary>
    OnDemand,
    /// <summary>Annual file (fixed assets): assets and asset transactions.</summary>
    Annual,
}

public static class ReportTypeExtensions
{
    /// <summary>Value of Header/HeaderComment as defined by NRA (S.H.11).</summary>
    public static string HeaderComment(this ReportType t) => t switch
    {
        ReportType.Monthly => "M",
        ReportType.OnDemand => "D",
        ReportType.Annual => "A",
        _ => throw new ArgumentOutOfRangeException(nameof(t)),
    };

    public static ReportType? FromHeaderComment(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "M" => ReportType.Monthly,
        "D" => ReportType.OnDemand,
        "A" or "А" /* Cyrillic A */ => ReportType.Annual,
        _ => null,
    };

    public static string DisplayBg(this ReportType t) => t switch
    {
        ReportType.Monthly => "Месечен",
        ReportType.OnDemand => "При поискване (материални запаси)",
        ReportType.Annual => "Годишен (активи)",
        _ => t.ToString(),
    };

    public static string DisplayEn(this ReportType t) => t switch
    {
        ReportType.Monthly => "Monthly",
        ReportType.OnDemand => "On demand (inventory)",
        ReportType.Annual => "Annual (fixed assets)",
        _ => t.ToString(),
    };
}

/// <summary>AddressStructure (S.AD).</summary>
public sealed class Address
{
    public string? StreetName { get; set; }
    public string? Number { get; set; }
    public string? AdditionalAddressDetail { get; set; }
    public string? Building { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? Region { get; set; }
    public string? Country { get; set; }
    public string? AddressType { get; set; }

    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(StreetName) && string.IsNullOrWhiteSpace(Number) &&
        string.IsNullOrWhiteSpace(AdditionalAddressDetail) && string.IsNullOrWhiteSpace(Building) &&
        string.IsNullOrWhiteSpace(City) && string.IsNullOrWhiteSpace(PostalCode) &&
        string.IsNullOrWhiteSpace(Region) && string.IsNullOrWhiteSpace(Country) &&
        string.IsNullOrWhiteSpace(AddressType);
}

/// <summary>PersonNameStructure (S.PN).</summary>
public sealed class PersonName
{
    public string? Title { get; set; }
    public string? FirstName { get; set; }
    public string? Initials { get; set; }
    public string? LastNamePrefix { get; set; }
    public string? LastName { get; set; }
    public string? BirthName { get; set; }
    public string? Salutation { get; set; }
    public List<string> OtherTitles { get; set; } = new();
}

/// <summary>ContactInformationStructure (S.CI).</summary>
public sealed class Contact
{
    public PersonName? ContactPerson { get; set; }
    public List<string> Telephone { get; set; } = new();
    public string? Fax { get; set; }
    public List<string> Email { get; set; } = new();
    public List<string> Website { get; set; } = new();
}

/// <summary>TaxIDStructure (S.TID).</summary>
public sealed class TaxRegistration
{
    public string? TaxRegistrationNumber { get; set; }
    /// <summary>VAT_TaxType nomenclature: 100010 / 100020 / 100030.</summary>
    public string? TaxType { get; set; }
    public string? TaxNumber { get; set; }
    public string? TaxAuthority { get; set; }
    public DateOnly? TaxVerificationDate { get; set; }
}

/// <summary>SortCodeStructure — payment operator that issued a non-IBAN account (S.BA.5-9).</summary>
public sealed class SortCode
{
    public string? RegistrationNumber { get; set; }
    public string? Name { get; set; }
    public string? NameLatin { get; set; }
    public List<string> AddressCountry { get; set; } = new();
    public List<Contact> Contacts { get; set; } = new();
}

/// <summary>BankAccountStructure (S.BA): either IBAN, or AccountNumber + SortCode.</summary>
public sealed class BankAccount
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public string? IBANNumber { get; set; }
    public string? AccountNumber { get; set; }
    public string? AccountName { get; set; }
    public SortCode? SortCode { get; set; }
}

/// <summary>CompanyStructure (S.C) — used for customers, suppliers and owners.</summary>
public sealed class CompanyInfo
{
    public string? RegistrationNumber { get; set; }
    /// <summary>Name in Cyrillic (choice with <see cref="NameLatin"/>).</summary>
    public string? Name { get; set; }
    public string? NameLatin { get; set; }
    public List<Address> Addresses { get; set; } = new();
    public List<Contact> Contacts { get; set; } = new();
    public List<TaxRegistration> TaxRegistrations { get; set; } = new();
    public List<BankAccount> BankAccounts { get; set; } = new();
    /// <summary>Y / N (S.C.7).</summary>
    public string? RelatedParty { get; set; }
    public DateOnly? RelatedPartyStartDate { get; set; }
    public DateOnly? RelatedPartyEndDate { get; set; }
}

/// <summary>AmountStructure (S.AM). <see cref="Value"/> is in the default currency (EUR).</summary>
public sealed class Amount
{
    public decimal? Value { get; set; }
    public string? CurrencyCode { get; set; }
    public decimal? CurrencyAmount { get; set; }
    public decimal? ExchangeRate { get; set; }

    public Amount() { }

    public Amount(decimal value, string currencyCode = "EUR", decimal? currencyAmount = null, decimal? exchangeRate = null)
    {
        Value = value;
        CurrencyCode = currencyCode;
        CurrencyAmount = currencyAmount ?? value;
        ExchangeRate = exchangeRate;
    }
}

/// <summary>TaxInformationStructure (S.TI).</summary>
public sealed class TaxInformation
{
    public string? TaxType { get; set; }
    public string? TaxCode { get; set; }
    public decimal? TaxPercentage { get; set; }
    public decimal? TaxBase { get; set; }
    public string? TaxBaseDescription { get; set; }
    public Amount? TaxAmount { get; set; }
    public string? TaxExemptionReason { get; set; }
    public string? TaxDeclarationPeriod { get; set; }
}

/// <summary>AnalysisStructure (S.AN).</summary>
public sealed class Analysis
{
    public string? AnalysisType { get; set; }
    public string? AnalysisID { get; set; }
    public Amount? AnalysisAmount { get; set; }
}

/// <summary>ShippingPointStructure (S.SP).</summary>
public sealed class ShippingPoint
{
    public string? DeliveryID { get; set; }
    public DateOnly? DeliveryDate { get; set; }
    public string? WarehouseID { get; set; }
    public string? LocationID { get; set; }
    public string? UCR { get; set; }
    public Address? Address { get; set; }
}
