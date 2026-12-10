using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SaftTransform.App.ViewModels;
using SaftTransform.App.ViewModels.SoftwareA;
using SaftTransform.App.Views;
using SaftTransform.App.Views.SoftwareA;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Validation;

namespace SaftTransform.App.Infrastructure;

/// <summary>
/// <c>SaftTransform.exe --screenshots &lt;folder&gt;</c>: renders every page (Bulgarian and English, light and dark)
/// with the fictional demo company to PNG files and closes. Used for the documentation and for checking the layout.
/// The client pages work on a temporary database and the synthetic reports of <see cref="SoftwareADemo"/>; the real
/// client database is never opened.
/// </summary>
public static class Screenshots
{
    public static async Task CaptureAsync(MainWindow w, string folder)
    {
        Directory.CreateDirectory(folder);
        var work = Path.Combine(Path.GetTempPath(), "SaftTransform", "screenshots");
        Directory.CreateDirectory(work);
        try
        {
            var clean = Path.Combine(work, "SAF-T_example_M.xlsx");
            ExcelExporter.Save(DemoData.Monthly(), clean);
            var broken = Path.Combine(work, "SAF-T_client_11_2026.xlsx");
            ExcelExporter.Save(WithMistakes(DemoData.Monthly()), broken);
            var pfx = Path.Combine(work, "test-signer.pfx");
            File.WriteAllBytes(pfx, TestCertificate());

            var originalClient = AppSettings.Current.LastClientId;
            var dbPath = Path.Combine(work, "clients.db");
            foreach (var f in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" }) File.Delete(f);
            ClientState.Current.UseDatabase(dbPath);
            // The demo client's files stay next to the demo database, whatever folder the settings name.
            ClientArchive.RootOverride = Path.Combine(work, "Клиенти");
            var reportsFolder = Path.Combine(work, "software-a");
            if (Directory.Exists(reportsFolder)) Directory.Delete(reportsFolder, recursive: true);
            Directory.CreateDirectory(reportsFolder);
            var reports = SoftwareADemo.Write(reportsFolder);

            var originalTheme = AppSettings.Current.Theme;
            var originalLanguage = Loc.Instance.Code;
            foreach (var lang in new[] { "bg", "en" })
            {
                Loc.Instance.SetLanguage(lang);
                await Shot(w, typeof(HomePage), folder, $"{lang}_1_home");
                await Shot(w, typeof(TemplatesPage), folder, $"{lang}_2_templates");

                var validate = (ValidatePage)w.Pages.GetService(typeof(ValidatePage))!;
                Navigator.Go(typeof(ValidatePage));
                await validate.ViewModel.CheckAsync(broken);
                validate.ViewModel.ShowInfo = true;
                await Shot(w, typeof(ValidatePage), folder, $"{lang}_3_validate_errors");

                var build = (BuildSignPage)w.Pages.GetService(typeof(BuildSignPage))!;
                Navigator.Go(typeof(BuildSignPage));
                build.ViewModel.SourcePath = clean;
                build.ViewModel.OutputFolder = work;
                await build.ViewModel.BuildCommand.ExecuteAsync(null);
                build.ViewModel.UseStore = false;
                build.ViewModel.PfxPath = pfx;
                build.ViewModel.PfxPassword = "demo";
                await build.ViewModel.SignCommand.ExecuteAsync(null);
                await Shot(w, typeof(BuildSignPage), folder, $"{lang}_4_build_sign");

                await Shot(w, typeof(ValidatePage), folder, $"{lang}_5_validate_clean");
                await Shot(w, typeof(ReferencePage), folder, $"{lang}_6_reference");
                await ReferenceCnShot(w, folder, $"{lang}_6b_reference_cn");
                await Shot(w, typeof(SettingsPage), folder, $"{lang}_7_settings");
                if (w.Pages.GetService(typeof(SettingsPage)) is SettingsPage { Content: System.Windows.Controls.ScrollViewer settingsScroll })
                {
                    // The updates section, further down the page.
                    settingsScroll.ScrollToEnd();
                    await Shot(w, typeof(SettingsPage), folder, $"{lang}_7b_settings_updates");
                    settingsScroll.ScrollToHome();
                }
                await Shot(w, typeof(HomePage), folder, $"{lang}_8_home_after");
                await GuideShot(w, folder, $"{lang}_9_guide");
                await SoftwareAAsync(w, folder, lang, reports);
            }

            Themes.Apply("Dark", w, w.WindowBackdropType);
            await Shot(w, typeof(ValidatePage), folder, "dark_validate");
            await Shot(w, typeof(BuildSignPage), folder, "dark_build_sign");
            await Shot(w, typeof(TemplatesPage), folder, "dark_templates");
            await GuideShot(w, folder, "dark_guide");
            await Shot(w, typeof(SaMonthPage), folder, "dark_sa_month");
            await SheetCheck.LinesShotAsync(w, folder, "dark_sa_month_lines_cells");
            await Shot(w, typeof(SaMappingsPage), folder, "dark_sa_mapping");
            await Shot(w, typeof(CounterpartiesPage), folder, "dark_register");
            Themes.Apply(originalTheme, w, w.WindowBackdropType);
            Loc.Instance.SetLanguage(originalLanguage);
            AppSettings.Current.LastClientId = originalClient;
            AppSettings.Current.Save();
            ClientArchive.RootOverride = null;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(folder, "error.txt"), ex.ToString());
        }
        finally
        {
            Application.Current.Shutdown();
        }
    }

    /// <summary>Accounting software A: the reports before and after the import, the client, the mapping and the monthly file.</summary>
    private static async Task SoftwareAAsync(MainWindow w, string folder, string lang, IReadOnlyList<string> reports)
    {
        // Each language starts with an empty folder of client files (the last one ended with a report swapped in).
        if (ClientArchive.RootOverride is { } kept && Directory.Exists(kept)) Directory.Delete(kept, recursive: true);
        var import = (SaImportPage)w.Pages.GetService(typeof(SaImportPage))!;
        Navigator.Go(typeof(SaImportPage));
        await import.ViewModel.LoadAsync(reports);
        await Shot(w, typeof(SaImportPage), folder, $"{lang}_10_sa_import");
        await import.ViewModel.ImportCommand.ExecuteAsync(null);
        await Shot(w, typeof(ClientsPage), folder, $"{lang}_11_clients");
        var clients = (ClientsPage)w.Pages.GetService(typeof(ClientsPage))!;
        clients.ViewModel.SelectedTab = ClientsViewModel.TabAddress;
        await Shot(w, typeof(ClientsPage), folder, $"{lang}_11a_clients_address");
        clients.ViewModel.SelectedTab = ClientsViewModel.TabBank;
        await Shot(w, typeof(ClientsPage), folder, $"{lang}_11b_clients_bank");
        clients.ViewModel.SelectedTab = ClientsViewModel.TabOwnership;
        await Shot(w, typeof(ClientsPage), folder, $"{lang}_11c_clients_owners");
        clients.ViewModel.SelectedTab = ClientsViewModel.TabCompany;

        var mapping = (SaMappingsPage)w.Pages.GetService(typeof(SaMappingsPage))!;
        mapping.ViewModel.SelectedTab = 0;
        await Shot(w, typeof(SaMappingsPage), folder, $"{lang}_12_sa_mapping_accounts");
        mapping.ViewModel.SelectedTab = 1;
        await Shot(w, typeof(SaMappingsPage), folder, $"{lang}_13_sa_mapping_parties");
        mapping.ViewModel.SelectedTab = 3;
        Navigator.Go(typeof(SaMappingsPage));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (mapping.VatGrid.Items.Count > 0) mapping.VatGrid.ScrollIntoView(mapping.VatGrid.Items[mapping.VatGrid.Items.Count - 1]);
        await Shot(w, typeof(SaMappingsPage), folder, $"{lang}_13_sa_mapping_vat_columns");
        mapping.ViewModel.SelectedTab = 0;

        var month = (SaMonthPage)w.Pages.GetService(typeof(SaMonthPage))!;
        Navigator.Go(typeof(SaMonthPage));
        await month.ViewModel.BuildCommand.ExecuteAsync(null);
        var rows = month.ViewModel.IssueList.VisibleRows.ToList();
        month.ViewModel.IssueList.Selected = rows.FirstOrDefault(r => r.Issue.Key is not null && r.Severity == Severity.Warning)
                                             ?? rows.FirstOrDefault(r => r.Issue.Key is not null);
        await Shot(w, typeof(SaMonthPage), folder, $"{lang}_14_sa_month");
        month.ViewModel.SelectedTab = SaMonthViewModel.TabLines;
        await Shot(w, typeof(SaMonthPage), folder, $"{lang}_14a_sa_month_lines");
        month.ViewModel.SelectedTab = SaMonthViewModel.TabFindings;
        await ReviewShotsAsync(rows, folder, lang);

        // The products the month needs, all at once: added with their defaults, only those to fill in shown; then the CN
        // code search. The proposals are dropped again (not saved): the monthly file stays as it was.
        var product = mapping.ViewModel.PullNeeded();
        Navigator.Go(typeof(SaMappingsPage));
        if (product is not null) mapping.ShowProduct(product, SaMappingsViewModel.FirstMissing(product));
        await Shot(w, typeof(SaMappingsPage), folder, $"{lang}_13b_sa_mapping_products");
        await CnSearchShot(Path.Combine(folder, $"{lang}_13c_cn_search.png"));
        mapping.ProductsGrid.CancelEdit(DataGridEditingUnit.Row);

        // Filling in with an AI assistant: the prompt gallery, then the answers read back for review (all three
        // certainties). Two made-up products join the demo's; nothing is saved.
        await DialogShot(AiTemplatesDialog.Preview(), Path.Combine(folder, $"{lang}_13d_ai_templates.png"));
        await AiImportShot(w, mapping, folder, $"{lang}_13e_ai_import");
        mapping.ViewModel.Load();
        mapping.ViewModel.SelectedTab = 0;

        // The accounts of a chart that does not follow the national one: made-up accounts join the demo's; nothing is saved.
        await AccountShotsAsync(w, mapping, folder, lang);

        // A double click on a finding: the form where it is fixed, at its row and field.
        var party = rows.FirstOrDefault(r => r.Code == "REQ" && r.Issue.Field == "City" && r.Issue.Row is null);
        if (party is not null && month.ViewModel.IssueList.Activate(party))
            await Shot(w, typeof(CounterpartiesPage), folder, $"{lang}_14b_open_party");
        var line = rows.FirstOrDefault(r => r.Code == "REQ" && r.Issue.Field == "Quantity");
        if (line is not null && month.ViewModel.IssueList.Activate(line))
            await Shot(w, typeof(SaMonthPage), folder, $"{lang}_14c_open_line");
        var company = rows.FirstOrDefault(r => IssueGroups.Of(r.Issue) == IssueGroups.Header && r.Severity != Severity.Info);
        if (company is not null && month.ViewModel.IssueList.Activate(company))
            await Shot(w, typeof(ClientsPage), folder, $"{lang}_14d_open_company");
        clients.ViewModel.SelectedTab = ClientsViewModel.TabCompany;
        month.ViewModel.SelectedTab = SaMonthViewModel.TabFindings;

        // A line filled in in the program: stored with its document and used by the next build (last pass only, so
        // both languages show the same lines before it).
        var lines = month.ViewModel.Lines;
        if (lang == "en" && lines.Rows.FirstOrDefault(r => r.Quantity is null) is { } first)
        {
            var before = lines.MissingCount;
            month.ViewModel.SelectedTab = SaMonthViewModel.TabLines;
            first.QuantityText = "4";
            first.Uom = "H87";
            await Shot(w, typeof(SaMonthPage), folder, $"{lang}_14e_lines_edited");
            await lines.SaveCommand.ExecuteAsync(null);
            await Shot(w, typeof(SaMonthPage), folder, $"{lang}_14f_lines_saved");
            var saved = month.ViewModel.Lines.Rows.FirstOrDefault(r => r.DocNumber == first.DocNumber && r.LineNo == first.LineNo);
            File.WriteAllText(Path.Combine(folder, "lines_check.txt"),
                $"missing before {before}, after {month.ViewModel.Lines.MissingCount}; line {first.DocNumber}/{first.LineNo}: quantity {saved?.Quantity}, unit {saved?.Uom}, price {saved?.UnitPrice}, stored {saved?.Source.Stored is not null}");
            month.ViewModel.SelectedTab = SaMonthViewModel.TabFindings;
        }

        // The grids filled in like a spreadsheet, tried in the pages (grid_check.txt); everything is taken back.
        if (lang == "en") await SheetCheck.RunAsync(w, folder);

        // The counterparty register: the client's parties without an address, all its parties with where their numbers
        // came from, then the register shared by all clients.
        var register = (CounterpartiesPage)w.Pages.GetService(typeof(CounterpartiesPage))!;
        register.ViewModel.SelectedTab = 0;
        await Shot(w, typeof(CounterpartiesPage), folder, $"{lang}_15_register_fill");

        // What VIES cannot fill, with an AI assistant: the parties' prompt gallery, then the answers read back for review
        // (all three certainties). Two made-up parties join the demo's list; nothing is saved.
        await DialogShot(AiTemplatesDialog.Preview(null, Core.Ai.AiTemplates.Parties), Path.Combine(folder, $"{lang}_15a_register_ai_templates.png"));
        await PartyAiImportShot(w, register, folder, $"{lang}_15b_register_ai_import");
        register.ViewModel.ClearAi();
        register.ViewModel.SelectedTab = 1;
        await Shot(w, typeof(CounterpartiesPage), folder, $"{lang}_16_register_client");
        register.ViewModel.SelectedTab = 2;
        await Shot(w, typeof(CounterpartiesPage), folder, $"{lang}_16a_register");
        register.ViewModel.SelectedTab = 0;

        await FilesShotAsync(w, folder, $"{lang}_17_files", reports);
    }

    /// <summary>
    /// The client's files: the month's reports kept at the build, the XML file saved, and a corrected export of the sales
    /// ledger swapped in (the first one shown as replaced).
    /// </summary>
    private static async Task FilesShotAsync(MainWindow w, string folder, string name, IReadOnlyList<string> reports)
    {
        var client = ClientState.Current.Client!;
        var b = SaState.Current.Build!;
        var db = ClientState.Current.Db;
        // Next to the demo reports, not among them: the release copies their folder into the examples.
        var work = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(reports[0]))!, "files-shot");
        var xml = Core.Building.ReportBuilder.Save(b.Build, Path.Combine(work, "xml"));
        await ClientArchive.KeepXmlAsync(client, b, xml);
        var month = Core.Storage.ClientFiles.MonthKey(b.Assembled.Year, b.Assembled.Month);
        var files = ClientArchive.Files;
        var sales = files.Groups(db, client).First(g => g.Key == month).Files.First(f => !f.Replaced && f.Name == SoftwareADemo.SalesLedgerFile);
        var corrected = Corrected(reports.First(p => Path.GetFileName(p) == SoftwareADemo.SalesLedgerFile), Path.Combine(work, "corrected"));
        files.Keep(db, client, month, Core.Storage.ClientFiles.ReportsFolder, corrected, sales.Kind, sales.Period, sales.Slot, f => f.Name == sales.Name);
        var page = (FilesPage)w.Pages.GetService(typeof(FilesPage))!;
        Navigator.Go(typeof(FilesPage));
        page.ViewModel.Load();
        page.ViewModel.SelectedGroup = page.ViewModel.Groups.FirstOrDefault(g => g.G.Key == month);
        page.ViewModel.SelectedFile = page.ViewModel.Files.FirstOrDefault(f => f.F.Replaced);
        await Shot(w, typeof(FilesPage), folder, name);
    }

    /// <summary>A corrected export of a report: the same file with its last amount changed.</summary>
    private static string Corrected(string report, string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Path.GetFileName(report));
        using var wb = new ClosedXML.Excel.XLWorkbook(report);
        var cell = wb.Worksheet(1).CellsUsed(c => c.DataType == ClosedXML.Excel.XLDataType.Number).Last();
        cell.Value = cell.GetDouble() + 100;
        wb.SaveAs(path);
        return path;
    }

    /// <summary>A few typical mistakes, so the validation page has something to show.</summary>
    private static AuditFile WithMistakes(AuditFile f)
    {
        f.Header.Company.BankAccounts[0].IBANNumber = "BG80BNBG96611020345679";
        var tx = f.GeneralLedgerEntries.AllTransactions.First();
        tx.Lines[0].DebitAmount = new Amount(2100m);
        f.MasterFiles.Products[0].UOMBase = "БРОЙ";
        f.SourceDocuments.SalesInvoices.Invoices[1].Lines[0].TaxInformation[0].TaxCode = "100299";
        return f;
    }

    private static byte[] TestCertificate()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=Test Signer (demo), O=Demo, C=BG", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, true));
        using var cert = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(1));
        return cert.Export(X509ContentType.Pfx, "demo");
    }

    internal static async Task Shot(MainWindow w, Type page, string folder, string name)
    {
        Navigator.Go(page);
        for (var i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(700);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Save(w.RootElement, Path.Combine(folder, name + ".png"));
    }

    /// <summary>
    /// The review of a finding (a double click on one without a form): a document of the journal (its rows in a table),
    /// one report row (its columns down the page) and a question to decide (no report rows), as the demo month has them.
    /// </summary>
    private static async Task ReviewShotsAsync(IReadOnlyList<IssueRow> rows, string folder, string lang)
    {
        var b = SaState.Current.Build!;
        var client = ClientState.Current.Client!;
        var cache = new EvidenceCache();
        int Shown(IssueRow r) =>
            FindingEvidence.For(r.Issue, b.Sources, Loc.Instance.IsBulgarian, cache) is { Error: null, Top: false } e ? e.Rows.Count : 0;
        var shots = new (string Name, IssueRow? Pick)[]
        {
            ("14g_review_rows", rows.FirstOrDefault(r => Shown(r) > 1)),
            ("14h_review_row", rows.FirstOrDefault(r => Shown(r) == 1)),
            ("14i_review_question", rows.FirstOrDefault(r => r.Severity == Severity.Warning && FixTargets.Of(r.Issue, b).Place == FixPlace.Decision)),
        };
        var list = rows.ToList();
        foreach (var (name, pick) in shots)
        {
            if (pick is null) continue;
            var model = new FindingReviewModel(rows, list.IndexOf(pick), b, client);
            for (var i = 0; i < 100 && model.IsLoading; i++) await Task.Delay(50);
            await DialogShot(FindingReview.Preview(model), Path.Combine(folder, $"{lang}_{name}.png"));
        }
    }

    /// <summary>The CN code search (a dialog: rendered on its own), with a word typed in.</summary>
    private static Task CnSearchShot(string path) => DialogShot(CnPicker.Preview(2, "мляко"), path);

    /// <summary>A dialog's content, rendered on its own at its size.</summary>
    private static async Task DialogShot(FrameworkElement content, string path)
    {
        var size = new Size(content.Width, content.Height);
        content.Measure(size);
        content.Arrange(new Rect(size));
        content.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        content.UpdateLayout();
        Save(content, path);
    }

    /// <summary>The Nomenclatures page with the CN list: one chapter, with its headings.</summary>
    private static async Task ReferenceCnShot(MainWindow w, string folder, string name)
    {
        var page = (ReferencePage)w.Pages.GetService(typeof(ReferencePage))!;
        if (page.DataContext is not ReferenceViewModel vm) return;
        var before = vm.SelectedList;
        vm.SelectedList = vm.Lists.FirstOrDefault(l => l.Key == Core.Reference.ListNames.CnCodes);
        vm.SelectedCnSection = vm.CnSections.FirstOrDefault(s => s.Key == "IV");
        vm.SelectedCnChapter = vm.CnChapters.FirstOrDefault(c => c.Key == "22");
        await Shot(w, typeof(ReferencePage), folder, name);
        vm.SelectedCnSection = vm.CnSections.FirstOrDefault();
        vm.SelectedList = before;
    }

    /// <summary>
    /// The products after an AI import: the workbook for the assistant is written, answered here as an assistant would
    /// (high, medium and low certainty) and read back into the table. Two made-up products join the demo's.
    /// </summary>
    private static async Task AiImportShot(MainWindow w, SaMappingsPage mapping, string folder, string name)
    {
        var vm = mapping.ViewModel;
        foreach (var (code, description) in new[] { ("P-101", "Прясно мляко 3% 1 л"), ("P-102", "Бира 0,5 л") })
            vm.Products.Insert(0, new ProductRow(new Core.Storage.ProductMap { ProductCode = code, Account = "702", Description = description, GoodsServices = "01" }));
        var path = Path.Combine(Path.GetTempPath(), "SaftTransform", "screenshots", Core.Storage.ProductAiWorkbook.FileName(DateTime.Today));
        Core.Storage.ProductAiWorkbook.Export(path, vm.Products.Select(r => r.P).ToList(), vm.AccountMaps, Core.Reference.ReferenceData.Current);
        var answers = new Dictionary<string, (string Kind, string Cn, string Unit, string Certainty, string Note, string Other)>
        {
            ["P-101"] = ("01", "04012011", "H87", "Висока", "Мляко с масленост до 3%, опаковка до 2 л.", ""),
            ["P-102"] = ("01", "22030001", "H87", "Средна", "Бутилка или кен? Кодът е за бира в бутилки.", "22030009"),
            ["702"] = ("01", "", "", "Ниска", "Продукт за цяла сметка: какво основно продава фирмата по сметка 702?", ""),
            ["703"] = ("02", "00000000", "H87", "Висока", "Услуги — 00000000 по указанието на НАП.", ""),
        };
        using (var wb = new ClosedXML.Excel.XLWorkbook(path))
        {
            var ws = wb.Worksheet(Core.Storage.ProductAiWorkbook.ProductsSheet);
            for (var row = 6; row <= (ws.LastRowUsed()?.RowNumber() ?? 5); row++)
            {
                if (!answers.TryGetValue(ws.Cell(row, 1).GetString(), out var a)) continue;
                var values = new[] { (5, a.Kind), (6, a.Cn), (7, a.Unit), (9, a.Certainty), (10, a.Note), (11, a.Other) };
                foreach (var (col, value) in values)
                    if (value.Length > 0) ws.Cell(row, col).SetValue(value);
            }
            wb.Save();
        }
        var report = await vm.ApplyAiFilesAsync(new[] { path });
        File.WriteAllText(Path.Combine(folder, name + "_report.txt"), report);
        await Shot(w, typeof(SaMappingsPage), folder, name);
    }

    /// <summary>
    /// The accounts when the chart does not follow the national one (five made-up accounts join the demo's): only those to
    /// check, with why each has its NRA account; the tools for such a chart opened; the NRA chart's search; the accounts'
    /// AI templates; another client's mapping to copy; the AI's answers read back (high, medium and low certainty). The
    /// table is loaded again afterwards, without the answers: nothing is saved.
    /// </summary>
    private static async Task AccountShotsAsync(MainWindow w, SaMappingsPage mapping, string folder, string lang)
    {
        var vm = mapping.ViewModel;
        vm.SelectedTab = 0;
        foreach (var a in new Core.Storage.AccountMap[]
        {
            new() { Account = "4112", Name = "Клиенти в евро", NraAccount = "411", AccountType = "Bifunctional", Analytics = Core.Storage.Analytics.Customers, Origin = Core.Storage.AccountOrigins.Auto },
            new() { Account = "8001", Name = "Разчети по карти", AccountType = "Bifunctional", Origin = Core.Storage.AccountOrigins.Auto },
            new() { Account = "7095", Name = "Приходи от наеми на техника", NraAccount = "60202", AccountType = "Passive", Origin = Core.Storage.AccountOrigins.User },
            new() { Account = "402", Name = "Доставчици по аванси", NraAccount = "411", AccountType = "Bifunctional", Analytics = Core.Storage.Analytics.Suppliers, Origin = Core.Storage.AccountOrigins.User },
        })
            vm.Accounts.Add(new AccountRow(a));
        vm.UpdateSummaries();
        vm.AccountsToCheck = true;
        await Shot(w, typeof(SaMappingsPage), folder, $"{lang}_12a_sa_accounts_to_check");
        mapping.AccountsMore.IsExpanded = true;
        await Shot(w, typeof(SaMappingsPage), folder, $"{lang}_12b_sa_accounts_tools");
        await DialogShot(NraPicker.Preview(Loc.Format("SaAcc_PickOne", "602/2", "Наем на офис"), "разход наем", "60212"), Path.Combine(folder, $"{lang}_12c_nra_search.png"));
        await DialogShot(AiTemplatesDialog.Preview(null, Core.Ai.AiTemplates.Accounts), Path.Combine(folder, $"{lang}_12d_accounts_ai_templates.png"));

        // Another client of the same chart (made up, not stored): what copying its mapping would do.
        var others = new[] { new Core.Storage.ClientRecord { Id = -1, Name = "Демо Услуги ООД" }, new Core.Storage.ClientRecord { Id = -2, Name = "Демо Строй ЕООД" } };
        List<Core.Storage.AccountMap> AccountsOf(long id) => id == -1
            ? new()
            {
                new() { Account = "4112", Name = "Клиенти в евро", NraAccount = "411", AccountType = "Bifunctional", Analytics = Core.Storage.Analytics.Customers },
                new() { Account = "8001", Name = "Разчети с банка по карти", NraAccount = "499", AccountType = "Bifunctional", Origin = Core.Storage.AccountOrigins.User },
                new() { Account = "7095", Name = "Приходи от наеми на техника", NraAccount = "704", AccountType = "Passive", Origin = Core.Storage.AccountOrigins.User },
                new() { Account = "602/2", Name = "Наем на офис", NraAccount = "60202", AccountType = "Active", Origin = Core.Storage.AccountOrigins.User },
                new() { Account = "602/3", Name = "Транспортни услуги", NraAccount = "60203", AccountType = "Active", Origin = Core.Storage.AccountOrigins.User },
                new() { Account = "602", Name = "Разходи за външни услуги", NraAccount = "60211", AccountType = "Active", Origin = Core.Storage.AccountOrigins.User },
                new() { Account = "6203", Name = "Абонаменти", NraAccount = "60207", AccountType = "Active", Origin = Core.Storage.AccountOrigins.User },
            }
            : new() { new() { Account = "501", Name = "Каса", NraAccount = "501", AccountType = "Active" } };
        await DialogShot(CopyMappingDialog.Preview(others, vm.AccountMaps, AccountsOf), Path.Combine(folder, $"{lang}_12e_copy_mapping.png"));

        await AccountAiImportShot(w, mapping, folder, $"{lang}_12f_accounts_ai_import");
        vm.ForgetAccountsAi();
        vm.AccountsToCheck = false;
        mapping.AccountsMore.IsExpanded = false;
        vm.Load();
        vm.SelectedTab = 0;
    }

    /// <summary>The accounts to check in the AI workbook, answered as an assistant would, and read back for review.</summary>
    private static async Task AccountAiImportShot(MainWindow w, SaMappingsPage mapping, string folder, string name)
    {
        var vm = mapping.ViewModel;
        var path = Path.Combine(Path.GetTempPath(), "SaftTransform", "screenshots", Core.Storage.AccountAiWorkbook.FileName(DateTime.Today));
        Core.Storage.AccountAiWorkbook.Export(path, vm.AccountsView.OfType<AccountRow>().Select(r => r.A).ToList(), Core.Reference.ReferenceData.Current);
        var answers = new Dictionary<string, (string Nra, string Type, string Certainty, string Note, string Other)>
        {
            ["602/1"] = ("60206", "Активна", "Висока", "Счетоводни услуги.", ""),
            ["602/2"] = ("60202", "Активна", "Висока", "Наем на офис.", ""),
            ["602/3"] = ("60203", "Активна", "Висока", "Транспортни услуги.", ""),
            ["7095"] = ("704", "Пасивна", "Висока", "Приходите от наеми са в 704, не в раздел 6 (разходи).", ""),
            ["402"] = ("402", "Активна", "Средна", "Авансите към доставчици са вземане от доставчици — 402.", "408"),
            ["8001"] = ("", "", "Ниска", "Какви са разчетите по карти — с банката или с доставчик на карти?", "499, 498"),
        };
        using (var wb = new ClosedXML.Excel.XLWorkbook(path))
        {
            var ws = wb.Worksheet(Core.Storage.AccountAiWorkbook.AccountsSheet);
            for (var row = 6; row <= (ws.LastRowUsed()?.RowNumber() ?? 5); row++)
            {
                if (!answers.TryGetValue(ws.Cell(row, 1).GetString(), out var a)) continue;
                foreach (var (col, value) in new[] { (6, a.Nra), (7, a.Type), (8, a.Certainty), (9, a.Note), (10, a.Other) })
                    if (value.Length > 0) ws.Cell(row, col).SetValue(value);
            }
            wb.Save();
        }
        var report = await vm.ApplyAccountsAiFilesAsync(new[] { path });
        File.WriteAllText(Path.Combine(folder, name + "_report.txt"), report);
        await Shot(w, typeof(SaMappingsPage), folder, name);
    }

    /// <summary>
    /// The parties' AI workbook for the list to fill in (three made-up parties added), answered as an assistant would — high,
    /// medium and low certainty — and read back into the list. The demo's own parties are left unanswered.
    /// </summary>
    private static async Task PartyAiImportShot(MainWindow w, CounterpartiesPage register, string folder, string name)
    {
        var vm = register.ViewModel;
        vm.SelectedTab = 0;
        vm.ToFill.Insert(0, new FillRow(new Core.Storage.PartyRecord { Id = 900001, Name = "Алфа Строй" }, null, null));
        vm.ToFill.Insert(1, new FillRow(new Core.Storage.PartyRecord { Id = 900002, Name = "Пример Онлайн Ирландия" }, null, null));
        vm.ToFill.Insert(2, new FillRow(new Core.Storage.PartyRecord { Id = 900003, Name = "Бета Трейд" }, null, null));
        var path = Path.Combine(Path.GetTempPath(), "SaftTransform", "screenshots", Core.Storage.PartyAiWorkbook.FileName(DateTime.Today));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Core.Storage.PartyAiWorkbook.Export(path, vm.ToFill.Select(r => r.P).ToList(), Array.Empty<Core.Storage.PartyKey>(),
            Array.Empty<Core.Storage.AccountMap>(), Core.Reference.ReferenceData.Current);
        using (var wb = new ClosedXML.Excel.XLWorkbook(path))
        {
            var ws = wb.Worksheet(Core.Storage.PartyAiWorkbook.PartiesSheet);
            for (var row = 6; row <= (ws.LastRowUsed()?.RowNumber() ?? 5); row++)
            {
                // Columns D–N: EIK, VAT number, country, city, street, postal code, official name, certainty, source, note, others.
                string[] answer = ws.Cell(row, 1).GetString() switch
                {
                    "900001" => new[] { "999000063", "BG999000063", "BG", "София", "ул. Примерна 1", "1000", "„Алфа Строй“ ЕООД", "Висока", "Търговски регистър", "", "" },
                    "900002" => new[] { "", "IE1234567X", "IE", "Dublin", "1 Example Street", "D02 X285", "Example Online Ireland Limited", "Средна", "VIES; сайтът на фирмата",
                                        "Името в счетоводството е преведено; фактурите са от ирландското дружество.", "" },
                    "900003" => new[] { "", "", "", "", "", "", "", "Ниска", "Търговски регистър",
                                        "Две фирми с това име, а в счетоводството няма ЕИК: в Пловдив и в София. Коя е? ЕИК от фактура решава.",
                                        "„Бета Трейд“ ЕООД, Пловдив; „Бета Трейд“ ООД, София" },
                    _ => Array.Empty<string>(),
                };
                for (var i = 0; i < answer.Length; i++)
                    if (answer[i].Length > 0) ws.Cell(row, 4 + i).SetValue(answer[i]);
            }
            wb.Save();
        }
        var (report, _) = await vm.ApplyAiFileAsync(path);
        File.WriteAllText(Path.Combine(folder, name + "_report.txt"), report);
        await Shot(w, typeof(CounterpartiesPage), folder, name);
    }

    /// <summary>The guide page: the WPF frame and, separately, the WebView2 content.</summary>
    private static async Task GuideShot(MainWindow w, string folder, string name)
    {
        var guide = (GuidePage)w.Pages.GetService(typeof(GuidePage))!;
        await Shot(w, typeof(GuidePage), folder, name);
        if (!await guide.CaptureAsync(Path.Combine(folder, name + "_content.png")))
            File.WriteAllText(Path.Combine(folder, name + "_content.txt"), "The guide did not load (WebView2 missing or slow).");
    }

    private static void Save(FrameworkElement root, string path)
    {
        var width = root.ActualWidth;
        var height = root.ActualHeight;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * dpi.DpiScaleX), (int)Math.Ceiling(height * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var background = Application.Current.TryFindResource("ApplicationBackgroundBrush") as Brush ?? Brushes.WhiteSmoke;
            dc.DrawRectangle(background, null, new Rect(0, 0, width, height));
            // The element's own bounds, one to one: by default the brush stretches the bounds of all it holds, and a list
            // that scrolls holds rows below its view (the picture came out squeezed, with a band left empty).
            var brush = new VisualBrush(root)
            {
                Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, width, height),
            };
            dc.DrawRectangle(brush, null, new Rect(0, 0, width, height));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
