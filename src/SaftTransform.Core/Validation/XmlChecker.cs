using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Schema;
using SaftTransform.Core.Building;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Xml;

namespace SaftTransform.Core.Validation;

/// <summary>
/// Final check of the generated XML: validation against the XSD plus mandatory elements left empty
/// (the XSD accepts empty text). Every problem is traced back to the record it comes from (sheet row
/// or XML line of the source) and, when possible, to the exact cell, with a Bulgarian explanation.
/// </summary>
public static class XmlChecker
{
    /// <summary>Elements that NRA fills with a single space when not applicable (see the annual sample).</summary>
    private static readonly HashSet<string> SpaceAllowed = new(StringComparer.Ordinal) { "ExtraordinaryDepreciationMethod" };

    public static IReadOnlyList<SchemaError> Check(AuditFile f, byte[] xml, IssueList issues, XmlSchemaSet? schemas = null, int maxIssues = 300)
    {
        var records = new RecordQueues(f);
        var errors = new List<SchemaError>();
        var stack = new List<Frame>();
        // Problems the validator already reported for the same record and field are not repeated.
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in issues.Where(i => i.Severity == Severity.Error && i.Field is not null))
        {
            existing.Add(Key(i.Sheet, i.Row, i.Field));
            existing.Add(Key(i.Sheet, i.Row, ElementOf(i.Field!)));
            if (i.Code is "TAX-EMPTY" or "TAX-000" or "TAX-CODE" or "TAX-PAIR")
            {
                existing.Add(Key(i.Sheet, i.Row, "TaxType"));
                existing.Add(Key(i.Sheet, i.Row, "TaxCode"));
            }
        }
        int reported = 0, suppressed = 0;

        var settings = new XmlReaderSettings
        {
            ValidationType = ValidationType.Schema,
            Schemas = schemas ?? SchemaValidator.Schemas,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings,
        };

        void Report(Severity severity, string code, string bg, string en, int line, int column, string? element, bool isSchemaError)
        {
            var (src, sheetKey, key) = Locate(f, stack, records);
            var location = src is null ? $"XML!{line}" : f.Layout?.Cell(src, key) ?? src;
            if (isSchemaError) errors.Add(new SchemaError(line, column, en, severity == Severity.Warning));
            var (sheet, row, _) = IssueList.ParseRef(location);
            if ((key is not null && existing.Contains(Key(sheet, row, key))) || (element is not null && existing.Contains(Key(sheet, row, element)))) return;
            if (reported >= maxIssues) { suppressed++; return; }
            reported++;
            var label = sheetKey is not null && key is not null ? Catalog.Get(sheetKey).Column(key) : null;
            var fieldBg = label?.Bg ?? element;
            var fieldEn = label?.En ?? element;
            issues.Add(severity, code, fieldBg is null ? bg : $"„{fieldBg}“: {bg}", fieldEn is null ? en : $"'{fieldEn}': {en}", location, key ?? element);
            if (key is not null) existing.Add(Key(sheet, row, key));
        }

        settings.ValidationEventHandler += (sender, e) =>
        {
            var line = e.Exception?.LineNumber ?? 0;
            var col = e.Exception?.LinePosition ?? 0;
            var (bg, element) = Translate(e.Message);
            Report(e.Severity == XmlSeverityType.Warning ? Severity.Warning : Severity.Error, "XSD", bg, e.Message, line, col, element, true);
        };

        try
        {
            using var reader = XmlReader.Create(new MemoryStream(xml, writable: false), settings);
            var info = (IXmlLineInfo)reader;
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                    {
                        var parent = stack.Count > 0 ? stack[^1].Name : null;
                        var frame = new Frame(reader.LocalName, records.Next(reader.LocalName, parent, stack), MandatoryText(reader.SchemaInfo), info.LineNumber);
                        if (reader.IsEmptyElement)
                        {
                            stack.Add(frame);
                            CheckEmpty(frame, "");
                            stack.RemoveAt(stack.Count - 1);
                        }
                        else stack.Add(frame);
                        break;
                    }
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        if (stack.Count > 0) stack[^1].Text.Append(reader.Value);
                        break;
                    case XmlNodeType.EndElement:
                        if (stack.Count > 0)
                        {
                            CheckEmpty(stack[^1], stack[^1].Text.ToString());
                            stack.RemoveAt(stack.Count - 1);
                        }
                        break;
                }
            }
        }
        catch (XmlException ex)
        {
            errors.Add(new SchemaError(ex.LineNumber, ex.LinePosition, ex.Message, false));
            issues.Error("XML", $"Файлът не е валиден XML: {ex.Message}", $"The file is not well-formed XML: {ex.Message}", $"XML!{ex.LineNumber}");
        }

        if (suppressed > 0)
            issues.Error("XSD", $"… и още {suppressed} грешки спрямо XSD схемата.", $"… and {suppressed} more XSD errors.");
        return errors;

        void CheckEmpty(Frame frame, string text)
        {
            if (!frame.MandatoryText || !string.IsNullOrWhiteSpace(text)) return;
            if (text.Length > 0 && SpaceAllowed.Contains(frame.Name)) return;
            if (stack.Any(s => ReportPreparer.IsPlaceholder(s.SourceRef))) return;
            Report(Severity.Error, "REQ", "задължителното поле е празно.", "the mandatory field is empty.", frame.Line, 0, frame.Name, false);
        }
    }

    private static string Key(string? sheet, int? row, string? field) => $"{sheet}|{row}|{field}";

    private static readonly Lazy<Dictionary<string, string>> ElementByKey = new(() =>
        Catalog.Sheets.SelectMany(s => s.Columns).Where(c => !string.IsNullOrEmpty(c.Xsd))
            .GroupBy(c => c.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Xsd!.Split('/')[^1], StringComparer.OrdinalIgnoreCase));

    /// <summary>XML element name of a column key (e.g. BillingCity → City).</summary>
    private static string ElementOf(string key) => ElementByKey.Value.TryGetValue(key, out var e) ? e : key;

    /// <summary>True for mandatory elements of a string type (they pass the XSD even when empty).</summary>
    private static bool MandatoryText(IXmlSchemaInfo? info)
    {
        if (info?.SchemaElement is not { } el || el.MinOccurs < 1) return false;
        return el.ElementSchemaType is XmlSchemaSimpleType st && st.Datatype?.TypeCode == XmlTypeCode.String;
    }

    // ------------------------------------------------------------------ record tracking

    private sealed class Frame
    {
        public Frame(string name, string? sourceRef, bool mandatoryText, int line)
        {
            Name = name;
            SourceRef = sourceRef;
            MandatoryText = mandatoryText;
            Line = line;
        }

        public string Name { get; }
        /// <summary>Set for record elements (Customer, Transaction, InvoiceLine …).</summary>
        public string? SourceRef { get; }
        public bool MandatoryText { get; }
        public int Line { get; }
        public StringBuilder Text { get; } = new();
        public bool IsRecord => SourceRef is not null;
    }

    /// <summary>Source references of the model records in the order the writer emits them.</summary>
    private sealed class RecordQueues
    {
        private readonly Dictionary<string, Queue<string>> _q = new(StringComparer.Ordinal);

        public RecordQueues(AuditFile f)
        {
            var m = f.MasterFiles;
            var sd = f.SourceDocuments;
            Add("Company/BankAccount", f.Header.Company.BankAccounts.Select(b => b.SourceRef));
            Add("Account", m.GeneralLedgerAccounts.Select(a => a.SourceRef));
            Add("Customer", m.Customers.Select(c => c.SourceRef));
            Add("Supplier", m.Suppliers.Select(c => c.SourceRef));
            Add("TaxCodeDetails", m.TaxTable.SelectMany(t => t.TaxCodeDetails).Select(d => d.SourceRef));
            Add("UOMTableEntry", m.UOMTable.Select(u => u.SourceRef));
            Add("AnalysisTypeTableEntry", m.AnalysisTypeTable.Select(a => a.SourceRef));
            Add("MovementTypeTableEntry", m.MovementTypeTable.Select(a => a.SourceRef));
            Add("Product", m.Products.Select(p => p.SourceRef));
            Add("PhysicalStockEntry", m.PhysicalStock.Select(p => p.SourceRef));
            Add("Owner", m.Owners.Select(o => o.SourceRef));
            Add("Asset", m.Assets.Select(a => a.SourceRef));
            Add("CorrespondingAccountReport", f.CorrespondingAccounts.Select(c => c.SourceRef));
            Add("Transaction", f.GeneralLedgerEntries.AllTransactions.Select(t => t.SourceRef));
            Add("TransactionLine", f.GeneralLedgerEntries.AllLines.Select(l => l.SourceRef));
            // The writer emits sales invoices, then payments, then purchase invoices.
            Add("Invoice", sd.SalesInvoices.Invoices.Concat(sd.PurchaseInvoices.Invoices).Select(i => i.SourceRef));
            Add("InvoiceLine", sd.SalesInvoices.Invoices.Concat(sd.PurchaseInvoices.Invoices).SelectMany(i => i.Lines).Select(l => l.SourceRef));
            Add("Payment", sd.Payments.Payments.Select(p => p.SourceRef));
            Add("PaymentLine", sd.Payments.Payments.SelectMany(p => p.Lines).Select(l => l.SourceRef));
            Add("StockMovement", sd.MovementOfGoods.StockMovements.Select(s => s.SourceRef));
            Add("StockMovementLine", sd.MovementOfGoods.StockMovements.SelectMany(s => s.Lines).Select(l => l.SourceRef));
            Add("AssetTransaction", sd.AssetTransactions.Transactions.Select(t => t.SourceRef));
        }

        private void Add(string key, IEnumerable<string?> refs) => _q[key] = new Queue<string>(refs.Select(r => r ?? ""));

        /// <summary>Source reference for a record element, "" when the record has none, null for other elements.</summary>
        public string? Next(string name, string? parent, List<Frame> stack)
        {
            var key = name switch
            {
                "BankAccount" when parent == "Company" => "Company/BankAccount",
                "Account" when parent == "GeneralLedgerAccounts" => "Account",
                "Customer" when parent == "Customers" => "Customer",
                "Supplier" when parent == "Suppliers" => "Supplier",
                "Product" when parent == "Products" => "Product",
                "Owner" when parent == "Owners" => "Owner",
                "Asset" when parent == "Assets" => "Asset",
                "Transaction" when parent == "Journal" => "Transaction",
                "Invoice" when parent is "SalesInvoices" or "PurchaseInvoices" => "Invoice",
                "TaxCodeDetails" or "UOMTableEntry" or "AnalysisTypeTableEntry" or "MovementTypeTableEntry" or "PhysicalStockEntry"
                    or "CorrespondingAccountReport" or "TransactionLine" or "InvoiceLine" or "Payment" or "PaymentLine"
                    or "StockMovement" or "StockMovementLine" or "AssetTransaction" => name,
                _ => null,
            };
            if (key is null || !_q.TryGetValue(key, out var q)) return null;
            return q.Count > 0 ? q.Dequeue() : "";
        }
    }

    /// <summary>Innermost record on the stack, its sheet, and the column key of the current element.</summary>
    private static (string? SourceRef, string? SheetKey, string? ColumnKey) Locate(AuditFile f, List<Frame> stack, RecordQueues _)
    {
        if (stack.Count == 0) return (null, null, null);
        var names = stack.Select(s => s.Name).ToList();
        var recordIndex = stack.FindLastIndex(s => s.IsRecord && s.SourceRef!.Length > 0);
        if (recordIndex < 0)
        {
            // Header fields (outside any record) belong to the company form.
            if (names.Contains("Header"))
            {
                var header = Catalog.Get("Header");
                var col = FindColumn(header, names, names.Count - 1);
                var cell = col is not null && f.Layout?.HeaderCells.TryGetValue(col.Key, out var c) == true ? c : header.Name;
                return (cell, header.Key, col?.Key);
            }
            return (null, null, null);
        }
        var src = stack[recordIndex].SourceRef!;
        var sheetName = src.Contains('!') ? src[..src.LastIndexOf('!')] : null;
        var sheet = sheetName is null ? null : Catalog.ByName(sheetName);
        if (sheet is null) return (src, null, null);
        var column = FindColumn(sheet, names, names.Count - 1);
        return (src, sheet.Key, column?.Key);
    }

    /// <summary>Column whose XSD path matches the element (or one of its ancestors, e.g. DebitAmount for DebitAmount/Amount).</summary>
    private static ColumnDef? FindColumn(SheetDef sheet, List<string> names, int index)
    {
        for (int i = index; i >= Math.Max(1, index - 3); i--)
        {
            var path = names[i - 1] + "/" + names[i];
            var exact = sheet.Columns.FirstOrDefault(c => string.Equals(c.Xsd, path, StringComparison.Ordinal));
            if (exact is not null) return exact;
        }
        var name = names[index];
        var byKey = sheet.Columns.FirstOrDefault(c => string.Equals(c.Key, name, StringComparison.Ordinal));
        if (byKey is not null) return byKey;
        return sheet.Columns.FirstOrDefault(c => c.Xsd is not null && c.Xsd.EndsWith("/" + name, StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ messages

    private static readonly Regex Quoted = new(@"'([^']*)'", RegexOptions.CultureInvariant);

    /// <summary>Element names quoted in a schema message ("ns:Name" or "Name"), without the namespace strings.</summary>
    private static List<string> QuotedNames(string text) =>
        Quoted.Matches(text).Select(m => m.Groups[1].Value)
            .Where(v => v.Length > 0 && v != SaftFormat.Namespace)
            .Select(v => v.Contains(':') ? v[(v.LastIndexOf(':') + 1)..] : v)
            .Where(v => v.Length > 0 && v.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            .ToList();

    /// <summary>Bulgarian text for the common .NET schema messages, and the element named in the message.</summary>
    internal static (string Bg, string? Element) Translate(string message)
    {
        var names = QuotedNames(message);
        var element = names.FirstOrDefault();
        string bg;
        if (message.Contains("has incomplete content", StringComparison.Ordinal))
        {
            var expected = ExpectedList(message);
            bg = expected is null ? "непълни данни — липсва задължителен елемент." : $"непълни данни — липсва „{expected}“.";
        }
        else if (message.Contains("has invalid child element", StringComparison.Ordinal))
        {
            var child = names.Count > 1 ? names[1] : "?";
            var expected = ExpectedList(message);
            bg = expected is null ? $"неочакван елемент „{child}“." : $"неочакван елемент „{child}“ — очаква се „{expected}“.";
        }
        else if (message.Contains("MaxLength", StringComparison.Ordinal)) bg = "текстът е по-дълъг от позволеното.";
        else if (message.Contains("MinLength", StringComparison.Ordinal) || message.Contains("actual length is less", StringComparison.Ordinal)) bg = "текстът е по-къс от позволеното.";
        else if (message.Contains("Length constraint", StringComparison.Ordinal) || message.Contains("actual length is not equal", StringComparison.Ordinal)) bg = "текстът трябва да е с точно определена дължина (напр. двубуквен код на държава).";
        else if (message.Contains("Pattern constraint", StringComparison.Ordinal)) bg = "стойността не отговаря на изисквания формат (напр. сметка: 3 до 5 цифри).";
        else if (message.Contains("Enumeration constraint", StringComparison.Ordinal)) bg = "стойността не е от допустимите.";
        else if (message.Contains("FractionDigits", StringComparison.Ordinal)) bg = "твърде много знаци след десетичната запетая.";
        else if (message.Contains("TotalDigits", StringComparison.Ordinal)) bg = "числото има твърде много цифри.";
        else if (message.Contains("MinInclusive", StringComparison.Ordinal) || message.Contains("MaxInclusive", StringComparison.Ordinal)) bg = "стойността е извън допустимия диапазон.";
        else if (message.Contains("not a valid Date", StringComparison.Ordinal) || message.Contains("'date'", StringComparison.Ordinal)) bg = "празна или невалидна дата.";
        else if (message.Contains("not a valid Time", StringComparison.Ordinal)) bg = "празен или невалиден час.";
        else if (message.Contains("not a valid Decimal", StringComparison.Ordinal) || message.Contains("not a valid Integer", StringComparison.Ordinal)
                 || message.Contains("Integer value", StringComparison.Ordinal) || message.Contains("decimal", StringComparison.OrdinalIgnoreCase))
            bg = "празно или невалидно число.";
        else bg = "грешка спрямо XSD схемата: " + message;
        return (bg, element);
    }

    private static string? ExpectedList(string message)
    {
        var i = message.IndexOf("List of possible elements expected:", StringComparison.Ordinal);
        if (i < 0) return null;
        var names = QuotedNames(message[i..]).Distinct().ToList();
        return names.Count == 0 ? null : string.Join(" / ", names);
    }
}
