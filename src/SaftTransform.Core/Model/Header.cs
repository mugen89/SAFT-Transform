namespace SaftTransform.Core.Model;

/// <summary>Header (HeaderStructure + TaxAccountingBasis/TaxEntity).</summary>
public sealed class Header
{
    public string? AuditFileVersion { get; set; } = "1.0.3";
    public string? AuditFileCountry { get; set; } = "BG";
    public string? AuditFileRegion { get; set; }
    public DateOnly? AuditFileDateCreated { get; set; }
    public string? SoftwareCompanyName { get; set; }
    public string? SoftwareID { get; set; }
    public string? SoftwareVersion { get; set; }
    public CompanyHeader Company { get; set; } = new();
    public Ownership Ownership { get; set; } = new();
    public string? DefaultCurrencyCode { get; set; } = "EUR";
    public SelectionCriteria SelectionCriteria { get; set; } = new();
    /// <summary>M (monthly) / A (annual) / D (on demand).</summary>
    public string? HeaderComment { get; set; }
    public long? SegmentIndex { get; set; }
    public long? TotalSegmentsInSequence { get; set; }
    /// <summary>A, P, BANK or INSURANCE.</summary>
    public string? TaxAccountingBasis { get; set; } = "A";
    public string? TaxEntity { get; set; }
}

/// <summary>CompanyHeaderStructure (S.CMH) — the company submitting the file.</summary>
public sealed class CompanyHeader
{
    /// <summary>EIK (UIC) of the submitting company.</summary>
    public string? RegistrationNumber { get; set; }
    public string? Name { get; set; }
    public List<Address> Addresses { get; set; } = new();
    public List<Contact> Contacts { get; set; } = new();
    public List<TaxRegistration> TaxRegistrations { get; set; } = new();
    public List<BankAccount> BankAccounts { get; set; } = new();
}

/// <summary>
/// OwnershipStructure (S.O). In XML the owner fields are parallel repeated elements; here each
/// beneficial / ultimate owner is one record and the writer emits the columns in schema order.
/// </summary>
public sealed class Ownership
{
    /// <summary>1 HQ of local group, 2 HQ of multinational group, 3 part of local group, 4 part of multinational group, 5 not part of a group.</summary>
    public string? IsPartOfGroup { get; set; }
    public List<BeneficialOwner> BeneficialOwners { get; set; } = new();
    public List<UltimateOwner> UltimateOwners { get; set; } = new();
}

public sealed class BeneficialOwner
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public string? NameCyrillicBG { get; set; }
    public string? EGN { get; set; }
    public string? NameLatinForeign { get; set; }
    /// <summary>Citizenship of a foreign beneficial owner (ISO country).</summary>
    public string? CountryForeign { get; set; }
    /// <summary>Country of residence of a foreign beneficial owner (ISO country).</summary>
    public string? CountryForeignCode { get; set; }
}

public sealed class UltimateOwner
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public string? NameCyrillicBG { get; set; }
    public string? UICBG { get; set; }
    public string? NameCyrillicForeign { get; set; }
    public string? NameLatinForeign { get; set; }
    public string? CountryForeign { get; set; }
}

/// <summary>SelectionCriteriaStructure (S.SC): either the date pair or the period quadruple.</summary>
public sealed class SelectionCriteria
{
    public string? TaxReportingJurisdiction { get; set; }
    public string? CompanyEntity { get; set; }
    public DateOnly? SelectionStartDate { get; set; }
    public DateOnly? SelectionEndDate { get; set; }
    public long? PeriodStart { get; set; }
    public long? PeriodStartYear { get; set; }
    public long? PeriodEnd { get; set; }
    public long? PeriodEndYear { get; set; }
    public string? DocumentType { get; set; }
    public List<string> OtherCriteria { get; set; } = new();

    /// <summary>Effective start date (from the date pair, or the first day of PeriodStart/PeriodStartYear).</summary>
    public DateOnly? EffectiveStart =>
        SelectionStartDate ?? (PeriodStart is >= 1 and <= 12 && PeriodStartYear is > 0
            ? new DateOnly((int)PeriodStartYear.Value, (int)PeriodStart.Value, 1) : null);

    /// <summary>Effective end date (from the date pair, or the last day of PeriodEnd/PeriodEndYear).</summary>
    public DateOnly? EffectiveEnd
    {
        get
        {
            if (SelectionEndDate is not null) return SelectionEndDate;
            if (PeriodEnd is >= 1 and <= 12 && PeriodEndYear is > 0)
            {
                var y = (int)PeriodEndYear.Value; var m = (int)PeriodEnd.Value;
                return new DateOnly(y, m, DateTime.DaysInMonth(y, m));
            }
            return null;
        }
    }
}
