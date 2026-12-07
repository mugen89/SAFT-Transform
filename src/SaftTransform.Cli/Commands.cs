using SaftTransform.Core.Building;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Signing;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Xml;

namespace SaftTransform.Cli;

internal static class Commands
{
    public static Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintHelp();
            return Task.FromResult(0);
        }
        try
        {
            return Task.FromResult(args[0].ToLowerInvariant() switch
            {
                "extract-reference" => ExtractReference(args),
                "validate-xml" => ValidateXml(args),
                "template" => Template(args),
                "import" => Import(args),
                "export" => Export(args),
                "build" => Build(args),
                "example" => Example(args),
                "sign" => Sign(args),
                "verify" => Verify(args),
                "certs" => Certs(args),
                "source-check" => SourceCheck(args),
                "source-build" => SourceBuild(args),
                "client-import" => ClientImport(args),
                _ => Unknown(args[0]),
            });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return Task.FromResult(1);
        }
    }

    private static int Unknown(string cmd)
    {
        Console.Error.WriteLine($"Unknown command '{cmd}'.");
        PrintHelp();
        return 2;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            SAF-T Transform (BG) — command line

              saft template <M|D|A> <out.xlsx>
                  Create an empty Excel template (M = monthly, D = on demand / stock, A = annual / assets).
              saft import <filled.xlsx>
                  Read a filled template and list what was found (no validation rules).
              saft build <filled.xlsx | file.xml> [out-folder] [--allow-errors] [--issues <report.xlsx>] [--lang en]
                  Prepare, validate (Step 2) and write the SAF-T XML under the NRA file name, then check it against the XSD.
              saft example <M|D|A> <out.xlsx> [--xml <out.xml>]
                  Write a filled example workbook (fictional company "Демо Търговия ЕООД") that passes all checks.
              saft export <file.xml> <out.xlsx>
                  Convert an existing SAF-T XML file to a filled Excel workbook.
              saft certs [--all]
                  List the signing certificates (QES / KEP) available in the Windows store.
              saft sign <file.xml> [--thumbprint <hex> | --pfx <file.pfx> [--password <pw>]] [--attached]
                  Sign with CAdES-BES: file.xml.p7s (detached, default) or file.xml.p7m (attached).
              saft verify <signature.p7s|.p7m> [file.xml]
                  Check a signature.
              saft validate-xml <file.xml> [schema.xsd]
                  Validate a SAF-T XML file against the official XSD (embedded 1.0.3 unless a schema is given).
              saft source-check <folder | report.xls ...> [--issues <report.xlsx>] [--lang en] [--all]
                  Read exports of the accounting software (charts of accounts, trial balance, journal, VAT ledgers),
                  check each report and the reports against each other, and list what was found.
              saft source-build <folder | report.xls ...> --month <yyyy-MM> [--db <file.db>] [--client <EIK>] [--out <folder>]
                               [--excel <out.xlsx>] [--issues <report.xlsx>] [--workbooks <folder>] [--log <file.md> [--no-mask]]
                               [--allow-errors] [--summary] [--lang en]
                  Import the exports into the client database (the client is created from --client or the chart's EIK),
                  store the suggested account and party mapping, assemble the month and build the SAF-T XML.
                  --workbooks writes the mini workbooks (accounts, parties, products, the month's invoice lines) to fill in.
                  --log writes the issue log for analysis (Markdown); names and numbers are hidden unless --no-mask.
              saft client-import <workbook.xlsx ...> --client <EIK> [--db <file.db>] [--lang en]
                  Import filled mini workbooks into the client database (the kind is recognised by the sheets).
              saft extract-reference <Structure_Definition.xlsx> [out.json.gz]
                  Extract NRA nomenclatures and field definitions from the official Appendix 2 workbook.
            """);
    }

    private static int ExtractReference(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("Path to the Structure Definition workbook is required.");
        var output = args.Length > 2 ? args[2] : ReferenceData.UserOverridePath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        var data = ReferenceDataExtractor.Extract(args[1]);
        data.Save(output);
        Console.WriteLine($"Version {data.Version} → {output}");
        foreach (var kv in data.Lists) Console.WriteLine($"  {kv.Key,-20} {kv.Value.Count,6}");
        Console.WriteLine($"  {"Fields",-20} {data.Fields.Count,6}");
        return 0;
    }

    private static ReportType ParseType(string s) => s.Trim().ToUpperInvariant() switch
    {
        "M" or "MONTHLY" => ReportType.Monthly,
        "D" or "ONDEMAND" or "ON-DEMAND" or "STOCK" => ReportType.OnDemand,
        "A" or "ANNUAL" or "ASSETS" => ReportType.Annual,
        _ => throw new ArgumentException($"Unknown report type '{s}'. Use M, D or A."),
    };

    private static int Template(string[] args)
    {
        if (args.Length < 3) throw new ArgumentException("Usage: saft template <M|D|A> <out.xlsx>");
        var type = ParseType(args[1]);
        if (Environment.GetEnvironmentVariable("SAFT_TRACE") == "1") TemplateWriter.Trace = Console.WriteLine;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        TemplateWriter.Save(type, ReferenceData.Current, args[2]);
        Console.WriteLine($"{type} template → {args[2]} ({sw.ElapsedMilliseconds} ms)");
        return 0;
    }

    private static int Import(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("Usage: saft import <filled.xlsx>");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = ExcelImporter.Import(args[1]);
        Console.WriteLine($"Report type: {result.File.ReportType} ({sw.ElapsedMilliseconds} ms)");
        foreach (var kv in result.RowCounts.Where(kv => kv.Value > 0)) Console.WriteLine($"  {kv.Key,-24} {kv.Value,7} row(s)");
        foreach (var i in result.Issues) Console.WriteLine(i);
        Console.WriteLine($"{result.Issues.ErrorCount} error(s), {result.Issues.WarningCount} warning(s), {result.Issues.InfoCount} info.");
        return result.Issues.HasErrors ? 1 : 0;
    }

    private static int Export(string[] args)
    {
        if (args.Length < 3) throw new ArgumentException("Usage: saft export <file.xml> <out.xlsx>");
        var file = SaftXmlReader.Read(args[1]);
        var notes = new SaftTransform.Core.Validation.IssueList();
        ExcelExporter.Save(file, args[2], notes: notes);
        Console.WriteLine($"{file.ReportType} file → {args[2]}");
        foreach (var n in notes) Console.WriteLine(n);
        return 0;
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static bool Flag(string[] args, string name) => args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] ValueOptions = { "--issues", "--thumbprint", "--pfx", "--password", "--lang", "--xml", "--month", "--db", "--client", "--out", "--excel", "--workbooks", "--log" };

    private static IEnumerable<string> Positional(string[] args)
    {
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                if (ValueOptions.Contains(args[i], StringComparer.OrdinalIgnoreCase)) i++;
                continue;
            }
            yield return args[i];
        }
    }

    private static int Example(string[] args)
    {
        var pos = Positional(args).ToList();
        if (pos.Count < 2) throw new ArgumentException("Usage: saft example <M|D|A> <out.xlsx> [--xml <out.xml>]");
        var type = ParseType(pos[0]);
        var notes = new IssueList();
        ExcelExporter.Save(DemoData.Create(type), pos[1], notes: notes);
        Console.WriteLine($"Example {type.DisplayEn()} workbook -> {pos[1]}");
        foreach (var n in notes) Console.WriteLine(n);
        if (Option(args, "--xml") is { } xml)
        {
            var r = ReportBuilder.Build(DemoData.Create(type));
            if (r.Xml is null) { Console.WriteLine("The example has errors - no XML written."); return 1; }
            File.WriteAllBytes(xml, r.Xml);
            Console.WriteLine($"Example XML -> {xml} (XSD {(r.XsdValid ? "valid" : "INVALID")})");
        }
        return 0;
    }

    private static int Build(string[] args)
    {
        var pos = Positional(args).ToList();
        if (pos.Count < 1) throw new ArgumentException("Usage: saft build <filled.xlsx | file.xml> [out-folder] [--allow-errors] [--issues <report.xlsx>]");
        var bg = !string.Equals(Option(args, "--lang"), "en", StringComparison.OrdinalIgnoreCase);
        var input = pos[0];
        var folder = pos.Count > 1 ? pos[1] : Path.GetDirectoryName(Path.GetFullPath(input))!;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var loaded = ReportBuilder.Load(input);
        var result = ReportBuilder.Build(loaded.File, new BuildOptions { AllowErrors = Flag(args, "--allow-errors") }, earlierIssues: loaded.Issues);
        Console.WriteLine($"{loaded.File.ReportType.DisplayEn()} report, {sw.ElapsedMilliseconds} ms");
        foreach (var i in result.Issues.OrderBy(i => i.Severity)) Console.WriteLine(Line(i, bg));
        Console.WriteLine($"{result.Issues.ErrorCount} error(s), {result.Issues.WarningCount} warning(s), {result.Issues.InfoCount} info.");
        if (Option(args, "--issues") is { } report)
        {
            ExcelExporter.SaveIssues(result.Issues, report);
            Console.WriteLine($"Issues -> {report}");
        }
        if (result.Xml is null)
        {
            Console.WriteLine("No XML written: fix the errors (or use --allow-errors).");
            return 1;
        }
        var path = ReportBuilder.Save(result, folder);
        Console.WriteLine($"XML -> {path} ({result.Xml.Length:N0} bytes), XSD {(result.XsdValid ? "valid" : "INVALID")}");
        return result.Success ? 0 : 1;
    }

    private static int SourceCheck(string[] args)
    {
        var pos = Positional(args).ToList();
        if (pos.Count < 1) throw new ArgumentException("Usage: saft source-check <folder | report.xls ...> [--issues <report.xlsx>] [--lang en] [--all]");
        var bg = !string.Equals(Option(args, "--lang"), "en", StringComparison.OrdinalIgnoreCase);
        var files = pos.SelectMany(p => Directory.Exists(p) ? SaftTransform.Core.Sources.SoftwareA.SourceSet.FilesIn(p) : new[] { p }).ToList();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var set = SaftTransform.Core.Sources.SoftwareA.SourceSet.Load(files);
        Console.WriteLine($"{files.Count} file(s), {sw.ElapsedMilliseconds} ms");
        foreach (var f in set.Files)
            Console.WriteLine($"  {f.Kind,-15} {f.FileName,-45} {f.Records,6} records  {f.Period,-25} {f.Errors} error(s), {f.Warnings} warning(s)");
        Console.WriteLine($"  Journal: {set.Articles.Count} articles, {set.JournalLines.Count()} lines; months: {string.Join(", ", set.Months().Select(m => $"{m.Month:00}.{m.Year}"))}");
        var shown = set.Issues.Where(i => Flag(args, "--all") || i.Severity != Severity.Info || i.Code.EndsWith("-OK", StringComparison.Ordinal)).OrderBy(i => i.Severity).ToList();
        foreach (var i in shown) Console.WriteLine(Line(i, bg));
        Console.WriteLine($"{set.Issues.ErrorCount} error(s), {set.Issues.WarningCount} warning(s), {set.Issues.InfoCount} info.");
        if (Option(args, "--issues") is { } report)
        {
            ExcelExporter.SaveIssues(set.Issues, report);
            Console.WriteLine($"Issues -> {report}");
        }
        return set.Issues.HasErrors ? 1 : 0;
    }

    private static int SourceBuild(string[] args)
    {
        var pos = Positional(args).ToList();
        const string usage = "Usage: saft source-build <folder | report.xls ...> --month <yyyy-MM> [--db <file.db>] [--client <EIK>] [--out <folder>] [--excel <out.xlsx>] [--issues <report.xlsx>] [--workbooks <folder>] [--log <file.md> [--no-mask]] [--allow-errors] [--summary] [--lang en]";
        if (pos.Count < 1 || Option(args, "--month") is not { } monthText ||
            !DateOnly.TryParseExact(monthText + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var month))
            throw new ArgumentException(usage);
        var bg = !string.Equals(Option(args, "--lang"), "en", StringComparison.OrdinalIgnoreCase);
        var files = pos.SelectMany(p => Directory.Exists(p) ? SourceSet.FilesIn(p) : new[] { p }).ToList();
        var set = SourceSet.Load(files);
        var db = OpenDb(args);

        var (client, created) = SourceWorkflow.FindOrCreateClient(db, set, Option(args, "--client"));
        if (created) Console.WriteLine($"Client created: id {client.Id}, EIK {client.Eik}");
        var imported = SourceWorkflow.Import(db, client, set, ReferenceData.Current, created);
        var learned = imported.Learned;
        Console.WriteLine($"Learned: {learned.NewAccounts} account(s), {learned.NewParties} new part(y/ies), {learned.UpdatedParties} updated, {learned.NewKeys} key(s); IBANs in the reports: {learned.Ibans.Count}" +
                          (imported.IbansAdded.Count > 0 ? $" ({imported.IbansAdded.Count} put into the empty header)" : ""));

        var built = SourceWorkflow.BuildMonth(db, client.Id, set, month.Year, month.Month, new BuildOptions { AllowErrors = Flag(args, "--allow-errors") });
        var assembled = built.Assembled;
        var result = built.Build;
        Console.WriteLine($"{month:MM.yyyy}: {assembled.Transactions} transactions / {assembled.Lines} lines ({assembled.SkippedZeroLines} zero lines left out), " +
                          $"{assembled.Accounts} accounts, {assembled.Customers} customers, {assembled.Suppliers} suppliers, {assembled.SalesInvoices} sales / {assembled.PurchaseInvoices} purchase invoices, " +
                          $"{assembled.Payments} payments, {assembled.Products} products");
        if (Flag(args, "--summary"))
        {
            foreach (var g in result.Issues.GroupBy(i => (i.Severity, i.Code)).OrderBy(g => g.Key.Severity).ThenByDescending(g => g.Count()))
                Console.WriteLine($"{g.Key.Severity.ToString().ToUpperInvariant(),-7} {g.Key.Code,-16} x{g.Count(),-5} {g.First().Message(bg)}");
        }
        else foreach (var i in result.Issues.OrderBy(i => i.Severity)) Console.WriteLine(Line(i, bg));
        Console.WriteLine($"{result.Issues.ErrorCount} error(s), {result.Issues.WarningCount} warning(s), {result.Issues.InfoCount} info.");
        if (Option(args, "--issues") is { } report)
        {
            ExcelExporter.SaveIssues(result.Issues, report);
            Console.WriteLine($"Issues -> {report}");
        }
        if (Option(args, "--excel") is { } excel)
        {
            ExcelExporter.Save(assembled.File, excel);
            Console.WriteLine($"Workbook -> {excel}");
        }
        if (Option(args, "--workbooks") is { } workbooks)
            foreach (var path in SourceWorkflow.ExportWorkbooks(db, client.Id, built, workbooks))
                Console.WriteLine($"Mini workbook -> {path}");
        if (Option(args, "--log") is { } log)
        {
            var mask = !Flag(args, "--no-mask");
            var text = IssueLog.Write(built, new IssueLogOptions { Mask = mask, Bulgarian = bg, Registry = db.RegistryMatches(client.Id, allowWeak: true) });
            File.WriteAllText(log, text, new System.Text.UTF8Encoding(false));
            Console.WriteLine($"Issue log -> {log}" + (mask ? " (names and numbers hidden)" : ""));
        }
        if (result.Xml is null)
        {
            Console.WriteLine("No XML written: fix the errors (or use --allow-errors).");
            return 1;
        }
        var folder = Option(args, "--out") ?? Path.GetDirectoryName(Path.GetFullPath(files[0]))!;
        var xmlPath = ReportBuilder.Save(result, folder);
        Console.WriteLine($"XML -> {xmlPath} ({result.Xml.Length:N0} bytes), XSD {(result.XsdValid ? "valid" : "INVALID")}");
        return result.Success ? 0 : 1;
    }

    private static ClientDb OpenDb(string[] args)
    {
        var db = Option(args, "--db") is { } dbPath ? new ClientDb(dbPath) : ClientDb.OpenDefault();
        Console.WriteLine($"Database: {db.Path}{(db.IsPortable ? "" : " (user profile: the program folder is read-only)")}");
        return db;
    }

    private static int ClientImport(string[] args)
    {
        var pos = Positional(args).ToList();
        const string usage = "Usage: saft client-import <workbook.xlsx ...> --client <EIK> [--db <file.db>] [--lang en]";
        if (pos.Count < 1 || Option(args, "--client") is not { } eik) throw new ArgumentException(usage);
        var bg = !string.Equals(Option(args, "--lang"), "en", StringComparison.OrdinalIgnoreCase);
        var db = OpenDb(args);
        var client = db.Clients().FirstOrDefault(c => c.Eik == eik.Trim()) ?? throw new ArgumentException($"No client with EIK {eik} in {db.Path}.");
        var errors = 0;
        foreach (var path in pos)
        {
            var (kind, result) = ClientWorkbooks.Import(path, db, client.Id, ReferenceData.Current);
            Console.WriteLine($"{Path.GetFileName(path)} ({kind}): {result}");
            foreach (var i in result.Issues.OrderBy(i => i.Severity)) Console.WriteLine("  " + Line(i, bg));
            errors += result.Issues.ErrorCount;
        }
        return errors == 0 ? 0 : 1;
    }

    private static string Line(Issue i, bool bg)
    {
        var sev = i.Severity switch { Severity.Error => "ERROR  ", Severity.Warning => "WARNING", _ => "INFO   " };
        var loc = i.Location;
        return $"{sev} {i.Code,-16} {(string.IsNullOrEmpty(loc) ? "" : loc + "  ")}{i.Message(bg)}";
    }

    private static int Certs(string[] args)
    {
        var list = Certificates.List(includeExpired: Flag(args, "--all"));
        if (list.Count == 0) Console.WriteLine(@"No signing certificates with a private key were found in CurrentUser\My.");
        foreach (var c in list)
            Console.WriteLine($"{c.Thumbprint}  {(c.IsQualified ? "QES " : "    ")}{(c.IsValidNow ? "" : "[expired] ")}{c.Name} - {c.Issuer}, valid to {c.NotAfter:dd.MM.yyyy}");
        return 0;
    }

    private static int Sign(string[] args)
    {
        var pos = Positional(args).ToList();
        if (pos.Count < 1) throw new ArgumentException("Usage: saft sign <file.xml> [--thumbprint <hex> | --pfx <file.pfx> [--password <pw>]] [--attached]");
        System.Security.Cryptography.X509Certificates.X509Certificate2 cert;
        if (Option(args, "--pfx") is { } pfx) cert = Certificates.LoadPfx(pfx, Option(args, "--password"));
        else if (Option(args, "--thumbprint") is { } tp) cert = Certificates.Open(tp);
        else
        {
            var list = Certificates.List();
            if (list.Count != 1) throw new ArgumentException(list.Count == 0
                ? "No signing certificate found. Insert the card/token or use --pfx."
                : "Several certificates found - choose one with --thumbprint (see: saft certs).");
            cert = Certificates.Open(list[0].Thumbprint);
        }
        using (cert)
        {
            var format = Flag(args, "--attached") ? SignatureFormat.Attached : SignatureFormat.Detached;
            var output = CadesSigner.SignFile(pos[0], cert, format);
            Console.WriteLine($"Signed by {cert.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false)} -> {output}");
        }
        return 0;
    }

    private static int Verify(string[] args)
    {
        var pos = Positional(args).ToList();
        if (pos.Count < 1) throw new ArgumentException("Usage: saft verify <signature.p7s|.p7m> [file.xml]");
        var r = CadesSigner.VerifyFile(pos[0], pos.Count > 1 ? pos[1] : null);
        Console.WriteLine(r.IsValid ? "Signature: VALID" : "Signature: INVALID");
        Console.WriteLine($"  Signer:  {r.Signer} (issuer {r.Issuer})");
        Console.WriteLine($"  Signed:  {r.SigningTimeUtc?.ToLocalTime():dd.MM.yyyy HH:mm:ss}   certificate valid to {r.CertificateNotAfter:dd.MM.yyyy}");
        Console.WriteLine($"  Chain trusted: {(r.ChainTrusted is null ? "not checked" : r.ChainTrusted.Value ? "yes" : "no")}   signing-certificate-v2: {(r.HasSigningCertificateV2 ? "yes" : "no")}");
        if (r.ProblemEn is not null) Console.WriteLine("  " + r.ProblemEn);
        return r.IsValid ? 0 : 1;
    }

    private static int ValidateXml(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("Path to the XML file is required.");
        var schemas = args.Length > 2 ? SchemaValidator.Load(args[2]) : null;
        var errors = SchemaValidator.ValidateFile(args[1], schemas);
        foreach (var e in errors) Console.WriteLine($"{(e.IsWarning ? "WARN " : "ERROR")} {e.Line}:{e.Column} {e.Message}");
        Console.WriteLine(errors.Count == 0 ? "Valid against the XSD." : $"{errors.Count} problem(s).");
        return errors.Any(e => !e.IsWarning) ? 1 : 0;
    }
}
