using System.Text;
using ClosedXML.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Xml;
using L = SaftTransform.Core.Excel.ExcelLayout;

namespace SaftTransform.Core.Excel;

/// <summary>Rows to write into a sheet: technical column key → value (string, decimal, long, DateOnly, TimeOnly).</summary>
public sealed class SheetRows
{
    public List<Dictionary<string, object?>> Rows { get; } = new();

    public Dictionary<string, object?> Add()
    {
        var r = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        Rows.Add(r);
        return r;
    }
}

public sealed class TemplateOptions
{
    /// <summary>Values for the Header ("Фирма") form, by field key.</summary>
    public Dictionary<string, object?> HeaderValues { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Data rows per sheet key (used by the exporter).</summary>
    public Dictionary<string, SheetRows> Data { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Write the nomenclature sheet (needed for dropdowns).</summary>
    public bool IncludeLists { get; set; } = true;
    public string? GeneratedBy { get; set; }
}

/// <summary>Creates the bilingual Excel template (and filled workbooks for export) from <see cref="Catalog"/>.</summary>
public static class TemplateWriter
{
    private static readonly XLColor Navy = XLColor.FromHtml("#1F3A5F");
    private static readonly XLColor Required = XLColor.FromHtml("#F8CBAD");
    private static readonly XLColor Conditional = XLColor.FromHtml("#FFE699");
    private static readonly XLColor Optional = XLColor.FromHtml("#DDEBF7");
    private static readonly XLColor Auto = XLColor.FromHtml("#C6E0B4");
    private static readonly XLColor LightGray = XLColor.FromHtml("#F2F2F2");
    private static readonly XLColor MidGray = XLColor.FromHtml("#808080");
    private static readonly XLColor Section = XLColor.FromHtml("#D6DCE4");

    public static XLColor NeedColor(Need n) => n switch
    {
        Need.Required => Required,
        Need.Conditional => Conditional,
        Need.Auto => Auto,
        _ => Optional,
    };

    public static string NeedBg(Need n) => n switch
    {
        Need.Required => "Задължително",
        Need.Conditional => "Условно",
        Need.Auto => "Автоматично, ако е празно",
        _ => "Незадължително",
    };

    public static string NeedEn(Need n) => n switch
    {
        Need.Required => "Required",
        Need.Conditional => "Conditional",
        Need.Auto => "Auto-filled if empty",
        _ => "Optional",
    };

    public static string TypeText(ColumnDef c, bool bg) => c.Type switch
    {
        ColType.Date => bg ? "Дата (дд.мм.гггг)" : "Date (dd.mm.yyyy)",
        ColType.Time => bg ? "Час (чч:мм:сс)" : "Time (hh:mm:ss)",
        ColType.Money => bg ? "Сума, до 2 знака след запетаята" : "Amount, max 2 decimals",
        ColType.Quantity => bg ? "Количество, до 6 знака" : "Quantity, max 6 decimals",
        ColType.Rate => bg ? "Курс, до 4 знака" : "Exchange rate, max 4 decimals",
        ColType.Percent => bg ? "Процент (напр. 20)" : "Percentage (e.g. 20)",
        ColType.Decimal => bg ? "Число" : "Number",
        ColType.Integer => bg ? "Цяло число" : "Whole number",
        ColType.Code => (bg ? "Код" : "Code") + (c.MaxLength > 0 ? $" (≤{c.MaxLength})" : ""),
        _ => (bg ? "Текст" : "Text") + (c.MaxLength > 0 ? $" (≤{c.MaxLength})" : ""),
    };

    public static XLWorkbook Create(ReportType type, ReferenceData reference, TemplateOptions? options = null)
    {
        options ??= new TemplateOptions();
        var wb = new XLWorkbook();
        wb.Properties.Title = $"SAF-T {type.DisplayBg()} / {type.DisplayEn()}";
        wb.Properties.Subject = "Bulgarian SAF-T (NRA) schema 1.0.3";
        wb.Properties.Author = options.GeneratedBy ?? "SAF-T Transform";
        wb.CustomProperties.Add(L.ReportTypeProperty, type.HeaderComment());
        wb.CustomProperties.Add(L.TemplateVersionProperty, L.TemplateVersion);

        var lists = Catalog.AllLists(reference);
        var sheets = Catalog.For(type).ToList();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var instructions = wb.Worksheets.Add(L.InstructionsSheetName);
        var listsWs = options.IncludeLists ? wb.Worksheets.Add(L.ListsSheetName) : null;
        var listRanges = listsWs is null ? new Dictionary<string, IXLRange>() : WriteLists(listsWs, lists, sheets);
        Trace?.Invoke($"lists {sw.ElapsedMilliseconds} ms");

        var position = 2;
        foreach (var def in sheets)
        {
            var ws = wb.Worksheets.Add(def.Name, position++);
            if (def.Kind == SheetKind.Form) WriteForm(ws, def, type, listRanges, options.HeaderValues);
            else WriteTable(ws, def, listRanges, options.Data.GetValueOrDefault(def.Key));
            Trace?.Invoke($"sheet {def.Key} {sw.ElapsedMilliseconds} ms");
        }

        var fields = wb.Worksheets.Add(L.FieldsSheetName, position++);
        WriteFieldDictionary(fields, sheets, reference);
        Trace?.Invoke($"fields {sw.ElapsedMilliseconds} ms");
        WriteInstructions(instructions, type, sheets, reference);
        Trace?.Invoke($"instructions {sw.ElapsedMilliseconds} ms");
        if (listsWs is not null) listsWs.Position = wb.Worksheets.Count;

        instructions.SetTabActive();
        return wb;
    }

    /// <summary>Optional progress/timing callback (diagnostics).</summary>
    public static Action<string>? Trace { get; set; }

    public static void Save(ReportType type, ReferenceData reference, string path, TemplateOptions? options = null)
    {
        using var wb = Create(type, reference, options);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        wb.SaveAs(path);
        Trace?.Invoke($"save {sw.ElapsedMilliseconds} ms");
    }

    // ------------------------------------------------------------------ lists

    private static Dictionary<string, IXLRange> WriteLists(IXLWorksheet ws, IReadOnlyDictionary<string, IReadOnlyList<CodeItem>> lists, List<SheetDef> sheets)
    {
        var used = sheets.SelectMany(s => s.Columns).Select(c => c.List).Where(l => l is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var ranges = new Dictionary<string, IXLRange>(StringComparer.OrdinalIgnoreCase);
        ws.SetTabColor(MidGray);
        int col = 1;
        foreach (var name in used)
        {
            if (!lists.TryGetValue(name!, out var items) || items.Count == 0) continue;
            ws.Cell(1, col).Value = name;
            ws.Cell(1, col).Style.Font.Bold = true;
            ws.Cell(1, col).Style.Fill.BackgroundColor = Section;
            var values = items.Select(L.Display).ToList();
            for (int i = 0; i < values.Count; i++) ws.Cell(i + 2, col).SetValue(values[i]);
            ws.Column(col).Width = name == ListNames.CnCodes || name == ListNames.TaxCodes || name == ListNames.Accounts ? 60 : 32;
            ranges[name!] = ws.Range(2, col, values.Count + 1, col);
            col++;
        }
        ws.SheetView.FreezeRows(1);
        return ranges;
    }

    // ------------------------------------------------------------------ table sheet

    private static void WriteTable(IXLWorksheet ws, SheetDef def, Dictionary<string, IXLRange> lists, SheetRows? data)
    {
        var cols = def.Columns;
        int last = cols.Count;
        ws.SetTabColor(def.Optional ? Optional : Navy);

        // Column-level formats are cheap. Data validations are added last: in ClosedXML every merge
        // becomes very slow once validations over the whole column exist.
        for (int c = 1; c <= last; c++)
        {
            ws.Column(c).Width = cols[c - 1].Width;
            ws.Column(c).Style.NumberFormat.Format = NumberFormat(cols[c - 1].Type);
        }


        var title = ws.Range(L.TitleRow, 1, L.TitleRow, Math.Max(last, 6)).Merge();
        title.Value = $"{def.TitleBg}  /  {def.TitleEn}";
        title.Style.Font.Bold = true;
        title.Style.Font.FontSize = 14;
        title.Style.Font.FontColor = XLColor.White;
        title.Style.Fill.BackgroundColor = Navy;
        ws.Row(L.TitleRow).Height = 24;

        var desc = ws.Range(L.DescriptionRow, 1, L.DescriptionRow, Math.Max(last, 6)).Merge();
        desc.Value = def.DescBg + "\n" + def.DescEn + (def.Optional ? "\n(Незадължителен лист / Optional sheet)" : "");
        desc.Style.Alignment.WrapText = true;
        desc.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        desc.Style.Font.FontColor = XLColor.FromHtml("#404040");
        ws.Row(L.DescriptionRow).Height = def.Optional ? 62 : 48;

        // Section band
        int start = 1;
        for (int c = 1; c <= last + 1; c++)
        {
            var sec = c <= last ? cols[c - 1].Section : "\u0000end";
            var prev = cols[start - 1].Section;
            if (c <= last && sec == prev) continue;
            if (!string.IsNullOrEmpty(prev))
            {
                var band = ws.Range(L.SectionRow, start, L.SectionRow, c - 1);
                if (c - 1 > start) band.Merge();
                band.Value = prev;
                band.Style.Fill.BackgroundColor = Section;
                band.Style.Font.Bold = true;
                band.Style.Font.FontSize = 9;
                band.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                band.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                band.Style.Border.OutsideBorderColor = XLColor.White;
            }
            start = c;
        }

        for (int c = 1; c <= last; c++)
        {
            var col = cols[c - 1];
            var bgCell = ws.Cell(L.BgLabelRow, c);
            bgCell.Value = col.Bg + (col.Need == Need.Required ? " *" : "");
            bgCell.Style.Font.Bold = true;
            bgCell.Style.Fill.BackgroundColor = NeedColor(col.Need);
            bgCell.Style.Alignment.WrapText = true;
            bgCell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            bgCell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            bgCell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#BFBFBF");
            AddComment(bgCell, col, def);

            var enCell = ws.Cell(L.EnLabelRow, c);
            enCell.Value = col.En;
            enCell.Style.Font.Italic = true;
            enCell.Style.Font.FontColor = XLColor.FromHtml("#595959");
            enCell.Style.Fill.BackgroundColor = LightGray;
            enCell.Style.Alignment.WrapText = true;

            var keyCell = ws.Cell(L.KeyRow, c);
            keyCell.Value = col.Key;
            keyCell.Style.Font.FontSize = 8;
            keyCell.Style.Font.FontColor = MidGray;
            keyCell.Style.Fill.BackgroundColor = LightGray;
            keyCell.Style.NumberFormat.Format = "@";
        }
        ws.Row(L.BgLabelRow).Height = 45;
        ws.Row(L.EnLabelRow).Height = 30;
        ws.Row(L.KeyRow).Height = 12;
        ws.SheetView.Freeze(L.KeyRow, 1);

        if (data is not null) WriteRows(ws, cols, data, L.FirstDataRow);

        for (int c = 1; c <= last; c++)
            ApplyValidation(ws.Range(L.FirstDataRow, c, XLHelper.MaxRowNumber, c), cols[c - 1], lists);
    }

    public static string NumberFormat(ColType type) => type switch
    {
        ColType.Date => "dd.mm.yyyy",
        ColType.Time => "hh:mm:ss",
        ColType.Money => "#,##0.00",
        ColType.Integer => "0",
        ColType.Text or ColType.Code => "@",
        _ => "General",
    };

    private static void ApplyValidation(IXLRange range, ColumnDef col, Dictionary<string, IXLRange> lists)
    {
        if (col.List is not null && lists.TryGetValue(col.List, out var listRange))
        {
            var dv = range.CreateDataValidation();
            dv.List(listRange, true);
            dv.IgnoreBlanks = true;
            dv.ErrorStyle = XLErrorStyle.Warning;
            dv.ShowErrorMessage = true;
            dv.ErrorTitle = "Стойност извън списъка / Value not in list";
            dv.ErrorMessage = "Изберете от списъка или въведете валиден код.\nChoose from the list or type a valid code.";
            return;
        }
        switch (col.Type)
        {
            case ColType.Date:
            {
                var dv = range.CreateDataValidation();
                dv.Date.Between(new DateTime(1900, 1, 1), new DateTime(2100, 12, 31));
                dv.IgnoreBlanks = true;
                dv.ErrorStyle = XLErrorStyle.Warning;
                dv.ShowErrorMessage = true;
                dv.ErrorTitle = "Дата / Date";
                dv.ErrorMessage = "Въведете дата във формат дд.мм.гггг.\nEnter a date as dd.mm.yyyy.";
                break;
            }
            case ColType.Text when col.MaxLength > 0:
            case ColType.Code when col.MaxLength > 0:
            {
                var dv = range.CreateDataValidation();
                dv.TextLength.EqualOrLessThan(col.MaxLength);
                dv.IgnoreBlanks = true;
                dv.ErrorStyle = XLErrorStyle.Warning;
                dv.ShowErrorMessage = true;
                dv.ErrorTitle = "Дължина / Length";
                dv.ErrorMessage = $"Максимум {col.MaxLength} знака.\nMaximum {col.MaxLength} characters.";
                break;
            }
        }
    }

    private static void AddComment(IXLCell cell, ColumnDef col, SheetDef sheet)
    {
        var text = ColumnHelp(col, ReferenceData.Current, includeOfficial: true, maxOfficial: 700);
        var comment = cell.CreateComment();

        // ClosedXML would name the Windows user as the author; the files are passed on to others.
        comment.Author = "SAF-T Transform";
        comment.AddText(text);
        comment.Style.Size.SetWidth(60);
        comment.Style.Size.SetHeight(Math.Clamp(text.Length / 9, 12, 60));
    }

    /// <summary>Bilingual help text for a column: rule, format, NRA description and XSD documentation.</summary>
    public static string ColumnHelp(ColumnDef col, ReferenceData reference, bool includeOfficial, int maxOfficial = 1200)
    {
        var sb = new StringBuilder();
        sb.Append(col.Bg).Append(" / ").Append(col.En).AppendLine();
        sb.Append(NeedBg(col.Need)).Append(" / ").Append(NeedEn(col.Need)).Append(" · ")
          .Append(TypeText(col, true)).Append(" / ").Append(TypeText(col, false)).AppendLine();
        if (col.List is not null) sb.AppendLine("Списък: изберете от падащото меню / Dropdown list.");
        if (!string.IsNullOrEmpty(col.HintBg)) sb.AppendLine().AppendLine(col.HintBg);
        if (!string.IsNullOrEmpty(col.HintEn)) sb.AppendLine(col.HintEn);
        if (includeOfficial)
        {
            var f = col.NraId is null ? null : reference.Field(col.NraId);
            if (f?.DescriptionBg is { } d) sb.AppendLine().Append("НАП: ").AppendLine(Trim(d, maxOfficial));
            if (XsdDocs.Get(col.Xsd) is { } en) sb.Append("XSD: ").AppendLine(Trim(en, maxOfficial / 2));
            if (col.NraId is not null) sb.Append("ИД / ID: ").Append(col.NraId);
        }
        return sb.ToString().TrimEnd();
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private static void WriteRows(IXLWorksheet ws, IReadOnlyList<ColumnDef> cols, SheetRows data, int firstRow)
    {
        var index = cols.Select((c, i) => (c.Key, i)).ToDictionary(x => x.Key, x => x.i + 1, StringComparer.OrdinalIgnoreCase);
        int r = firstRow;
        foreach (var row in data.Rows)
        {
            foreach (var (key, value) in row)
            {
                if (value is null || !index.TryGetValue(key, out var c)) continue;
                SetValue(ws.Cell(r, c), value);
            }
            r++;
        }
    }

    internal static void SetValue(IXLCell cell, object value)
    {
        switch (value)
        {
            case string s: cell.SetValue(s); break;
            case decimal d: cell.SetValue((double)d); break;
            case long l: cell.SetValue(l); break;
            case int i: cell.SetValue(i); break;
            case double db: cell.SetValue(db); break;
            case DateOnly d: cell.SetValue(d.ToDateTime(TimeOnly.MinValue)); break;
            case DateTime dt: cell.SetValue(dt); break;
            case TimeOnly t: cell.SetValue(t.ToTimeSpan()); break;
            case bool b: cell.SetValue(b); break;
            default: cell.SetValue(value.ToString()); break;
        }
    }

    // ------------------------------------------------------------------ form sheet (Header)

    private static void WriteForm(IXLWorksheet ws, SheetDef def, ReportType type, Dictionary<string, IXLRange> lists, Dictionary<string, object?> values)
    {
        ws.SetTabColor(Navy);
        var title = ws.Range(L.TitleRow, 1, L.TitleRow, L.FormKeyCol).Merge();
        title.Value = $"{def.TitleBg}  /  {def.TitleEn}";
        title.Style.Font.Bold = true;
        title.Style.Font.FontSize = 14;
        title.Style.Font.FontColor = XLColor.White;
        title.Style.Fill.BackgroundColor = Navy;
        ws.Row(L.TitleRow).Height = 24;

        var desc = ws.Range(L.DescriptionRow, 1, L.DescriptionRow, L.FormKeyCol).Merge();
        desc.Value = def.DescBg + "\n" + def.DescEn + "\nПопълнете колона „Стойност“. / Fill in the 'Value' column.";
        desc.Style.Alignment.WrapText = true;
        desc.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        ws.Row(L.DescriptionRow).Height = 48;

        ws.Cell(L.FormMarkerRow, L.FormValueCol).Value = L.FormValueMarker;
        ws.Cell(L.FormMarkerRow, L.FormKeyCol).Value = L.FormKeyMarker;
        ws.Row(L.FormMarkerRow).Style.Font.FontSize = 8;
        ws.Row(L.FormMarkerRow).Style.Font.FontColor = MidGray;
        ws.Row(L.FormMarkerRow).Height = 12;

        string[] heads = { "Раздел / Section", "Поле", "Field", "Стойност / Value", "Попълване / Fill", "Указания / Guidance", "Ключ / Key" };
        for (int i = 0; i < heads.Length; i++)
        {
            var h = ws.Cell(L.FormFirstFieldRow - 1, i + 1);
            h.Value = heads[i];
            h.Style.Font.Bold = true;
            h.Style.Fill.BackgroundColor = Section;
            h.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        }

        int r = L.FormFirstFieldRow;
        foreach (var col in def.Columns)
        {
            ws.Cell(r, L.FormSectionCol).Value = col.Section ?? "";
            ws.Cell(r, L.FormSectionCol).Style.Font.FontColor = MidGray;
            var bg = ws.Cell(r, L.FormBgCol);
            bg.Value = col.Bg + (col.Need == Need.Required ? " *" : "");
            bg.Style.Font.Bold = true;
            bg.Style.Fill.BackgroundColor = NeedColor(col.Need);
            AddComment(bg, col, def);
            ws.Cell(r, L.FormEnCol).Value = col.En;
            ws.Cell(r, L.FormEnCol).Style.Font.Italic = true;

            var v = ws.Cell(r, L.FormValueCol);
            v.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            v.Style.Border.OutsideBorderColor = XLColor.FromHtml("#8EA9DB");
            v.Style.Fill.BackgroundColor = XLColor.White;
            v.Style.NumberFormat.Format = NumberFormat(col.Type);
            ApplyValidation(ws.Range(r, L.FormValueCol, r, L.FormValueCol), col, lists);

            object? value = values.GetValueOrDefault(col.Key);
            if (value is null && col.Key == "HeaderComment") value = type.HeaderComment();
            if (value is null && col.Default is not null && col.Need is Need.Auto or Need.Required) value = col.Default;
            if (value is string s && col.List is not null && lists.ContainsKey(col.List))
            {
                var item = Catalog.AllLists(ReferenceData.Current).GetValueOrDefault(col.List)?.FirstOrDefault(i => i.Code == s);
                if (item is not null) value = L.Display(item);
            }
            if (value is not null) SetValue(v, value);

            ws.Cell(r, L.FormNeedCol).Value = NeedBg(col.Need) + " / " + NeedEn(col.Need);
            ws.Cell(r, L.FormNeedCol).Style.Font.FontSize = 9;
            var hint = string.Join("\n", new[] { col.HintBg, col.HintEn }.Where(x => !string.IsNullOrEmpty(x)));
            ws.Cell(r, L.FormHintCol).Value = hint;
            ws.Cell(r, L.FormHintCol).Style.Alignment.WrapText = true;
            ws.Cell(r, L.FormHintCol).Style.Font.FontSize = 9;
            ws.Cell(r, L.FormKeyCol).Value = col.Key;
            ws.Cell(r, L.FormKeyCol).Style.Font.FontSize = 8;
            ws.Cell(r, L.FormKeyCol).Style.Font.FontColor = MidGray;
            r++;
        }
        ws.Column(L.FormSectionCol).Width = 16;
        ws.Column(L.FormBgCol).Width = 34;
        ws.Column(L.FormEnCol).Width = 26;
        ws.Column(L.FormValueCol).Width = 42;
        ws.Column(L.FormNeedCol).Width = 22;
        ws.Column(L.FormHintCol).Width = 70;
        ws.Column(L.FormKeyCol).Width = 20;
        ws.SheetView.FreezeRows(L.FormFirstFieldRow - 1);
    }

    // ------------------------------------------------------------------ field dictionary

    private static void WriteFieldDictionary(IXLWorksheet ws, List<SheetDef> sheets, ReferenceData reference)
    {
        ws.SetTabColor(MidGray);
        string[] heads =
        {
            "Лист / Sheet", "Колона", "Column", "Ключ / Key", "Попълване", "Fill rule", "Формат", "Format", "Списък / List",
            "ИД НАП / NRA ID", "Елемент XSD / XSD element", "Описание (НАП)", "Description (XSD)", "Указания", "Guidance",
        };
        for (int i = 0; i < heads.Length; i++)
        {
            var h = ws.Cell(1, i + 1);
            h.Value = heads[i];
            h.Style.Font.Bold = true;
            h.Style.Font.FontColor = XLColor.White;
            h.Style.Fill.BackgroundColor = Navy;
            h.Style.Alignment.WrapText = true;
        }
        int r = 2;
        foreach (var s in sheets)
            foreach (var c in s.Columns)
            {
                var f = c.NraId is null ? null : reference.Field(c.NraId);
                var official = f is null ? "" : string.Join("\n", new[] { f.DescriptionBg, f.Notes }.Where(x => !string.IsNullOrWhiteSpace(x)));
                object[] row =
                {
                    s.Name, c.Bg, c.En, c.Key, NeedBg(c.Need), NeedEn(c.Need), TypeText(c, true), TypeText(c, false), c.List ?? "",
                    c.NraId ?? "", c.Xsd ?? "", Trim(official, 1500), XsdDocs.Get(c.Xsd) ?? "", c.HintBg ?? "", c.HintEn ?? "",
                };
                for (int i = 0; i < row.Length; i++) ws.Cell(r, i + 1).SetValue(row[i]?.ToString() ?? "");
                ws.Cell(r, 5).Style.Fill.BackgroundColor = NeedColor(c.Need);
                ws.Cell(r, 6).Style.Fill.BackgroundColor = NeedColor(c.Need);
                r++;
            }
        double[] widths = { 20, 30, 28, 22, 14, 14, 18, 18, 16, 10, 34, 70, 60, 50, 50 };
        for (int i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
        ws.Range(2, 12, r, 15).Style.Alignment.WrapText = true;
        ws.Range(1, 1, r - 1, heads.Length).SetAutoFilter();
        ws.SheetView.Freeze(1, 3);
    }

    // ------------------------------------------------------------------ instructions

    private static void WriteInstructions(IXLWorksheet ws, ReportType type, List<SheetDef> sheets, ReferenceData reference)
    {
        ws.SetTabColor(XLColor.FromHtml("#2E75B6"));
        ws.Column(1).Width = 3;
        ws.Column(2).Width = 30;
        ws.Column(3).Width = 62;
        ws.Column(4).Width = 62;
        ws.Column(5).Width = 16;
        int r = 1;

        void Title(string text, int size = 16)
        {
            var c = ws.Range(r, 2, r, 5).Merge();
            c.Value = text;
            c.Style.Font.Bold = true;
            c.Style.Font.FontSize = size;
            c.Style.Font.FontColor = size >= 16 ? XLColor.White : Navy;
            if (size >= 16) c.Style.Fill.BackgroundColor = Navy;
            ws.Row(r).Height = size >= 16 ? 30 : 20;
            r++;
        }

        void Para(string bg, string en)
        {
            ws.Cell(r, 2).Value = "";
            ws.Cell(r, 3).Value = bg;
            ws.Cell(r, 4).Value = en;
            ws.Range(r, 3, r, 4).Style.Alignment.WrapText = true;
            ws.Range(r, 3, r, 4).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            ws.Cell(r, 4).Style.Font.FontColor = XLColor.FromHtml("#404040");
            ws.Row(r).Height = Math.Max(15, Math.Max(bg.Length, en.Length) / 58 * 15 + 15);
            r++;
        }

        Title($"SAF-T — {type.DisplayBg()} файл  /  {type.DisplayEn()} file");
        ws.Cell(r, 3).Value = $"XSD 1.0.3 · Номенклатури / Nomenclatures: {reference.Source} · Създаден / Created: {DateTime.Now:dd.MM.yyyy HH:mm}";
        ws.Cell(r, 3).Style.Font.FontColor = MidGray;
        r += 2;

        Title("Как се попълва / How to fill in", 12);
        Para("1. Попълнете лист „Фирма“ (период, ЕИК, адрес, група) и „Банкови сметки“.",
             "1. Fill in the 'Фирма' sheet (period, EIK, address, group) and the bank accounts sheet.");
        Para("2. Попълнете листовете с данни. Всеки ред е един запис; не изтривайте и не променяйте редове 1–6 (заглавия и технически ключове).",
             "2. Fill in the data sheets. Each row is one record; do not delete or change rows 1–6 (titles and technical keys).");
        Para("3. Кодовете се избират от падащите списъци („код — описание“). Може да въведете и само кода.",
             "3. Choose codes from the dropdowns (\"code — description\"). You may also type the code alone.");
        Para("4. Датите са във формат дд.мм.гггг; сумите са в EUR с до 2 знака след десетичния знак. Сторно записвания се въвеждат с минус.",
             "4. Dates are dd.mm.yyyy; amounts are in EUR with up to 2 decimals. Reversals are entered as negative amounts.");
        Para("5. Задръжте мишката върху заглавие на колона, за да видите пълното описание на НАП. Лист „Полета“ съдържа описание на всички колони.",
             "5. Hover over a column header to see the full NRA description. The 'Полета' sheet describes every column.");
        Para("6. Заредете файла в приложението (Импорт и проверка). Приложението проверява данните, попълва автоматичните полета, генерира XML файла с правилното име и го подписва с КЕП.",
             "6. Load the workbook in the application (Import & validate). It checks the data, fills the automatic fields, generates the XML with the required file name and signs it with a qualified e-signature.");
        r++;

        Title("Легенда / Legend", 12);
        foreach (var n in new[] { Need.Required, Need.Conditional, Need.Auto, Need.Optional })
        {
            ws.Cell(r, 2).Value = NeedBg(n) + " / " + NeedEn(n);
            ws.Cell(r, 2).Style.Fill.BackgroundColor = NeedColor(n);
            ws.Cell(r, 3).Value = n switch
            {
                Need.Required => "Полето трябва да бъде попълнено. Отбелязано е със *.",
                Need.Conditional => "Задължително при определени условия — вижте указанието в бележката към колоната.",
                Need.Auto => "Може да остане празно — приложението го попълва по правилото в бележката.",
                _ => "Попълва се, ако има данни.",
            };
            ws.Cell(r, 4).Value = n switch
            {
                Need.Required => "Must be filled. Marked with *.",
                Need.Conditional => "Required in some cases — see the column note.",
                Need.Auto => "May stay empty — the application fills it using the rule in the note.",
                _ => "Fill in when data exists.",
            };
            r++;
        }
        r++;

        Title("Листове / Sheets", 12);
        foreach (var s in sheets)
        {
            ws.Cell(r, 2).Value = s.Name;
            ws.Cell(r, 2).Style.Font.Bold = true;
            ws.Cell(r, 2).SetHyperlink(new XLHyperlink($"'{s.Name}'!A1"));
            ws.Cell(r, 3).Value = s.TitleBg + ". " + s.DescBg;
            ws.Cell(r, 4).Value = s.TitleEn + ". " + s.DescEn;
            ws.Cell(r, 5).Value = s.Optional ? "Незадължителен / Optional" : "Задължителен / Required";
            ws.Range(r, 3, r, 5).Style.Alignment.WrapText = true;
            ws.Range(r, 2, r, 5).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            ws.Row(r).Height = Math.Max(30, (s.DescBg.Length + s.TitleBg.Length) / 55 * 15 + 15);
            r++;
        }
        r++;

        Title("Идентификатори на контрагенти / Party identifiers", 12);
        foreach (var (bg, en) in new[]
        {
            ("10 + ЕИК — българско юридическо лице (без BG), напр. 10123456789", "10 + EIK — Bulgarian entity (no BG), e.g. 10123456789"),
            ("11 + код на държава от ЕС + ДДС номер, напр. 11DE123456789 (Гърция: EL)", "11 + EU country code + VAT number, e.g. 11DE123456789 (Greece: EL)"),
            ("12 + код на държава извън ЕС + номер, напр. 12TR123005284", "12 + non-EU country code + number, e.g. 12TR123005284"),
            ("13 + ЕГН / ЛНЧ — физическо лице", "13 + EGN / LNC — natural person"),
            ("14 + код на държава + вътрешен код; 15 + вътрешен код; 16 + служебен номер от НАП (307…)", "14 + country + internal code; 15 + internal code; 16 + NRA official number (307…)"),
            ("0 — когато редът се отнася до другия вид контрагент (напр. доставчик = 0 на ред с клиент). Без контрагент — идентификаторът на Вашата фирма (10 + ЕИК) и в двете полета.",
             "0 — when the line relates to the other party type (e.g. supplier = 0 on a customer line). With no party — your company's ID (10 + EIK) in both fields."),
        }) Para(bg, en);
        r++;

        Title("Важно / Important", 12);
        Para("Файлът трябва да е подписан с КЕП. Името на XML файла се образува автоматично: ЕИК_ММ_ГГГГ.xml (месечен), ЕИК_ГГГГ.xml (годишен), ЕИК_ДД_ММ_ГГГГ_ДД_ММ_ГГГГ.xml (при поискване).",
             "The file must be signed with a qualified e-signature. The XML file name is created automatically: EIK_MM_YYYY.xml (monthly), EIK_YYYY.xml (annual), EIK_DD_MM_YYYY_DD_MM_YYYY.xml (on demand).");
        Para("Празни секции (напр. месец без плащания) се подават с нулев запис по образеца на НАП — приложението го създава автоматично.",
             "Empty sections (e.g. a month without payments) are reported with a zero record following the NRA template — the application creates it automatically.");
        Para("Официална информация: https://nra.bg/wps/portal/nra/proekti/sistema-za-schetovodno-otchitane",
             "Official information: https://nra.bg/wps/portal/nra/proekti/sistema-za-schetovodno-otchitane");
    }
}
