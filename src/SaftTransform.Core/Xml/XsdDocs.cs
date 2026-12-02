using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Schema;

namespace SaftTransform.Core.Xml;

/// <summary>Bulgarian and English documentation of one XSD element.</summary>
public sealed record XsdDoc(string? Bg, string? En);

/// <summary>
/// Documentation of every element in the official XSD (it carries both xml:lang="bg" and xml:lang="en"
/// texts), keyed by "Parent/Element" where Parent is the parent element name or the named complex type
/// (e.g. "InvoiceLine/ProductCode", "AddressStructure/City"). Falls back to the bare element name.
/// </summary>
public static class XsdDocs
{
    private static readonly Lazy<Dictionary<string, XsdDoc>> Map = new(Build);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant);

    public static XsdDoc? Find(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (Map.Value.TryGetValue(key, out var d)) return d;
        var element = key.Contains('/') ? key[(key.LastIndexOf('/') + 1)..] : key;
        return Map.Value.TryGetValue(element, out d) ? d : null;
    }

    /// <summary>English documentation (or Bulgarian if there is no English text).</summary>
    public static string? Get(string? key) => Find(key) is { } d ? d.En ?? d.Bg : null;

    public static string? GetBg(string? key) => Find(key)?.Bg;

    public static IReadOnlyDictionary<string, XsdDoc> All => Map.Value;

    private static Dictionary<string, XsdDoc> Build()
    {
        var map = new Dictionary<string, XsdDoc>(StringComparer.Ordinal);
        var set = SchemaValidator.Schemas;
        var visited = new HashSet<XmlSchemaComplexType>();

        foreach (XmlSchemaElement e in set.GlobalElements.Values) VisitElement(e, map, visited);
        foreach (var t in set.GlobalTypes.Values.OfType<XmlSchemaComplexType>())
            VisitType(t.Name!, t, map, visited);
        return map;
    }

    private static void VisitElement(XmlSchemaElement e, Dictionary<string, XsdDoc> map, HashSet<XmlSchemaComplexType> visited)
    {
        if (Doc(e) is { } d) map.TryAdd(e.QualifiedName.Name, d);
        if (e.ElementSchemaType is XmlSchemaComplexType ct) VisitType(e.QualifiedName.Name, ct, map, visited);
    }

    private static void VisitType(string parent, XmlSchemaComplexType ct, Dictionary<string, XsdDoc> map, HashSet<XmlSchemaComplexType> visited)
    {
        foreach (var child in Children(ct.ContentTypeParticle))
        {
            var name = child.QualifiedName.Name;
            var doc = Doc(child) ?? (child.ElementSchemaType is { } st ? Doc(st) : null);
            if (doc is not null)
            {
                map.TryAdd($"{parent}/{name}", doc);
                map.TryAdd(name, doc);
            }
            if (child.ElementSchemaType is XmlSchemaComplexType cct)
            {
                // Named types are visited once by name; anonymous ones are visited under the element name.
                if (cct.QualifiedName.IsEmpty)
                {
                    if (visited.Add(cct)) VisitType(name, cct, map, visited);
                }
                else
                {
                    if (visited.Add(cct)) VisitType(cct.QualifiedName.Name, cct, map, visited);
                    // Also expose children of named types under the element name (e.g. "BillingAddress/City").
                    foreach (var g in Children(cct.ContentTypeParticle))
                        if ((Doc(g) ?? (g.ElementSchemaType is { } gt ? Doc(gt) : null)) is { } gd)
                            map.TryAdd($"{name}/{g.QualifiedName.Name}", gd);
                }
            }
        }
    }

    private static IEnumerable<XmlSchemaElement> Children(XmlSchemaParticle? p)
    {
        switch (p)
        {
            case XmlSchemaElement e:
                yield return e;
                break;
            case XmlSchemaGroupBase g:
                foreach (var item in g.Items.OfType<XmlSchemaParticle>())
                    foreach (var c in Children(item)) yield return c;
                break;
        }
    }

    private static XsdDoc? Doc(XmlSchemaAnnotated a)
    {
        if (a.Annotation is null) return null;
        var bg = new List<string>();
        var en = new List<string>();
        var other = new List<string>();
        foreach (var item in a.Annotation.Items.OfType<XmlSchemaDocumentation>())
        {
            if (item.Markup is null) continue;
            var text = string.Join(" ", item.Markup.OfType<XmlNode>().Select(n => n.InnerText ?? "")).Trim();
            if (text.Length == 0) continue;
            text = Spaces.Replace(text, " ");
            switch (item.Language?.ToLowerInvariant())
            {
                case "bg": bg.Add(text); break;
                case "en": en.Add(text); break;
                default: other.Add(text); break;
            }
        }
        if (bg.Count == 0 && en.Count == 0 && other.Count == 0) return null;
        return new XsdDoc(
            bg.Count > 0 ? string.Join(" ", bg) : null,
            en.Count > 0 ? string.Join(" ", en) : other.Count > 0 ? string.Join(" ", other) : null);
    }
}
