using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Ai;
using MessageBox = Wpf.Ui.Controls.MessageBox;

namespace SaftTransform.App.Views.SoftwareA;

/// <summary>
/// The prompts for an AI assistant (Claude, ChatGPT): the built-in ones (read only) and the user's own, kept as files in
/// the data folder. A template's text is copied to paste with the workbook from "Export for AI", or saved as a Claude
/// skill (a zip to upload once).
/// </summary>
public partial class AiTemplatesDialog : UserControl
{
    private const string ClaudeUrl = "https://claude.ai/new";
    private const string ChatGptUrl = "https://chatgpt.com/";

    private readonly string _folder;
    private readonly string _category;
    private readonly ObservableCollection<Item> _items = new();
    private readonly DispatcherTimer _deleteTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private bool _confirmDelete;
    private bool _loading;

    /// <summary>A template in the list, in the language of the program.</summary>
    public sealed partial class Item : ObservableObject
    {
        public Item(AiTemplate t) => Template = t;

        public AiTemplate Template { get; }
        public string Title => Template.TitleIn(Loc.Instance.IsBulgarian);
        public string Description => Template.DescriptionIn(Loc.Instance.IsBulgarian);
        public string Badge => Loc.Get(Template.BuiltIn ? "SaAi_BuiltIn" : "SaAi_Own");

        public void Changed() => OnPropertyChanged(string.Empty);
    }

    private AiTemplatesDialog(string folder, string? select, string category)
    {
        InitializeComponent();
        _folder = folder;
        _category = AiTemplates.CategoryOf(category);
        Steps.Text = Loc.Get(Key("GallerySteps"));
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width - 80);
        Height = Math.Min(Height, area.Height - 200);
        List.ItemsSource = _items;
        // The templates of this gallery's category only: the products', the parties' and the accounts' are told apart.
        foreach (var t in AiTemplates.Load(folder).Where(t => AiTemplates.CategoryOf(t.Category) == _category)) _items.Add(new Item(t));
        Folder.Text = Loc.Format("SaAi_Folder", folder);
        Folder.ToolTip = folder;
        _deleteTimer.Tick += (_, _) => ResetDelete();
        List.SelectedItem = _items.FirstOrDefault(i => i.Template.Id == select) ?? _items.FirstOrDefault();
    }

    /// <summary>The string of this gallery's category: "RegAi_…" for the parties, "SaAcc_…" for the accounts, else "SaAi_…".</summary>
    private string Key(string name) => (_category switch
    {
        AiTemplates.Parties => "RegAi_",
        AiTemplates.Accounts => "SaAcc_",
        _ => "SaAi_",
    }) + name;

    /// <summary>The folder of the user's templates: next to the client database.</summary>
    private static string UserFolder() =>
        AiTemplates.UserFolder(Path.GetDirectoryName(ClientState.Current.Db.Path) ?? AppContext.BaseDirectory);

    /// <summary>The gallery with a template chosen, for the screenshots (the folder shown without the user's profile).</summary>
    internal static AiTemplatesDialog Preview(string? select = null, string category = AiTemplates.Products)
    {
        var dialog = new AiTemplatesDialog(UserFolder(), select, category);
        dialog.Folder.Text = Loc.Format("SaAi_Folder", Path.Combine("…", "Data", AiTemplates.FolderName));
        return dialog;
    }

    /// <summary>The gallery of the templates of <paramref name="category"/> (<see cref="AiTemplates.Products"/>, <see cref="AiTemplates.Parties"/> or <see cref="AiTemplates.Accounts"/>).</summary>
    public static async Task ShowAsync(string category = AiTemplates.Products)
    {
        var dialog = new AiTemplatesDialog(UserFolder(), null, category);
        var area = SystemParameters.WorkArea;
        var box = new MessageBox
        {
            Title = Loc.Get(dialog.Key("GalleryTitle")),
            Content = dialog,
            CloseButtonText = Loc.Get("Common_Close"),
            IsPrimaryButtonEnabled = false,
            IsSecondaryButtonEnabled = false,
            MaxWidth = area.Width - 20,
            MaxHeight = area.Height - 20,
        };
        await box.ShowDialogAsync();
        dialog.SaveIfChanged();
    }

    private Item? Current => List.SelectedItem as Item;

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // The edits of the template left are kept.
        if (e.RemovedItems.Count > 0 && e.RemovedItems[0] is Item left) SaveIfChanged(left);
        ResetDelete();
        Show(Current);
    }

    private void Show(Item? item)
    {
        _loading = true;
        var t = item?.Template;
        var own = t is { BuiltIn: false };
        // One's own template is edited as written (it has no English title).
        TitleBox.Text = t is null ? "" : own ? t.Title : t.TitleIn(Loc.Instance.IsBulgarian);
        DescriptionBox.Text = t is null ? "" : own ? t.Description : t.DescriptionIn(Loc.Instance.IsBulgarian);
        // A built-in template shows the whole text (the common rules put in); one's own as written.
        BodyBox.Text = t is null ? "" : own ? t.Body : t.Text;
        BodyBox.ScrollToHome();
        foreach (var box in new[] { TitleBox, DescriptionBox, BodyBox }) box.IsReadOnly = !own;
        SaveButton.IsEnabled = DeleteButton.IsEnabled = own;
        CopyButton.IsEnabled = SkillButton.IsEnabled = DuplicateButton.IsEnabled = t is not null;
        Hint.Text = t is null ? "" : own ? Loc.Get("SaAi_OwnHint") : string.Join("  ", new[] { Loc.Get("SaAi_BuiltInHint"), Loc.Get("SaAi_InBulgarian") }.Where(s => s.Length > 0));
        Hint.ToolTip = Hint.Text;
        Status.Text = "";
        _loading = false;
    }

    /// <summary>Puts the boxes into a template of the user's; true when something changed.</summary>
    private bool Take(Item item)
    {
        var t = item.Template;
        if (t.BuiltIn || _loading) return false;
        var title = TitleBox.Text.Trim();
        var description = DescriptionBox.Text.Trim();
        var body = BodyBox.Text.Replace("\r\n", "\n");
        if (title == t.Title && description == t.Description && body.Trim() == t.Body.Trim()) return false;
        t.Title = title;
        t.TitleEn = "";
        t.Description = description;
        t.DescriptionEn = "";
        t.SkillDescription = description;
        t.Body = body;
        return true;
    }

    private void SaveIfChanged(Item? item = null)
    {
        item ??= Current;
        // A template just deleted (the list's selection changes as it goes) is not written back.
        if (item is null || !_items.Contains(item) || !Take(item)) return;
        if (item.Template.Title.Length == 0 || item.Template.Body.Trim().Length == 0) return;
        try
        {
            AiTemplates.Save(item.Template, _folder);
            item.Changed();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notifier.Error(Loc.Get("Common_Error"), ex.Message);
        }
    }

    // ------------------------------------------------------------------ buttons

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } item) return;
        SaveIfChanged(item);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetText(item.Template.Text);
                Status.Text = Loc.Get("SaAi_Copied");
                return;
            }
            catch (COMException)
            {
                Thread.Sleep(80);
            }
        }
        Status.Text = Loc.Get("SaAi_CopyFailed");
    }

    private void Skill_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } item) return;
        SaveIfChanged(item);
        var t = item.Template;
        // Owned by the gallery's window: the main window is behind it.
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Zip (*.zip)|*.zip",
            FileName = t.Skill + ".zip",
            Title = Loc.Get("SaAi_SkillTitle"),
            OverwritePrompt = true,
            AddExtension = true,
        };
        if (d.ShowDialog(Window.GetWindow(this)) != true) return;
        var path = d.FileName;
        try
        {
            AiTemplates.WriteSkillZip(t, path);
            Status.Text = Loc.Format(Key("SkillSaved"), Path.GetFileName(path));
            Shell.ShowInFolder(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = ex.Message;
        }
    }

    private void Duplicate_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } item) return;
        SaveIfChanged(item);
        Add(() => AiTemplates.Duplicate(item.Template, _folder));
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        SaveIfChanged();
        Add(() => AiTemplates.New(_folder, _category));
    }

    private void Add(Func<AiTemplate> make)
    {
        try
        {
            var item = new Item(make());
            _items.Add(item);
            List.SelectedItem = item;
            List.ScrollIntoView(item);
            TitleBox.Focus();
            TitleBox.SelectAll();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = ex.Message;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { Template.BuiltIn: false } item) return;
        if (TitleBox.Text.Trim().Length == 0 || BodyBox.Text.Trim().Length == 0)
        {
            Status.Text = Loc.Get("SaAi_TitleNeeded");
            return;
        }
        Take(item);
        try
        {
            AiTemplates.Save(item.Template, _folder);
            item.Changed();
            Status.Text = Loc.Get("SaAi_Saved");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = ex.Message;
        }
    }

    /// <summary>Deleting takes a second click within a few seconds.</summary>
    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { Template.BuiltIn: false } item) return;
        if (!_confirmDelete)
        {
            _confirmDelete = true;
            DeleteButton.Content = Loc.Get("SaAi_DeleteConfirm");
            DeleteButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Danger;
            _deleteTimer.Start();
            return;
        }
        ResetDelete();
        try
        {
            AiTemplates.Delete(item.Template);
            var index = _items.IndexOf(item);
            _items.Remove(item);
            List.SelectedItem = _items.ElementAtOrDefault(Math.Min(index, _items.Count - 1));
            Status.Text = Loc.Get("SaAi_Deleted");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = ex.Message;
        }
    }

    private void ResetDelete()
    {
        _deleteTimer.Stop();
        _confirmDelete = false;
        DeleteButton.Content = Loc.Get("SaAi_Delete");
        DeleteButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary;
    }

    /// <summary>The folder of one's own templates, opened in Explorer (made when missing).</summary>
    private void Folder_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            Shell.Open(_folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = ex.Message;
        }
    }

    private void OpenClaude_Click(object sender, RoutedEventArgs e) => Shell.OpenLink(ClaudeUrl);

    private void OpenChatGpt_Click(object sender, RoutedEventArgs e) => Shell.OpenLink(ChatGptUrl);
}
