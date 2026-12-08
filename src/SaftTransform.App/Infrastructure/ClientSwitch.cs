using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SaftTransform.App.Views;
using SaftTransform.App.Views.SoftwareA;
using SaftTransform.Core.Storage;
using MessageBox = Wpf.Ui.Controls.MessageBox;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace SaftTransform.App.Infrastructure;

/// <summary>
/// Choosing another client. Edits not saved on the pages (the client's form, Mapping, the counterparty register, the
/// month's invoice lines) belong to the client being left: they are saved or dropped first, as the user says, so nothing
/// of one client is carried over to the next.
/// </summary>
public static class ClientSwitch
{
    private sealed record Pending(string Page, Func<Task<bool>> Save, Action Drop);

    /// <summary>Selects <paramref name="target"/> (null = none); false when the user cancels or a save fails.</summary>
    public static async Task<bool> ToAsync(ClientRecord? target)
    {
        var state = ClientState.Current;
        if (target is not null && target.Id == state.Client?.Id) return true;
        if (!await ReadyToLeaveAsync(target?.Name)) return false;
        // A save reads the clients again: the same client, as it is now.
        state.Client = target is null ? null : state.Clients.FirstOrDefault(c => c.Id == target.Id) ?? target;
        return true;
    }

    /// <summary>
    /// Before something selects another client (an import, say): the edits not saved for the current client are saved
    /// or dropped, as the user says. False: the user cancelled, or a save failed.
    /// </summary>
    public static async Task<bool> ReadyToLeaveAsync(string? next = null)
    {
        var pending = PendingEdits();
        if (pending.Count == 0) return true;
        var box = new MessageBox
        {
            Title = Loc.Get("Switch_Unsaved"),
            Content = new TextBlock
            {
                Text = Loc.Format("Switch_UnsavedText", ClientState.Current.Client?.Name ?? "", string.Join(", ", pending.Select(p => p.Page)),
                    next ?? Loc.Get("Switch_Another")),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 520,
            },
            PrimaryButtonText = Loc.Get("Switch_Save"),
            SecondaryButtonText = Loc.Get("Switch_Drop"),
            CloseButtonText = Loc.Get("Common_Cancel"),
        };
        var answer = await box.ShowDialogAsync();
        if (answer == MessageBoxResult.Primary)
        {
            foreach (var p in pending)
                if (!await p.Save())
                    return false;
            return true;
        }
        if (answer != MessageBoxResult.Secondary) return false;
        foreach (var p in pending) p.Drop();
        return true;
    }

    /// <summary>The pages with edits not saved (only pages already opened can have any).</summary>
    private static List<Pending> PendingEdits()
    {
        var list = new List<Pending>();
        if (Application.Current?.MainWindow is not MainWindow w) return list;
        if (w.Pages.Existing<ClientsPage>() is { ViewModel.HasChanges: true } clients)
            list.Add(new(Loc.Get("Nav_Clients"), async () =>
            {
                await clients.ViewModel.SaveCommand.ExecuteAsync(null);
                return !clients.ViewModel.HasChanges;
            }, () => clients.ViewModel.HasChanges = false));
        if (w.Pages.Existing<SaMappingsPage>() is { ViewModel.HasChanges: true } mapping)
            list.Add(new(Loc.Get("Nav_SaMappings"), async () =>
            {
                await mapping.ViewModel.SaveCommand.ExecuteAsync(null);
                return !mapping.ViewModel.HasChanges;
            }, () => mapping.ViewModel.HasChanges = false));
        if (w.Pages.Existing<CounterpartiesPage>() is { ViewModel.HasChanges: true } register)
            list.Add(new(Loc.Get("Nav_Register"), async () =>
            {
                await register.ViewModel.SaveCommand.ExecuteAsync(null);
                return !register.ViewModel.HasChanges;
            }, () => register.ViewModel.HasChanges = false));
        if (w.Pages.Existing<SaMonthPage>() is { ViewModel.Lines.HasChanges: true } month)
            list.Add(new(Loc.Get("Nav_SaMonth"), () => month.ViewModel.Lines.SaveChangesAsync(rebuild: false), () => { }));
        return list;
    }
}

/// <summary>A client's badge: its initials on a colour of its own, the same everywhere in the program.</summary>
public static class ClientBadges
{
    private static readonly Color[] Palette =
    {
        Color.FromRgb(0x0F, 0x6C, 0xBD), Color.FromRgb(0xC2, 0x39, 0xB3), Color.FromRgb(0x03, 0x83, 0x87), Color.FromRgb(0xCA, 0x50, 0x10),
        Color.FromRgb(0x87, 0x64, 0xB8), Color.FromRgb(0x10, 0x7C, 0x10), Color.FromRgb(0xD1, 0x34, 0x38), Color.FromRgb(0x4F, 0x6B, 0xED),
    };

    private static readonly HashSet<string> LegalForms = new(StringComparer.OrdinalIgnoreCase)
    {
        "ЕООД", "ООД", "ЕАД", "АД", "ЕТ", "АДСИЦ", "КД", "КДА", "СД", "ДЗЗД", "LTD", "GMBH", "SRL", "INC", "LLC",
    };

    public static Brush Brush(ClientRecord? c)
    {
        var brush = new SolidColorBrush(c is null ? Color.FromRgb(0x80, 0x80, 0x80) : Palette[(int)(Math.Abs(c.Id) % Palette.Length)]);
        brush.Freeze();
        return brush;
    }

    /// <summary>"Демо Търговия ЕООД" → "ДТ"; one word → its first two letters.</summary>
    public static string Initials(ClientRecord? c)
    {
        if (c is null) return "?";
        var words = c.Name.Split(new[] { ' ', '"', '„', '“', '-', ',', '.' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !LegalForms.Contains(w) && char.IsLetterOrDigit(w[0])).ToList();
        if (words.Count == 0) return c.Name.Trim().Length > 0 ? c.Name.Trim()[..1].ToUpperInvariant() : "?";
        if (words.Count == 1) return new string(words[0].Where(char.IsLetterOrDigit).Take(2).ToArray()).ToUpperInvariant();
        return $"{char.ToUpperInvariant(words[0][0])}{char.ToUpperInvariant(words[1][0])}";
    }
}
