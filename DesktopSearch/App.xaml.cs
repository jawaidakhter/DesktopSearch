using System.Windows;
using DesktopSearch.Services;

namespace DesktopSearch;

public partial class App : System.Windows.Application
{
    private AppCoordinator? _coordinator;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _coordinator = new AppCoordinator();
        await _coordinator.InitializeAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _coordinator?.Dispose();
        base.OnExit(e);
    }
}
