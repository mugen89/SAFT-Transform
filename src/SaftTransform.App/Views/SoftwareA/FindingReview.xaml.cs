using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels.SoftwareA;
using SaftTransform.Core.Sources.SoftwareA;
using MessageBox = Wpf.Ui.Controls.MessageBox;

namespace SaftTransform.App.Views.SoftwareA;

/// <summary>The review of the monthly file's findings (<see cref="FindingReviewModel"/>), in a window over the program.</summary>
public partial class FindingReview : UserControl
{
    private readonly FindingReviewModel _model;

    private FindingReview(FindingReviewModel model)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width - 80);
        Height = Math.Min(Height, area.Height - 200);
        model.EvidenceShown += (_, _) => ShowTable();
        model.CloseRequested += (_, _) => Window.GetWindow(this)?.Close();
        ShowTable();
    }

    /// <summary>The review as it is drawn in the window, for the screenshots.</summary>
    internal static FindingReview Preview(FindingReviewModel model) => new(model);

    /// <summary>Shows the review until it is closed (or a form is to be opened: <see cref="FindingReviewModel.OpenForm"/>).</summary>
    public static async Task ShowAsync(FindingReviewModel model)
    {
        var review = new FindingReview(model);
        var area = SystemParameters.WorkArea;
        var box = new MessageBox
        {
            Title = Loc.Get("Rev_Title"),
            Content = review,
            CloseButtonText = Loc.Get("Common_Close"),
            IsPrimaryButtonEnabled = false,
            IsSecondaryButtonEnabled = false,
            MaxWidth = area.Width - 20,
            MaxHeight = area.Height - 20,
        };
        // On the window: the keys work wherever the focus is (the close button, say).
        box.PreviewKeyDown += review.OnPreviewKeyDown;
        await box.ShowDialogAsync();
    }

    /// <summary>
    /// Several rows: the Excel row number, then a column per report column with its title (the one the finding is about
    /// in the accent colour); the finding's row selected and scrolled to.
    /// </summary>
    private void ShowTable()
    {
        RowsGrid.ItemsSource = null;
        RowsGrid.Columns.Clear();
        if (!_model.IsTable || _model.Evidence is not { } e) return;
        RowsGrid.Columns.Add(new DataGridTextColumn
        {
            Header = Loc.Get("Rev_ColRow"),
            Binding = new Binding(nameof(EvidenceRow.Row)),
            ElementStyle = Muted(),
        });
        for (var i = 0; i < e.Columns.Count; i++)
        {
            var c = e.Columns[i];
            var header = new TextBlock { Text = c.Display, TextWrapping = TextWrapping.Wrap, MaxWidth = 220, ToolTip = c.Display };
            var column = new DataGridTextColumn { Header = header, Binding = new Binding($"{nameof(EvidenceRow.Cells)}[{i}]"), MaxWidth = 360 };
            if (c.Highlight)
            {
                header.FontWeight = FontWeights.SemiBold;
                header.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
                var style = new Style(typeof(TextBlock), DataGridTextColumn.DefaultElementStyle);
                style.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
                style.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("AccentTextFillColorPrimaryBrush")));
                column.ElementStyle = style;
            }
            RowsGrid.Columns.Add(column);
        }
        RowsGrid.ItemsSource = e.Rows;
        var focus = e.Rows.FirstOrDefault(r => r.Highlight);
        RowsGrid.SelectedItem = focus;
        if (focus is not null) Dispatcher.BeginInvoke(() => RowsGrid.ScrollIntoView(focus), DispatcherPriority.Loaded);
    }

    private static Style Muted()
    {
        var style = new Style(typeof(TextBlock), DataGridTextColumn.DefaultElementStyle);
        style.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextFillColorTertiaryBrush")));
        return style;
    }

    /// <summary>Alt+← and Alt+→: the previous and the next finding.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Alt) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Left && _model.PreviousCommand.CanExecute(null))
        {
            _model.PreviousCommand.Execute(null);
            e.Handled = true;
        }
        else if (key == Key.Right && _model.NextCommand.CanExecute(null))
        {
            _model.NextCommand.Execute(null);
            e.Handled = true;
        }
    }
}
