using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DesktopSearch.Services;

/// <summary>
/// Manages the Windows system tray icon and context menu.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon? _customIcon;

    public event EventHandler? OpenMainRequested;
    public event EventHandler? ToggleWidgetRequested;
    public event EventHandler? RebuildIndexRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Search Window", null, (_, _) => OpenMainRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("Show / Hide Desktop Widget", null, (_, _) => ToggleWidgetRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Rebuild Index Now", null, (_, _) => RebuildIndexRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("Settings...", null, (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        _customIcon = LoadAppIcon();
        _notifyIcon = new NotifyIcon
        {
            Icon = _customIcon ?? SystemIcons.Application,
            Text = "Desktop Search",
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => OpenMainRequested?.Invoke(this, EventArgs.Empty);
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Resources/app.ico");
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo is not null)
                return new Icon(streamInfo.Stream);
        }
        catch
        {
            // Fall back to system icon.
        }
        return null;
    }

    public void UpdateTooltip(string text)
    {
        _notifyIcon.Text = text.Length > 63 ? text[..63] : text;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _customIcon?.Dispose();
    }
}
