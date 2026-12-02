using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace SaftTransform.Core.Excel;

/// <summary>Lenient parsing of Excel cell values (Bulgarian and international number/date formats).</summary>
public static class CellParser
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly string[] DateFormats =
    {
        "dd.MM.yyyy", "d.M.yyyy", "dd.MM.yy", "d.M.yy", "yyyy-MM-dd", "yyyy-M-d", "dd/MM/yyyy", "d/M/yyyy",
        "dd-MM-yyyy", "d-M-yyyy", "yyyyMMdd", "yyyy.MM.dd", "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy H:mm", "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-dd HH:mm:ss", "d.M.yyyy H:mm:ss",
    };

    private static readonly string[] TimeFormats = { "HH:mm:ss", "H:mm:ss", "HH:mm", "H:mm", "HHmmss" };

    /// <summary>The cell value; formulas that cannot be evaluated fall back to the cached value.</summary>
    public static XLCellValue Value(IXLCell cell)
    {
        try { return cell.Value; }
        catch
        {
            try { return cell.CachedValue; } catch { return Blank.Value; }
        }
    }

    public static bool IsBlank(XLCellValue v) =>
        v.Type == XLDataType.Blank || (v.Type == XLDataType.Text && string.IsNullOrWhiteSpace(v.GetText()));

    /// <summary>Text representation of any cell value (numbers without thousands separators, dates as dd.MM.yyyy).</summary>
    public static string? Text(XLCellValue v)
    {
        switch (v.Type)
        {
            case XLDataType.Blank:
                return null;
            case XLDataType.Text:
                var s = CleanText(v.GetText());
                return s.Length == 0 ? null : s;
            case XLDataType.Number:
                return FormatNumber(v.GetNumber());
            case XLDataType.Boolean:
                return v.GetBoolean() ? "TRUE" : "FALSE";
            case XLDataType.DateTime:
                var d = v.GetDateTime();
                return d.TimeOfDay == TimeSpan.Zero ? d.ToString("dd.MM.yyyy", Inv) : d.ToString("dd.MM.yyyy HH:mm:ss", Inv);
            case XLDataType.TimeSpan:
                return v.GetTimeSpan().ToString(@"hh\:mm\:ss", Inv);
            case XLDataType.Error:
                return "#" + v.GetError();
            default:
                return v.ToString();
        }
    }

    /// <summary>Trims, replaces non-breaking spaces and removes control characters (except tab/newline).</summary>
    public static string CleanText(string s)
    {
        if (s.Length == 0) return s;
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c == ' ' || c == ' ' || c == ' ') sb.Append(' ');
            else if (c == '​' || c == '﻿') continue;
            else if (char.IsControl(c) && c != '\n' && c != '\t') continue;
            else sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    public static string FormatNumber(double d)
    {
        if (Math.Abs(d) < 1e15 && d == Math.Floor(d)) return ((long)d).ToString(Inv);
        return ToDecimal(d).ToString(Inv);
    }

    /// <summary>Converts an Excel double to decimal using the shortest round-trip representation.</summary>
    public static decimal ToDecimal(double d)
    {
        if (double.IsNaN(d) || double.IsInfinity(d)) return 0m;
        var r = d.ToString("R", Inv);
        return decimal.TryParse(r, NumberStyles.Float, Inv, out var m) ? m : (decimal)d;
    }

    /// <summary>Parses numbers such as "1 234,56", "1,234.56", "1.234,56", "(100)", "100-", "20%", "15 лв.".</summary>
    public static bool TryParseNumber(string? input, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = CleanText(input);
        foreach (var token in new[] { "лв.", "лв", "BGN", "EUR", "€", "%", " ", " ", "'", "’", "_" })
            s = s.Replace(token, "", StringComparison.OrdinalIgnoreCase);
        if (s.Length == 0) return false;
        var negative = false;
        if (s.StartsWith('(') && s.EndsWith(')')) { negative = true; s = s[1..^1]; }
        if (s.EndsWith('-') && s.Length > 1) { negative = true; s = s[..^1]; }
        if (s.StartsWith('−')) s = "-" + s[1..]; // unicode minus
        int lastComma = s.LastIndexOf(','), lastDot = s.LastIndexOf('.');
        if (lastComma >= 0 && lastDot >= 0)
        {
            s = lastComma > lastDot ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        }
        else if (lastComma >= 0)
        {
            s = s.Count(c => c == ',') > 1 ? s.Replace(",", "") : s.Replace(',', '.');
        }
        else if (lastDot >= 0 && s.Count(c => c == '.') > 1)
        {
            s = s.Replace(".", "");
        }
        if (!decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, Inv, out value))
            return false;
        if (negative) value = -value;
        return true;
    }

    public static bool TryParseDate(string? input, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = CleanText(input);
        if (s.EndsWith("г.", StringComparison.Ordinal)) s = s[..^2].Trim();
        else if (s.EndsWith('г')) s = s[..^1].Trim();
        if (DateTime.TryParseExact(s, DateFormats, Inv, DateTimeStyles.AllowWhiteSpaces, out var dt))
        {
            date = DateOnly.FromDateTime(dt);
            return true;
        }
        if (double.TryParse(s, NumberStyles.Float, Inv, out var serial) && serial is >= 1 and < 2958466)
        {
            date = DateOnly.FromDateTime(DateTime.FromOADate(serial));
            return true;
        }
        return false;
    }

    public static bool TryParseTime(string? input, out TimeOnly time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = CleanText(input);
        if (TimeOnly.TryParseExact(s, TimeFormats, Inv, DateTimeStyles.AllowWhiteSpaces, out time)) return true;
        if (DateTime.TryParseExact(s, DateFormats, Inv, DateTimeStyles.AllowWhiteSpaces, out var dt))
        {
            time = TimeOnly.FromDateTime(dt);
            return true;
        }
        return false;
    }

    /// <summary>True when the cell is formatted as a percentage (then 0.2 means 20).</summary>
    public static bool IsPercentFormat(IXLCell cell)
    {
        try
        {
            var nf = cell.Style.NumberFormat;
            return nf.NumberFormatId is 9 or 10 || (nf.Format?.Contains('%') ?? false);
        }
        catch
        {
            return false;
        }
    }
}
