using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.Views;
using SaftTransform.Core.Building;
using SaftTransform.Core.Signing;
using Wpf.Ui.Controls;

namespace SaftTransform.App.ViewModels;

/// <summary>A signing certificate as shown in the list.</summary>
public sealed class CertificateItem
{
    public CertificateItem(SigningCertificate c)
    {
        Certificate = c;
        Details = Loc.Format("Sig_CertDetails", c.Issuer, c.NotAfter.ToString("dd.MM.yyyy"));
    }

    public SigningCertificate Certificate { get; }

    public string Thumbprint => Certificate.Thumbprint;

    public string Name => Certificate.Name;

    public string Details { get; }

    public bool IsQualified => Certificate.IsQualified;

    public bool IsExpired => !Certificate.IsValidNow;
}

public sealed partial class BuildSignViewModel : ObservableObject
{
    public BuildSignViewModel()
    {
        Attached = AppSettings.Current.AttachedSignature;
        SourcePath = AppState.Current.SourcePath;
        OutputFolder = AppSettings.Current.OutputFolderFor(SourcePath);
        AppState.Current.ResultChanged += (_, _) =>
        {
            if (AppState.Current.SourcePath is { } p && p != SourcePath) SourcePath = p;
        };
        Loc.Instance.LanguageChanged += (_, _) => LoadCertificates();
        LoadCertificates();
    }

    // ------------------------------------------------------------------ 1. build

    [ObservableProperty]
    private string? _sourcePath;

    [ObservableProperty]
    private string? _outputFolder;

    [ObservableProperty]
    private bool _allowErrors;

    [ObservableProperty]
    private bool _isBuilding;

    [ObservableProperty]
    private bool _hasBuildResult;

    [ObservableProperty]
    private InfoBarSeverity _buildSeverity;

    [ObservableProperty]
    private string? _buildTitle;

    [ObservableProperty]
    private string? _buildMessage;

    [ObservableProperty]
    private string? _xmlPath;

    [ObservableProperty]
    private bool _showIssuesLink;

    partial void OnSourcePathChanged(string? value) => OutputFolder = AppSettings.Current.OutputFolderFor(value);

    [RelayCommand]
    private void BrowseSource()
    {
        var p = Shell.PickFile(Shell.SourceFilter, Loc.Get("Val_PickTitle"));
        if (p is not null) SourcePath = p;
    }

    [RelayCommand]
    private void BrowseOutput()
    {
        var f = Shell.PickFolder(Loc.Get("Bld_PickFolder"), OutputFolder);
        if (f is not null) OutputFolder = f;
    }

    [RelayCommand]
    private async Task BuildAsync()
    {
        if (SourcePath is null) BrowseSource();
        if (SourcePath is null) return;
        IsBuilding = true;
        HasBuildResult = false;
        ShowIssuesLink = false;
        try
        {
            var source = SourcePath;
            var (load, build) = await AppState.CheckAsync(source, AllowErrors);
            AppState.Current.Publish(source, load, build);
            if (build.Xml is null)
            {
                BuildSeverity = InfoBarSeverity.Error;
                BuildTitle = Loc.Format("Bld_Blocked", build.Issues.ErrorCount);
                BuildMessage = Loc.Get("Bld_BlockedText");
                ShowIssuesLink = true;
            }
            else
            {
                var folder = OutputFolder ?? AppSettings.Current.OutputFolderFor(source);
                var path = ReportBuilder.Save(build, folder);
                XmlPath = path;
                AppState.Current.XmlPath = path;
                FileToSign = path;
                var facts = Loc.Format("Bld_Facts", Path.GetFileName(path), Shell.Size(build.Xml.Length), build.Issues.ErrorCount, build.Issues.WarningCount);
                if (build.Success)
                {
                    BuildSeverity = build.Issues.WarningCount > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success;
                    BuildTitle = Loc.Get("Bld_Done");
                    BuildMessage = facts + (build.Issues.WarningCount > 0 ? " " + Loc.Get("Bld_CheckWarnings") : "");
                    ShowIssuesLink = build.Issues.WarningCount > 0;
                }
                else if (!build.XsdValid)
                {
                    BuildSeverity = InfoBarSeverity.Error;
                    BuildTitle = Loc.Get("Bld_XsdInvalid");
                    BuildMessage = facts;
                    ShowIssuesLink = true;
                }
                else
                {
                    BuildSeverity = InfoBarSeverity.Warning;
                    BuildTitle = Loc.Get("Bld_WithErrors");
                    BuildMessage = facts;
                    ShowIssuesLink = true;
                }
                Notifier.Success(Loc.Get("Bld_Done"), Path.GetFileName(path));
            }
            HasBuildResult = true;
        }
        catch (IOException ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), Loc.Format("Common_FileLocked", ex.Message));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex.Message);
        }
        finally
        {
            IsBuilding = false;
        }
    }

    [RelayCommand]
    private void ShowXml() => Shell.ShowInFolder(XmlPath);

    [RelayCommand]
    private void OpenXml() => Shell.Open(XmlPath);

    [RelayCommand]
    private static void GoIssues() => Navigator.Go(typeof(ValidatePage));

    // ------------------------------------------------------------------ 2. sign

    public ObservableCollection<CertificateItem> Certificates { get; } = new();

    [ObservableProperty]
    private CertificateItem? _selectedCertificate;

    [ObservableProperty]
    private bool _showExpired;

    [ObservableProperty]
    private string? _certificatesInfo;

    [ObservableProperty]
    private bool _useStore = true;

    [ObservableProperty]
    private string? _pfxPath;

    [ObservableProperty]
    private string? _pfxPassword;

    [ObservableProperty]
    private bool _attached;

    [ObservableProperty]
    private string? _fileToSign;

    [ObservableProperty]
    private bool _isSigning;

    [ObservableProperty]
    private bool _hasSignResult;

    [ObservableProperty]
    private InfoBarSeverity _signSeverity;

    [ObservableProperty]
    private string? _signTitle;

    [ObservableProperty]
    private string? _signMessage;

    [ObservableProperty]
    private string? _signaturePath;

    partial void OnAttachedChanged(bool value)
    {
        AppSettings.Current.AttachedSignature = value;
        AppSettings.Current.Save();
    }

    partial void OnSelectedCertificateChanged(CertificateItem? value)
    {
        if (value is null) return;
        AppSettings.Current.CertificateThumbprint = value.Thumbprint;
        AppSettings.Current.Save();
    }

    partial void OnShowExpiredChanged(bool value) => LoadCertificates();

    [RelayCommand]
    private void LoadCertificates()
    {
        var keep = SelectedCertificate?.Thumbprint ?? AppSettings.Current.CertificateThumbprint;
        Certificates.Clear();
        try
        {
            foreach (var c in Core.Signing.Certificates.List(ShowExpired)) Certificates.Add(new CertificateItem(c));
            CertificatesInfo = Certificates.Count == 0 ? Loc.Get("Sig_NoCertificates") : Loc.Format("Sig_CertificatesFound", Certificates.Count);
        }
        catch (Exception ex)
        {
            CertificatesInfo = ex.Message;
        }
        SelectedCertificate = Certificates.FirstOrDefault(c => c.Thumbprint == keep)
            ?? Certificates.FirstOrDefault(c => c.IsQualified && !c.IsExpired)
            ?? Certificates.FirstOrDefault();
    }

    [RelayCommand]
    private void BrowsePfx()
    {
        var p = Shell.PickFile(Shell.PfxFilter, Loc.Get("Sig_PickPfx"));
        if (p is not null)
        {
            PfxPath = p;
            UseStore = false;
        }
    }

    [RelayCommand]
    private void BrowseFileToSign()
    {
        var p = Shell.PickFile(Shell.XmlFilter + "|* (*.*)|*.*", Loc.Get("Sig_PickFile"), XmlPath is null ? null : Path.GetDirectoryName(XmlPath));
        if (p is not null) FileToSign = p;
    }

    [RelayCommand]
    private async Task SignAsync()
    {
        if (FileToSign is null || !File.Exists(FileToSign))
        {
            Notifier.Warning(Loc.Get("Sig_NoFile"), Loc.Get("Sig_NoFileText"));
            return;
        }

        X509Certificate2 certificate;
        try
        {
            if (UseStore)
            {
                if (SelectedCertificate is null)
                {
                    Notifier.Warning(Loc.Get("Sig_NoCertificate"), Loc.Get("Sig_NoCertificateText"));
                    return;
                }
                certificate = Core.Signing.Certificates.Open(SelectedCertificate.Thumbprint);
            }
            else
            {
                if (PfxPath is null || !File.Exists(PfxPath))
                {
                    Notifier.Warning(Loc.Get("Sig_NoPfx"), Loc.Get("Sig_NoPfxText"));
                    return;
                }
                certificate = Core.Signing.Certificates.LoadPfx(PfxPath, PfxPassword);
            }
        }
        catch (CryptographicException ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Sig_CertFailed"), UseStore ? ex.Message : Loc.Format("Sig_PfxFailed", ex.Message));
            return;
        }

        IsSigning = true;
        HasSignResult = false;
        try
        {
            // Let the window show the progress first; the signing itself stays on the UI thread so that the
            // smart-card PIN dialog of the certificate provider can open over the application.
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var format = Attached ? SignatureFormat.Attached : SignatureFormat.Detached;
            var signature = CadesSigner.SignFile(FileToSign, certificate, format, silent: false);
            SignaturePath = signature;
            VerifyPath = signature;
            var check = await Task.Run(() => CadesSigner.VerifyFile(signature));
            ShowCheck(check);
            SignSeverity = check.IsValid ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
            SignTitle = Loc.Get(check.IsValid ? "Sig_Done" : "Sig_DoneCheck");
            SignMessage = Loc.Format("Sig_DoneText", Path.GetFileName(signature), check.Signer ?? certificate.GetNameInfo(X509NameType.SimpleName, false));
            HasSignResult = true;
            Notifier.Success(Loc.Get("Sig_Done"), Path.GetFileName(signature));
        }
        catch (CryptographicException ex)
        {
            SignSeverity = InfoBarSeverity.Error;
            SignTitle = Loc.Get("Sig_Failed");
            SignMessage = Loc.Format("Sig_FailedText", ex.Message);
            HasSignResult = true;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            SignSeverity = InfoBarSeverity.Error;
            SignTitle = Loc.Get("Sig_Failed");
            SignMessage = ex.Message;
            HasSignResult = true;
        }
        finally
        {
            certificate.Dispose();
            IsSigning = false;
        }
    }

    [RelayCommand]
    private void ShowSignature() => Shell.ShowInFolder(SignaturePath);

    // ------------------------------------------------------------------ 3. verify

    [ObservableProperty]
    private string? _verifyPath;

    [ObservableProperty]
    private bool _isVerifying;

    [ObservableProperty]
    private bool _hasCheck;

    [ObservableProperty]
    private bool _checkValid;

    [ObservableProperty]
    private string? _checkTitle;

    [ObservableProperty]
    private string? _checkSigner;

    [ObservableProperty]
    private string? _checkIssuer;

    [ObservableProperty]
    private string? _checkTime;

    [ObservableProperty]
    private string? _checkValidUntil;

    [ObservableProperty]
    private string? _checkChain;

    [ObservableProperty]
    private string? _checkCades;

    [ObservableProperty]
    private string? _checkProblem;

    [RelayCommand]
    private void BrowseSignature()
    {
        var p = Shell.PickFile(Shell.SignatureFilter, Loc.Get("Sig_PickSignature"));
        if (p is not null) VerifyPath = p;
    }

    [RelayCommand]
    private async Task VerifyAsync()
    {
        if (VerifyPath is null) BrowseSignature();
        if (VerifyPath is null || !File.Exists(VerifyPath)) return;
        IsVerifying = true;
        try
        {
            var path = VerifyPath;
            var check = await Task.Run(() => CadesSigner.VerifyFile(path));
            ShowCheck(check);
        }
        catch (Exception ex)
        {
            CheckValid = false;
            CheckTitle = Loc.Get("Ver_Invalid");
            CheckProblem = ex.Message;
            CheckSigner = CheckIssuer = CheckTime = CheckValidUntil = CheckChain = CheckCades = null;
            HasCheck = true;
        }
        finally
        {
            IsVerifying = false;
        }
    }

    private void ShowCheck(SignatureCheck c)
    {
        CheckValid = c.IsValid;
        CheckTitle = Loc.Get(c.IsValid ? "Ver_Valid" : "Ver_Invalid");
        CheckSigner = c.Signer ?? "—";
        CheckIssuer = c.Issuer ?? "—";
        CheckTime = c.SigningTimeUtc?.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss") ?? "—";
        CheckValidUntil = c.CertificateNotAfter?.ToString("dd.MM.yyyy") ?? "—";
        CheckChain = c.ChainTrusted switch
        {
            true => Loc.Get("Ver_ChainOk"),
            false => Loc.Get("Ver_ChainNo"),
            null => Loc.Get("Ver_ChainUnknown"),
        };
        CheckCades = Loc.Get(c.HasSigningCertificateV2 ? "Common_Yes" : "Common_No");
        CheckProblem = Loc.Pick(c.ProblemBg, c.ProblemEn);
        HasCheck = true;
    }
}
