using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace SaftTransform.Core.Reference;

/// <summary>
/// Reads the official NRA workbook "SAF-T_BG_Structure_Definition_V_x.xlsx" (Appendix 2) and extracts
/// all nomenclatures and field definitions. Run again whenever NRA publishes a new version.
/// </summary>
public static class ReferenceDataExtractor
{
    private static readonly Regex FieldId = new(@"^[A-Z]{1,4}(\.[A-Z0-9]{1,4})*\.\d+(\.\d+)?$", RegexOptions.CultureInvariant);

    public static ReferenceData Extract(string xlsxPath)
    {
        using var wb = new XLWorkbook(xlsxPath);
        var data = new ReferenceData
        {
            Source = Path.GetFileName(xlsxPath),
            Version = Regex.Match(Path.GetFileName(xlsxPath), @"V_(\d+(\.\d+)+)").Groups[1].Value,
            ExtractedAtUtc = DateTime.UtcNow,
        };

        data.Accounts = Accounts(Sheet(wb, "NRA_Nom_Accounts"));
        (data.TaxCodes, data.TaxTypes) = TaxCodes(Sheet(wb, "TAX-IMP"));
        data.IbanFormats = IbanFormats(Sheet(wb, "IBAN"));
        data.Countries = SimpleList(Sheet(wb, "ISO3166-1"), codeHeader: "Код", nameHeader: "Наименование");
        data.Regions = SimpleList(Sheet(wb, "ISO3166-2BG"), codeHeader: "Код", nameHeader: "Наименование");
        data.Currencies = Currencies(Sheet(wb, "ISO4217"));
        data.InvoiceTypes = SimpleList(Sheet(wb, "Nom_Invoice_Types"), "Код", "Наименование", pad: 2);
        (data.PaymentMethods, data.PaymentMechanisms) = Payments(Sheet(wb, "Nom_PaymentMethod"));
        data.UnitsOfMeasure = Units(Sheet(wb, "Unit of Measure"));
        data.CnCodes = CnCodes(Sheet(wb, "NC8_TARIC"));
        data.CnChapters = CnChapters(Sheet(wb, "NC8_TARIC"));
        data.StockMovementTypes = SimpleList(Sheet(wb, "Stock movement"), "Код", "Наименование", numericOnly: true);
        data.AssetMovementTypes = SimpleList(Sheet(wb, "AssetMovementTypes"), "Код", "Описание", numericOnly: true);
        data.VatTaxTypes = SimpleList(Sheet(wb, "VAT_TaxType"), "Код", "Описание", numericOnly: true);
        data.InventoryTypes = SimpleList(Sheet(wb, "Nom_Inventory_Types"), "Код", "Наименование", numericOnly: true);

        foreach (var ws in wb.Worksheets)
        {
            var n = ws.Name.Trim();
            if (Regex.IsMatch(n, @"^\d+(\.\d+)*\.\s") && !n.Contains("SimpleTypes", StringComparison.OrdinalIgnoreCase))
                data.Fields.AddRange(Fields(ws));
        }
        return data;
    }

    // ------------------------------------------------------------------ helpers

    private static IXLWorksheet Sheet(XLWorkbook wb, string startsWith) =>
        wb.Worksheets.FirstOrDefault(w => w.Name.Trim().StartsWith(startsWith, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidDataException($"Sheet '{startsWith}…' not found in the workbook.");

    private static string Text(IXLCell c)
    {
        var v = c.Value;
        if (v.IsBlank) return "";
        if (v.IsNumber)
        {
            var d = v.GetNumber();
            return d == Math.Floor(d) && Math.Abs(d) < 1e15
                ? ((long)d).ToString(CultureInfo.InvariantCulture)
                : d.ToString(CultureInfo.InvariantCulture);
        }
        return Norm(c.GetString());
    }

    private const char Nbsp = (char)0xA0;

    private static string Norm(string s) => Regex.Replace(s.Replace(Nbsp, ' ').Trim(), @"[ \t]+", " ");

    private static decimal? Number(IXLCell c)
    {
        if (c.Value.IsNumber) return (decimal)c.Value.GetNumber();
        return decimal.TryParse(Text(c).Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    /// <summary>Finds the header row (first row with a cell for which <paramref name="isHeaderCell"/> is true) and maps header texts to columns.</summary>
    private static (int Row, Dictionary<string, int> Cols) Header(IXLWorksheet ws, Func<string, bool> isHeaderCell, int maxRows = 30)
    {
        var last = ws.LastColumnUsed()?.ColumnNumber() ?? 10;
        for (int r = 1; r <= maxRows; r++)
        {
            var row = ws.Row(r);
            for (int c = 1; c <= last; c++)
            {
                if (!isHeaderCell(Text(row.Cell(c)))) continue;
                var cols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int k = 1; k <= last; k++)
                {
                    var h = Text(row.Cell(k));
                    if (h.Length > 0 && !cols.ContainsKey(h)) cols[h] = k;
                }
                return (r, cols);
            }
        }
        throw new InvalidDataException($"Header row not found in sheet '{ws.Name}'.");
    }

    private static int Col(Dictionary<string, int> cols, string startsWith)
    {
        var c = cols.FirstOrDefault(kv => kv.Key.StartsWith(startsWith, StringComparison.OrdinalIgnoreCase)).Value;
        return c > 0 ? c : throw new InvalidDataException($"Column '{startsWith}' not found.");
    }

    private static int ColContaining(Dictionary<string, int> cols, string part)
    {
        var c = cols.FirstOrDefault(kv => kv.Key.Contains(part, StringComparison.OrdinalIgnoreCase)).Value;
        return c > 0 ? c : throw new InvalidDataException($"Column containing '{part}' not found.");
    }

    private static int LastRow(IXLWorksheet ws) => ws.LastRowUsed()?.RowNumber() ?? 0;

    // ------------------------------------------------------------------ sheets

    private static List<CodeItem> SimpleList(IXLWorksheet ws, string codeHeader, string nameHeader, int pad = 0, bool numericOnly = false)
    {
        var (hr, cols) = Header(ws, t => t.Equals(codeHeader, StringComparison.OrdinalIgnoreCase));
        int cc = Col(cols, codeHeader), nc = Col(cols, nameHeader);
        var list = new List<CodeItem>();
        for (int r = hr + 1; r <= LastRow(ws); r++)
        {
            var code = Text(ws.Cell(r, cc));
            var name = Text(ws.Cell(r, nc));
            if (code.Length == 0 || code.Length > 12) continue;
            if (numericOnly && !code.All(char.IsAsciiDigit)) continue;
            if (pad > 0 && code.All(char.IsAsciiDigit)) code = code.PadLeft(pad, '0');
            if (list.Any(i => i.Code == code)) continue;
            list.Add(new CodeItem { Code = code, Name = name });
        }
        return list;
    }

    private static List<CodeItem> Accounts(IXLWorksheet ws)
    {
        var (hr, cols) = Header(ws, t => t.Equals("Сметка", StringComparison.OrdinalIgnoreCase));
        int cc = Col(cols, "Сметка"), nc = Col(cols, "Описание");
        var list = new List<CodeItem>();
        string? section = null, group = null;
        for (int r = hr + 1; r <= LastRow(ws); r++)
        {
            var code = Text(ws.Cell(r, cc));
            var name = Text(ws.Cell(r, nc));
            if (code.Length == 0)
            {
                if (name.StartsWith("Раздел", StringComparison.OrdinalIgnoreCase)) { section = name; group = null; }
                else if (name.StartsWith("група", StringComparison.OrdinalIgnoreCase)) group = name;
                continue;
            }
            if (!code.All(char.IsAsciiDigit)) continue;
            if (name.StartsWith(code + " ", StringComparison.Ordinal)) name = name[(code.Length + 1)..].Trim();
            list.Add(new CodeItem { Code = code, Name = name, Group = group, GroupName = section });
        }
        return list;
    }

    private static (List<CodeItem> Codes, List<CodeItem> Types) TaxCodes(IXLWorksheet ws)
    {
        var (hr, cols) = Header(ws, t => t.Contains("/TaxType/", StringComparison.OrdinalIgnoreCase));
        int tc = ColContaining(cols, "/TaxType/");
        int codeCol = ColContaining(cols, "/TaxCode/");
        int nameCol = tc + 1, descCol = codeCol + 1, rateCol = codeCol + 2, noteCol = codeCol + 3;

        var typeNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var codes = new List<CodeItem>();
        for (int r = hr + 1; r <= LastRow(ws); r++)
        {
            var type = Text(ws.Cell(r, tc));
            var typeName = Text(ws.Cell(r, nameCol));
            var code = Text(ws.Cell(r, codeCol));
            if (type.Length > 0 && typeName.Length > 0) typeNames[type] = typeName;
            if (code.Length != 6 || !code.All(char.IsAsciiDigit)) continue;
            var rateCell = ws.Cell(r, rateCol);
            decimal? rate = rateCell.Value.IsNumber ? (decimal)rateCell.Value.GetNumber() : null;
            var rateText = Text(rateCell);
            var note = Text(ws.Cell(r, noteCol));
            var notes = new List<string>();
            if (rate is > 1m) notes.Add("Сума: " + rateText);
            else if (rate is null && rateText.Length > 0) notes.Add(rateText);
            if (note.Length > 0) notes.Add(note);
            codes.Add(new CodeItem
            {
                Code = code,
                Name = Text(ws.Cell(r, descCol)),
                Group = code[..3],
                Rate = rate is <= 1m ? rate : null,
                Note = notes.Count > 0 ? string.Join("; ", notes) : null,
            });
        }
        foreach (var c in codes) c.GroupName = typeNames.GetValueOrDefault(c.Group!);

        // Special value from the TAX-IMP note: "000" / "000000" where no code of the nomenclature applies.
        codes.Insert(0, new CodeItem
        {
            Code = "000000", Name = "Неприложимо — няма приложим код от номенклатурата",
            NameEn = "Not applicable — no code of the nomenclature applies", Group = "000", GroupName = "Неприложимо",
        });
        var types = codes.GroupBy(c => c.Group!).Select(g => new CodeItem { Code = g.Key, Name = (g.First().GroupName ?? g.Key).Trim() }).ToList();
        return (codes, types);
    }

    private static List<CodeItem> IbanFormats(IXLWorksheet ws)
    {
        var (hr, cols) = Header(ws, t => t.Equals("Страна", StringComparison.OrdinalIgnoreCase));
        int nameCol = Col(cols, "Страна"), lenCol = Col(cols, "Брой знаци"), fmtCol = Col(cols, "IBAN");
        var list = new List<CodeItem>();
        for (int r = hr + 1; r <= LastRow(ws); r++)
        {
            var name = Text(ws.Cell(r, nameCol));
            var fmt = Text(ws.Cell(r, fmtCol));
            if (name.Length == 0 || fmt.Length < 4 || !char.IsAsciiLetterUpper(fmt[0]) || !char.IsAsciiLetterUpper(fmt[1])) continue;
            var len = Number(ws.Cell(r, lenCol));
            var code = fmt[..2];
            if (list.Any(i => i.Code == code)) continue;
            list.Add(new CodeItem { Code = code, Name = name, Number = len is null ? null : (int)len, Note = fmt });
        }
        return list;
    }

    private static List<CodeItem> Currencies(IXLWorksheet ws)
    {
        var (hr, cols) = Header(ws, t => t.StartsWith("Азбучно", StringComparison.OrdinalIgnoreCase));
        int cc = Col(cols, "Азбучно");
        var list = new List<CodeItem>();
        for (int r = hr + 1; r <= LastRow(ws); r++)
        {
            var code = Text(ws.Cell(r, cc));
            if (code.Length != 3 || !code.All(char.IsAsciiLetterUpper)) continue;
            if (list.Any(i => i.Code == code)) continue;
            var digits = Number(ws.Cell(r, cc + 2));
            var territory = Text(ws.Cell(r, cc + 4));
            list.Add(new CodeItem
            {
                Code = code,
                Name = Text(ws.Cell(r, cc + 3)),
                Number = digits is null ? null : (int)digits,
                Note = territory.Length > 0 ? territory : null,
            });
        }
        return list;
    }

    private static (List<CodeItem> Methods, List<CodeItem> Mechanisms) Payments(IXLWorksheet ws)
    {
        var (hr, cols) = Header(ws, t => t.Contains("Payment Method", StringComparison.OrdinalIgnoreCase));
        int mc = ColContaining(cols, "Payment Method");
        int kc = ColContaining(cols, "Payment Mechanism");
        int dc = kc + 1;
        var methods = new List<CodeItem>();
        var mechs = new List<CodeItem>();
        for (int r = hr + 1; r <= LastRow(ws); r++)
        {
            var m = Text(ws.Cell(r, mc));
            var k = Text(ws.Cell(r, kc));
            if (m.Length == 0 || k.Length == 0) continue;
            var mm = Regex.Match(m, @"^(\d+)\s*[-–—]\s*(.+)$");
            var methodCode = mm.Success ? mm.Groups[1].Value.PadLeft(2, '0') : m;
            var methodName = mm.Success ? mm.Groups[2].Value.Trim() : m;
            if (!methods.Any(x => x.Code == methodCode)) methods.Add(new CodeItem { Code = methodCode, Name = methodName });
            mechs.Add(new CodeItem { Code = k, Name = Text(ws.Cell(r, dc)), Group = methodCode, GroupName = methodName });
        }
        return (methods, mechs);
    }

    private static List<CodeItem> Units(IXLWorksheet ws)
    {
        var (hr, cols) = Header(ws, t => t.Equals("Код", StringComparison.OrdinalIgnoreCase));
        int cc = Col(cols, "Код");
        int en = ColContaining(cols, "ENG");
        int bg = ColContaining(cols, "(BG)");
        var list = new List<CodeItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int r = hr + 1; r <= LastRow(ws); r++)
        {
            var code = Text(ws.Cell(r, cc));
            if (code.Length == 0 || code.Length > 9 || !seen.Add(code)) continue;
            list.Add(new CodeItem { Code = code, Name = Text(ws.Cell(r, bg)), NameEn = Text(ws.Cell(r, en)) });
        }
        return list;
    }

    /// <summary>
    /// The CN chapters (two digits) with their names, and the section (Roman numeral and name) each belongs to, from the
    /// NC8_TARIC sheet. A code's chapter is its first two digits: the sheet's chapter column agrees with that on every row
    /// (its heading column does not, see <see cref="CnSearch"/>).
    /// </summary>
    private static List<CodeItem> CnChapters(IXLWorksheet ws)
    {
        var (hr, cols) = Header(ws, t => t.Equals("Код по КН", StringComparison.OrdinalIgnoreCase));
        int cc = Col(cols, "Код по КН");
        cols.TryGetValue("РАЗДЕЛ", out var sc);
        cols.TryGetValue("РАЗДЕЛ_ИМЕ", out var sn);
        cols.TryGetValue("ГЛАВА_ИМЕ", out var chn);
        var chapters = new SortedDictionary<string, CodeItem>(StringComparer.Ordinal);
        for (int r = hr + 1; r <= LastRow(ws); r++)
        {
            var code = Text(ws.Cell(r, cc)).Replace(" ", "");
            if (code.Length == 0 || !code.All(char.IsAsciiDigit) || code.Length > 8) continue;
            var chapter = code.PadLeft(8, '0')[..2];
            if (chapters.ContainsKey(chapter)) continue;
            var section = sc > 0 ? Text(ws.Cell(r, sc)) : "";
            chapters[chapter] = new CodeItem
            {
                Code = chapter,
                Name = chn > 0 ? CnTitle(Text(ws.Cell(r, chn))) : "",
                Group = section.Length > 0 ? section : null,
                GroupName = sn > 0 && CnTitle(Text(ws.Cell(r, sn))) is { Length: > 0 } name ? name : null,
            };
        }
        return chapters.Values.ToList();
    }

    private static readonly CultureInfo Bg = CultureInfo.GetCultureInfo("bg-BG");

    /// <summary>"ГЛАВА 1 - ЖИВИ ЖИВОТНИ" → "Живи животни", "РАЗДЕЛ I - …" likewise: the sheet writes the names in capitals.</summary>
    private static string CnTitle(string text)
    {
        var t = Regex.Replace(text, @"^(РАЗДЕЛ|ГЛАВА)\s+[IVXLC\d]+\s*[-–—]\s*", "", RegexOptions.IgnoreCase).Trim();
        if (t.Length > 0 && !t.Any(char.IsLower)) t = char.ToUpper(t[0], Bg) + t[1..].ToLower(Bg);
        return t;
    }

    private static List<CodeItem> CnCodes(IXLWorksheet ws)
    {
        var (hr, cols) = Header(ws, t => t.Equals("Код по КН", StringComparison.OrdinalIgnoreCase));
        int cc = Col(cols, "Код по КН");
        int dc = Col(cols, "Описание");
        int lc = cols.FirstOrDefault(kv => kv.Key.StartsWith("Степен", StringComparison.OrdinalIgnoreCase)).Value;
        int hc = cc - 3, hn = cc - 2;
        var list = new List<CodeItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int r = hr + 1; r <= LastRow(ws); r++)
        {
            var code = Text(ws.Cell(r, cc)).Replace(" ", "");
            if (code.Length == 0 || !code.All(char.IsAsciiDigit) || code.Length > 8) continue;
            code = code.PadLeft(8, '0');
            if (!seen.Add(code)) continue;
            var level = lc > 0 ? Number(ws.Cell(r, lc)) : null;
            var heading = hc > 0 ? Text(ws.Cell(r, hc)) : "";
            var headingName = hn > 0 ? Text(ws.Cell(r, hn)) : "";
            list.Add(new CodeItem
            {
                Code = code,
                Name = Text(ws.Cell(r, dc)),
                Group = heading.Length > 0 ? heading.PadLeft(4, '0') : null,
                GroupName = headingName.Length > 0 ? headingName : null,
                Number = level is null ? null : (int)level,
            });
        }
        return list;
    }

    private static IEnumerable<FieldInfo> Fields(IXLWorksheet ws)
    {
        (int Row, Dictionary<string, int> Cols) h;
        try { h = Header(ws, t => t.StartsWith("ИД", StringComparison.OrdinalIgnoreCase)); }
        catch (InvalidDataException) { yield break; }

        int id = Col(h.Cols, "ИД");
        // Fixed layout after the ID column: Section, Subsection, Element, Description, Type, Source, Mode,
        // Syntax rules, Semantic rules, Default value, Notes, Monthly, OnDemand, Annual.
        string? section = null;
        for (int r = h.Row + 1; r <= LastRow(ws); r++)
        {
            string T(int offset) => Text(ws.Cell(r, id + offset));
            var sub = T(2);
            if (sub.Length > 0 && sub != "N/A") section = sub;
            var fid = T(0);
            if (!FieldId.IsMatch(fid)) continue;
            yield return new FieldInfo
            {
                Id = fid,
                Sheet = ws.Name.Trim(),
                Section = section,
                Element = T(3),
                DescriptionBg = NullIfNa(T(4)),
                Type = NullIfNa(T(5)),
                Mode = NullIfNa(T(7)),
                SyntaxRules = NullIfNa(T(8)),
                SemanticRules = NullIfNa(T(9)),
                DefaultValue = NullIfNa(T(10)),
                Notes = NullIfNa(T(11)),
                Monthly = T(12).Equals("x", StringComparison.OrdinalIgnoreCase),
                OnDemand = T(13).Equals("x", StringComparison.OrdinalIgnoreCase),
                Annual = T(14).Equals("x", StringComparison.OrdinalIgnoreCase),
            };
        }
    }

    private static string? NullIfNa(string s) => s.Length == 0 || s.Equals("N/A", StringComparison.OrdinalIgnoreCase) ? null : s;
}
