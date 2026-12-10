using System.Windows;
using System.Windows.Controls;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using MessageBox = Wpf.Ui.Controls.MessageBox;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace SaftTransform.App.Views.SoftwareA;

/// <summary>
/// Copies another client's account mapping onto this client's (<see cref="MappingCopy"/>): the client to copy from,
/// whether rows set by hand or confirmed are replaced too and whether the other client's other accounts are added, with
/// what that would do before it is done.
/// </summary>
public partial class CopyMappingDialog : UserControl
{
    private readonly IReadOnlyCollection<AccountMap> _target;
    private readonly Dictionary<long, List<AccountMap>> _sources = new();
    private MappingCopyPlan? _plan;

    private CopyMappingDialog(IReadOnlyList<ClientRecord> clients, IReadOnlyCollection<AccountMap> target, Func<long, List<AccountMap>> accountsOf)
    {
        InitializeComponent();
        _target = target;
        foreach (var c in clients) _sources[c.Id] = accountsOf(c.Id);
        // The clients with a mapping first, the one with the most accounts this client also has on top.
        Source.ItemsSource = clients.OrderByDescending(c => Shared(c.Id)).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Source.SelectedIndex = 0;
        Update();
    }

    /// <summary>The dialog for the screenshots (rendered at a height of its own): the first client chosen.</summary>
    internal static CopyMappingDialog Preview(IReadOnlyList<ClientRecord> clients, IReadOnlyCollection<AccountMap> target, Func<long, List<AccountMap>> accountsOf) =>
        new(clients, target, accountsOf) { Height = 330 };

    /// <summary>
    /// What copying from one of <paramref name="clients"/> does to <paramref name="target"/> (this client's rows as the table
    /// has them), and the client chosen; null when cancelled or there is nothing to copy.
    /// </summary>
    public static async Task<(MappingCopyPlan Plan, ClientRecord From)?> ShowAsync(IReadOnlyList<ClientRecord> clients, IReadOnlyCollection<AccountMap> target,
        Func<long, List<AccountMap>> accountsOf)
    {
        var dialog = new CopyMappingDialog(clients, target, accountsOf);
        var box = new MessageBox
        {
            Title = Loc.Get("SaAcc_CopyTitle"),
            Content = dialog,
            PrimaryButtonText = Loc.Get("SaAcc_CopyApply"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            IsSecondaryButtonEnabled = false,
        };
        if (await box.ShowDialogAsync() != MessageBoxResult.Primary) return null;
        if (dialog._plan is not { } plan || dialog.Source.SelectedItem is not ClientRecord from || plan.Changes.Count + plan.Added.Count == 0) return null;
        return (plan, from);
    }

    private int Shared(long id)
    {
        var own = _target.Select(a => a.Account.Trim()).ToHashSet(StringComparer.Ordinal);
        return _sources[id].Count(a => a.NraAccount.Trim().Length > 0 && own.Contains(a.Account.Trim()));
    }

    private void Changed(object sender, RoutedEventArgs e) => Update();

    private void Update()
    {
        if (Outcome is null || ReplaceChosen is null || AddMissing is null) return;
        if (Source.SelectedItem is not ClientRecord from)
        {
            _plan = null;
            Outcome.Text = Loc.Get("SaAcc_CopyNothing");
            return;
        }
        _plan = MappingCopy.Plan(_sources[from.Id], _target, ReplaceChosen.IsChecked == true, AddMissing.IsChecked == true);
        var text = Loc.Format("SaAcc_CopyPlan", _plan.Changes.Count, _plan.Added.Count, _plan.Kept, _plan.Same);
        if (_plan.NameDiffers.Count > 0)
            text += Environment.NewLine + Loc.Format("SaAcc_CopyNames", _plan.NameDiffers.Count,
                string.Join("; ", _plan.NameDiffers.Take(4).Select(d => $"{d.Row.Account} „{d.Row.Name}“ ≠ „{d.From.Name}“")));
        if (_plan.Changes.Count + _plan.Added.Count == 0) text += Environment.NewLine + Loc.Get("SaAcc_CopyNothing");
        Outcome.Text = text;
    }
}
