using System.Windows;
using System.Windows.Input;
using DesktopSearch.Core.Search;
using DesktopSearch.Services;
using DesktopSearch.ViewModels;

namespace DesktopSearch.Views;

public partial class SearchWidgetWindow : Window
{
    private readonly AppCoordinator _coordinator;
    private CancellationTokenSource? _searchCts;

    public SearchWidgetWindow(AppCoordinator coordinator)
    {
        InitializeComponent();
        _coordinator = coordinator;
        Topmost = _coordinator.Settings.WidgetAlwaysOnTop;

        if (_coordinator.Settings.WidgetLeft >= 0)
        {
            Left = _coordinator.Settings.WidgetLeft;
            Top = _coordinator.Settings.WidgetTop;
        }
        else
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Top = 48;
        }
    }

    public void FocusSearchBox()
    {
        WidgetSearchBox.Focus();
        WidgetSearchBox.SelectAll();
    }

    private void DragBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.Controls.TextBox)
            return;

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
            _coordinator.Settings.WidgetLeft = Left;
            _coordinator.Settings.WidgetTop = Top;
            _coordinator.Settings.Save();
        }
    }

    private async void WidgetSearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        _searchCts?.Cancel();
        var text = WidgetSearchBox.Text.Trim();

        if (string.IsNullOrEmpty(text))
        {
            ResultsContainer.Visibility = Visibility.Collapsed;
            WidgetResultsList.ItemsSource = null;
            return;
        }

        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        try
        {
            await Task.Delay(50, ct);
            var query = QueryParser.Parse(text);
            query.MaxResults = 10;

            var result = await Task.Run(() => _coordinator.Engine.Search(query, ct), ct);
            if (ct.IsCancellationRequested)
                return;

            var items = result.Items.Select(x => new SearchResultItemViewModel(x, _coordinator.IconCache)).ToList();
            WidgetResultsList.ItemsSource = items;
            if (items.Count > 0)
                WidgetResultsList.SelectedIndex = 0;

            WidgetMatchCountText.Text = $"{result.TotalMatches:N0} matches ({result.Elapsed.TotalMilliseconds:F1} ms)";
            ResultsContainer.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke.
        }
    }

    private void WidgetSearchBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (!string.IsNullOrEmpty(WidgetSearchBox.Text))
            {
                WidgetSearchBox.Clear();
            }
            else
            {
                ResultsContainer.Visibility = Visibility.Collapsed;
            }
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Down && WidgetResultsList.Items.Count > 0)
        {
            WidgetResultsList.SelectedIndex = Math.Min(WidgetResultsList.Items.Count - 1, WidgetResultsList.SelectedIndex + 1);
            WidgetResultsList.ScrollIntoView(WidgetResultsList.SelectedItem);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Up && WidgetResultsList.Items.Count > 0)
        {
            WidgetResultsList.SelectedIndex = Math.Max(0, WidgetResultsList.SelectedIndex - 1);
            WidgetResultsList.ScrollIntoView(WidgetResultsList.SelectedItem);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            {
                var queryText = WidgetSearchBox.Text;
                HideResultsList();
                _coordinator.ShowMainWindow(queryText);
                e.Handled = true;
                return;
            }

            if (WidgetResultsList.SelectedItem is SearchResultItemViewModel selected)
            {
                OpenAndHideResults(selected, openContainingFolder: (Keyboard.Modifiers & ModifierKeys.Control) != 0);
                e.Handled = true;
            }
        }
    }

    private void WidgetResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (WidgetResultsList.SelectedItem is SearchResultItemViewModel selected)
            OpenAndHideResults(selected, openContainingFolder: false);
    }

    private void OpenAndHideResults(SearchResultItemViewModel selected, bool openContainingFolder)
    {
        HideResultsList();
        if (openContainingFolder)
            AppCoordinator.OpenContainingFolder(selected.FullPath);
        else
            AppCoordinator.OpenFile(selected.FullPath);
    }

    private void HideResultsList()
    {
        ResultsContainer.Visibility = Visibility.Collapsed;
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        _coordinator.Settings.WidgetAlwaysOnTop = Topmost;
        _coordinator.Settings.Save();
    }

    private void ExpandButton_Click(object sender, RoutedEventArgs e)
    {
        var queryText = WidgetSearchBox.Text;
        HideResultsList();
        _coordinator.ShowMainWindow(queryText);
    }

    private void HideButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }
}
