using System.Reflection;
using System.Xml;
using System.Xml.Schema;

namespace SaftTransform.Core.Xml;

public sealed record SchemaError(int Line, int Column, string Message, bool IsWarning);

/// <summary>Validates XML against the official NRA XSD (embedded, schema 1.0.3).</summary>
public static class SchemaValidator
{
    private static readonly Lazy<XmlSchemaSet> Embedded = new(() => Load(null));

    /// <summary>The embedded official schema text (BG_SAFT_Schema_V_1.0.3.xsd).</summary>
    public static string EmbeddedSchemaText()
    {
        using var s = OpenEmbedded();
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    private static Stream OpenEmbedded() =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream("SaftTransform.Core.Resources.BG_SAFT_Schema.xsd")
        ?? throw new InvalidOperationException("Embedded XSD not found.");

    /// <summary>Loads a schema set: <paramref name="xsdPath"/> overrides the embedded schema (e.g. a newer NRA version).</summary>
    public static XmlSchemaSet Load(string? xsdPath)
    {
        var set = new XmlSchemaSet { XmlResolver = null };
        using var stream = xsdPath is null ? OpenEmbedded() : File.OpenRead(xsdPath);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        set.Add(XmlSchema.Read(reader, null)!);
        set.Compile();
        return set;
    }

    public static XmlSchemaSet Schemas => Embedded.Value;

    public static IReadOnlyList<SchemaError> Validate(Stream xml, XmlSchemaSet? schemas = null, int maxErrors = 1000)
    {
        var errors = new List<SchemaError>();
        var settings = new XmlReaderSettings
        {
            ValidationType = ValidationType.Schema,
            Schemas = schemas ?? Schemas,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings,
        };
        settings.ValidationEventHandler += (_, e) =>
        {
            if (errors.Count < maxErrors)
                errors.Add(new SchemaError(e.Exception?.LineNumber ?? 0, e.Exception?.LinePosition ?? 0, e.Message,
                    e.Severity == XmlSeverityType.Warning));
        };
        try
        {
            using var reader = XmlReader.Create(xml, settings);
            while (reader.Read()) { }
        }
        catch (XmlException ex)
        {
            errors.Add(new SchemaError(ex.LineNumber, ex.LinePosition, ex.Message, false));
        }
        return errors;
    }

    public static IReadOnlyList<SchemaError> Validate(byte[] xml, XmlSchemaSet? schemas = null) =>
        Validate(new MemoryStream(xml, writable: false), schemas);

    public static IReadOnlyList<SchemaError> ValidateFile(string path, XmlSchemaSet? schemas = null)
    {
        using var fs = File.OpenRead(path);
        return Validate(fs, schemas);
    }
}
