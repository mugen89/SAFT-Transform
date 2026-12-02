using SaftTransform.Core.Model;

namespace SaftTransform.App.Infrastructure;

/// <summary>Short descriptions of a report for the UI.</summary>
public static class ReportText
{
    public static string Type(ReportType t) => Loc.Instance.IsBulgarian ? t.DisplayBg() : t.DisplayEn();

    public static string Period(AuditFile f)
    {
        var sc = f.Header.SelectionCriteria;
        if (sc.EffectiveStart is not { } s || sc.EffectiveEnd is not { } e) return "—";
        if (f.ReportType == ReportType.Monthly && s.Year == e.Year && s.Month == e.Month && s.Day == 1 && e.AddDays(1).Day == 1)
            return s.ToString("MM.yyyy");
        if (f.ReportType == ReportType.Annual && s.Year == e.Year && s is { Month: 1, Day: 1 } && e is { Month: 12, Day: 31 })
            return s.ToString("yyyy");
        return $"{s:dd.MM.yyyy} – {e:dd.MM.yyyy}";
    }

    public static string Company(AuditFile f)
    {
        var c = f.Header.Company;
        var name = string.IsNullOrWhiteSpace(c.Name) ? "—" : c.Name.Trim();
        return string.IsNullOrWhiteSpace(c.RegistrationNumber) ? name : $"{name} ({c.RegistrationNumber.Trim()})";
    }

    /// <summary>"Monthly · 11.2026 · Company (EIK)".</summary>
    public static string Summary(AuditFile f) => $"{Type(f.ReportType)} · {Period(f)} · {Company(f)}";
}
