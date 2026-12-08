using System.IO;
using System.Windows;
using System.Windows.Controls;
using SaftTransform.App.ViewModels.SoftwareA;
using SaftTransform.Core.Storage;
using MessageBox = Wpf.Ui.Controls.MessageBox;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace SaftTransform.App.Infrastructure;

/// <summary>
/// Before a workbook is imported: is it the selected client's (and month's)? The program stamps what it writes — the
/// workbooks to fill in with the client's EIK and month, the workbooks for an AI assistant with a code of the client
/// that means nothing outside the program — so a file of another client is not mixed into this one.
/// </summary>
public static class FileGuard
{
    /// <summary>
    /// A workbook to fill in. Another client's (by its stamp) is not imported here: the user may switch to that client and
    /// import it there. One from an older version that only looks like another client's (file name or title) is imported
    /// when the user says so (<c>Force</c>); so are the invoice lines of another month than <paramref name="month"/> ("2026-01").
    /// <c>Client</c>: the client to import into, null to skip the file.
    /// </summary>
    public static async Task<(ClientRecord? Client, bool Force)> WorkbookAsync(string path, ClientRecord client, string? month)
    {
        var file = Path.GetFileName(path);
        var owner = await Task.Run(() => FileOwner.Check(path, client));
        if (owner.Ownership == FileOwnership.Other)
        {
            var other = owner.Find(ClientState.Current.Clients.Where(c => c.Id != client.Id));
            var whose = other?.Name ?? (owner.Eik is not null ? Loc.Format("Switch_Eik", owner.Eik) : owner.Name ?? "?");
            var answer = await AskAsync(Loc.Get("Guard_OtherClient"),
                Loc.Format(owner.Stamped ? "Guard_OtherClientText" : "Guard_OtherClientOldText", file, whose, client.Name),
                other is null ? null : Loc.Format("Guard_SwitchTo", other.Name), owner.Stamped ? null : Loc.Get("Guard_ImportAnyway"));
            if (answer == MessageBoxResult.Primary && other is not null)
                return await ClientSwitch.ToAsync(other) ? (ClientState.Current.Client, false) : (null, false);
            if (answer == MessageBoxResult.Secondary && !owner.Stamped) return (client, true);
            return (null, false);
        }
        if (month is not null && owner.Period is { } period && period != month &&
            !await SaMappingsViewModel.ConfirmAsync(Loc.Get("Guard_OtherMonth"), Loc.Format("Guard_OtherMonthText", file, period, month), Loc.Get("Guard_ImportAnyway")))
            return (null, false);
        return (client, false);
    }

    /// <summary>
    /// A workbook an AI assistant filled in: one made for another client is not imported (its answers are about that
    /// client's products or counterparties); the user may switch to that client and import it there.
    /// </summary>
    public static async Task<bool> AiFileAsync(string path, ClientRecord client)
    {
        var owner = await Task.Run(() => FileOwner.Check(path, client));
        if (owner.Ownership != FileOwnership.Other) return true;
        var other = owner.Find(ClientState.Current.Clients.Where(c => c.Id != client.Id));
        var answer = await AskAsync(Loc.Get("Guard_OtherClient"),
            Loc.Format(other is null ? "Guard_AiOtherText" : "Guard_AiOtherNamedText", Path.GetFileName(path), other?.Name ?? "", client.Name),
            other is null ? null : Loc.Format("Guard_SwitchTo", other.Name), null);
        if (answer == MessageBoxResult.Primary && other is not null && await ClientSwitch.ToAsync(other))
            Notifier.Info(Loc.Format("Guard_Switched", other.Name), Loc.Get("Guard_SwitchedText"));
        return false;
    }

    /// <summary>The month built for the client, "2026-01"; null when none is.</summary>
    public static string? BuiltMonth(ClientRecord client) =>
        SaState.Current.Build is { } b && SaState.Current.ClientId == client.Id ? $"{b.Assembled.Year:D4}-{b.Assembled.Month:D2}" : null;

    private static Task<MessageBoxResult> AskAsync(string title, string text, string? primary, string? secondary)
    {
        var box = new MessageBox
        {
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 540 },
            PrimaryButtonText = primary ?? "",
            IsPrimaryButtonEnabled = primary is not null,
            SecondaryButtonText = secondary ?? "",
            IsSecondaryButtonEnabled = secondary is not null,
            CloseButtonText = Loc.Get("Guard_Skip"),
        };
        return box.ShowDialogAsync();
    }
}
