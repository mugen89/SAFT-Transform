using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SaftTransform.App.Views;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Samples;

namespace SaftTransform.App.Infrastructure;

/// <summary>
/// <c>SaftTransform.exe --screenshots &lt;folder&gt;</c>: renders every page (Bulgarian and English, light and dark)
/// with the fictional demo company to PNG files and closes. Used for the documentation and for checking the layout.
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
                await Shot(w, typeof(SettingsPage), folder, $"{lang}_7_settings");
                await Shot(w, typeof(HomePage), folder, $"{lang}_8_home_after");
                await GuideShot(w, folder, $"{lang}_9_guide");
            }

            Themes.Apply("Dark", w, w.WindowBackdropType);
            await Shot(w, typeof(ValidatePage), folder, "dark_validate");
            await Shot(w, typeof(BuildSignPage), folder, "dark_build_sign");
            await Shot(w, typeof(TemplatesPage), folder, "dark_templates");
            await GuideShot(w, folder, "dark_guide");
            Themes.Apply(originalTheme, w, w.WindowBackdropType);
            Loc.Instance.SetLanguage(originalLanguage);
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

    private static async Task Shot(MainWindow w, Type page, string folder, string name)
    {
        Navigator.Go(page);
        for (var i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(700);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Save(w.RootElement, Path.Combine(folder, name + ".png"));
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
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, width, height));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
