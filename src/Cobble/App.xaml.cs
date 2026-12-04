using Microsoft.UI.Xaml;
using Cobble.Services;
using Cobble.Views;

namespace Cobble;

/// <summary>Application entry: loads settings and opens the Cobble box window.</summary>
public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Diagnostics.Log($"Unhandled error: {e.Message}{Environment.NewLine}{e.Exception}");
    }

    public static App Instance => (App)Current;

    public MainWindow? Box { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppSettings.Load();
        Box = new MainWindow();
        Box.Activate();
        ListenForSecondLaunch(Box);
    }

    private static void ListenForSecondLaunch(MainWindow box)
    {
        var listener = SingleInstance.CreateShowListener();
        var dispatcher = box.DispatcherQueue;
        var thread = new Thread(() =>
        {
            while (listener.WaitOne())
            {
                dispatcher.TryEnqueue(box.ShowBox);
            }
        })
        {
            IsBackground = true,
            Name = "Cobble single-instance listener",
        };
        thread.Start();
    }
}
