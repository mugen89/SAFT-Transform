using System.Globalization;

namespace SaftTransform.Core.Xml;

/// <summary>Value formatting rules of the Bulgarian SAF-T XSD (simple types).</summary>
public static class SaftFormat
{
    public const string Namespace = "mf:nra:dgti:dxxxx:declaration:v1";
    public const string Prefix = "nsSAFT";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>SAFmonetaryType: decimal(18,2).</summary>
    public static string Money(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero).ToString("0.00", Inv);

    /// <summary>SAFexchangerateType: decimal(18,4).</summary>
    public static string ExchangeRate(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero).ToString("0.0000", Inv);

    /// <summary>SAFquantityType: decimal(22,6).</summary>
    public static string Quantity(decimal v) => Math.Round(v, 6, MidpointRounding.AwayFromZero).ToString("0.######", Inv);

    /// <summary>Unrestricted xs:decimal (percentages, factors, useful life ...). Never uses exponent notation.</summary>
    public static string Decimal(decimal v) => v.ToString("0.############################", Inv);

    /// <summary>SAFBaseRate: 0..1 with 2 decimals.</summary>
    public static string BaseRate(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero).ToString("0.##", Inv);

    public static string Integer(long v) => v.ToString(Inv);

    public static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", Inv);

    public static string Time(TimeOnly t) => t.ToString("HH:mm:ss", Inv);

    public static int DecimalPlaces(decimal v)
    {
        v = Math.Abs(v);
        int places = 0;
        while (v != Math.Truncate(v) && places < 29) { v *= 10; places++; }
        return places;
    }

    public static int TotalDigits(decimal v)
    {
        var s = Math.Abs(v).ToString("0.############################", Inv).Replace(".", "").TrimStart('0');
        return Math.Max(1, s.Length);
    }

    /// <summary>
    /// File name required by Appendix 3: EIK_MM_YYYY.xml (monthly), EIK_YYYY.xml (annual),
    /// EIK_DD_MM_YYYY_DD_MM_YYYY.xml (on demand).
    /// </summary>
    public static string FileName(Model.ReportType type, string eik, DateOnly start, DateOnly end)
    {
        eik = (eik ?? "").Trim();
        return type switch
        {
            Model.ReportType.Monthly => $"{eik}_{start:MM}_{start:yyyy}.xml",
            Model.ReportType.Annual => $"{eik}_{start:yyyy}.xml",
            Model.ReportType.OnDemand => $"{eik}_{start:dd}_{start:MM}_{start:yyyy}_{end:dd}_{end:MM}_{end:yyyy}.xml",
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };
    }
}
