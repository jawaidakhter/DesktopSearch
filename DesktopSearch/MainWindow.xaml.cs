using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesktopSearch.Core.Models;
using DesktopSearch.Services;
using DesktopSearch.ViewModels;
using Microsoft.Win32;

namespace DesktopSearch;

public partial class MainWindow : Window
{
    private readonly AppCoordinator _coordinator;
    private readonly MainViewModel _viewModel;

    public MainWindow(AppCoordinator coordinator)
    {
        InitializeComponent();
        _coordinator = coordinator;
        _viewModel = new MainViewModel(coordinator);
        DataContext = _viewModel;
    }

    public void SetSearchQuery(string query)
    {
        _viewModel.QueryText = query;
        SearchTextBox.Focus();
        SearchTextBox.CaretIndex = SearchTextBox.Text.Length;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_coordinator.IsExiting && _coordinator.Settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    private void ResultsListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.SelectedResult is not null)
            AppCoordinator.OpenFile(_viewModel.SelectedResult.FullPath);
    }

    private void GridViewColumnHeader_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader header || header.Column is null)
            return;

        var title = header.Column.Header?.ToString();
        var field = title switch
        {
            "Name" => SearchSortField.Name,
            "Path" => SearchSortField.Path,
            "Size" => SearchSortField.Size,
            "Modified" => SearchSortField.Modified,
            "Type" => SearchSortField.Extension,
            _ => SearchSortField.Relevance
        };

        if (_viewModel.SortBy == field)
            _viewModel.SortDescending = !_viewModel.SortDescending;
        else
        {
            _viewModel.SortBy = field;
            _viewModel.SortDescending = false;
        }
    }

    private void BrowseScopeFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select folder to scope search"
        };
        if (dialog.ShowDialog(this) == true)
            _viewModel.ScopeFolder = dialog.FolderName;
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.QueryText = string.Empty;
        SearchTextBox.Focus();
    }
}
