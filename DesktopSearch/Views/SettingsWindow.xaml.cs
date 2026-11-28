using System.Collections.ObjectModel;
using System.Windows;
using DesktopSearch.Core.Models;
using DesktopSearch.Services;
using DesktopSearch.ViewModels;
using Microsoft.Win32;

namespace DesktopSearch.Views;

public partial class SettingsWindow : Window
{
    private readonly AppCoordinator _coordinator;
    private readonly ObservableCollection<string> _includedFolders;
    private readonly ObservableCollection<string> _excludedFolders;
    private readonly ObservableCollection<string> _excludedPatterns;
    private readonly uint _initialHash;

    public SettingsWindow(AppCoordinator coordinator)
    {
        InitializeComponent();
        _coordinator = coordinator;

        var s = _coordinator.Settings;
        _initialHash = s.ComputeIndexingHash();

        _includedFolders = new ObservableCollection<string>(s.IncludedFolders);
        _excludedFolders = new ObservableCollection<string>(s.ExcludedFolders);
        _excludedPatterns = new ObservableCollection<string>(s.ExcludedPatterns);

        IncludedListBox.ItemsSource = _includedFolders;
        ExcludedFoldersListBox.ItemsSource = _excludedFolders;
        ExcludedPatternsListBox.ItemsSource = _excludedPatterns;

        IncludeHiddenCheck.IsChecked = s.IncludeHiddenFiles;
        IncludeSystemCheck.IsChecked = s.IncludeSystemFiles;
        ExcludeProfileDotFoldersCheck.IsChecked = s.ExcludeUserProfileDotFolders;
        ShowWidgetStartupCheck.IsChecked = s.ShowDesktopWidgetOnStartup;
        WidgetTopmostCheck.IsChecked = s.WidgetAlwaysOnTop;
        MinimizeToTrayCheck.IsChecked = s.MinimizeToTrayOnClose;
        HotkeyComboBox.Text = s.GlobalHotkey;

        var stats = _coordinator.Engine.GetStatistics(IndexSettings.DefaultIndexPath);
        IndexStatsText.Text =
            $"Index File: {IndexSettings.DefaultIndexPath}\n" +
            $"File Size: {SearchResultItemViewModel.FormatSize(stats.IndexFileSizeBytes)}\n" +
            $"Total Entries: {stats.TotalEntries:N0} ({stats.FileCount:N0} files, {stats.FolderCount:N0} folders)\n" +
            $"Last Indexed (Local): {(stats.LastIndexedUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "Never")}";
    }

    private void AddIncludedFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select folder or drive to include" };
        if (dlg.ShowDialog(this) == true && !_includedFolders.Contains(dlg.FolderName, StringComparer.OrdinalIgnoreCase))
            _includedFolders.Add(dlg.FolderName);
    }

    private void RemoveIncludedFolder_Click(object sender, RoutedEventArgs e)
    {
        if (IncludedListBox.SelectedItem is string item)
            _includedFolders.Remove(item);
    }

    private void AddExcludedFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select folder to exclude" };
        if (dlg.ShowDialog(this) == true && !_excludedFolders.Contains(dlg.FolderName, StringComparer.OrdinalIgnoreCase))
            _excludedFolders.Add(dlg.FolderName);
    }

    private void RemoveExcludedFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ExcludedFoldersListBox.SelectedItem is string item)
            _excludedFolders.Remove(item);
    }

    private void AddPattern_Click(object sender, RoutedEventArgs e)
    {
        var p = NewPatternTextBox.Text.Trim();
        if (!string.IsNullOrEmpty(p) && !_excludedPatterns.Contains(p, StringComparer.OrdinalIgnoreCase))
        {
            _excludedPatterns.Add(p);
            NewPatternTextBox.Clear();
        }
    }

    private void RemovePattern_Click(object sender, RoutedEventArgs e)
    {
        if (ExcludedPatternsListBox.SelectedItem is string item)
            _excludedPatterns.Remove(item);
    }

    private void RebuildNow_Click(object sender, RoutedEventArgs e)
    {
        _ = _coordinator.RebuildIndexAsync();
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var updated = new IndexSettings
        {
            IncludedFolders = [.. _includedFolders],
            ExcludedFolders = [.. _excludedFolders],
            ExcludedPatterns = [.. _excludedPatterns],
            IncludeHiddenFiles = IncludeHiddenCheck.IsChecked == true,
            IncludeSystemFiles = IncludeSystemCheck.IsChecked == true,
            ExcludeUserProfileDotFolders = ExcludeProfileDotFoldersCheck.IsChecked == true,
            ShowDesktopWidgetOnStartup = ShowWidgetStartupCheck.IsChecked == true,
            WidgetAlwaysOnTop = WidgetTopmostCheck.IsChecked == true,
            MinimizeToTrayOnClose = MinimizeToTrayCheck.IsChecked == true,
            GlobalHotkey = string.IsNullOrWhiteSpace(HotkeyComboBox.Text) ? "Ctrl+Space" : HotkeyComboBox.Text.Trim(),
            WidgetLeft = _coordinator.Settings.WidgetLeft,
            WidgetTop = _coordinator.Settings.WidgetTop
        };

        bool rebuildRequired = updated.ComputeIndexingHash() != _initialHash;
        _coordinator.ApplySettings(updated, rebuildRequired);
        DialogResult = true;
        Close();
    }
}
