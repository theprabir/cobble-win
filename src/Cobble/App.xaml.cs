using Microsoft.UI.Xaml;
using Cobble.Services;
using Cobble.Views;

namespace Cobble;

/// <summary>Application entry: loads settings and opens the Cobble box window.</summary>
public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppSettings.Load();
        _window = new MainWindow();
        _window.Activate();
    }
}
