using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;
using Windows.System;
using Cobble.Services;

namespace Cobble.Views;

/// <summary>The Cobble box: conversation, composer, and status. Mirrors the macOS Atticus box.</summary>
public sealed partial class MainWindow : Window
{
    private SettingsWindow? _settings;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Cobble";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(520, 640));

        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
        }

        ApplySettings();
        AppSettings.Changed += () => DispatcherQueue.TryEnqueue(ApplySettings);
        AddNotice("Cobble is ready. The AI brain connects in the next phase; this window is the new interface.");
        AskBox.Focus(FocusState.Programmatic);
    }

    private void ApplySettings()
    {
        FooterText.Text = $"AI client: {AppSettings.Current.Client}";
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = AppSettings.Current.KeepOnTop;
        }
    }

    private void AddNotice(string text)
    {
        var notice = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
        AutomationProperties.SetName(notice, "Notice");
        Thread.Children.Add(notice);
    }

    private void AddMessage(string who, string text)
    {
        var header = new TextBlock
        {
            Text = who,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Opacity = 0.7,
        };
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var panel = new StackPanel { Spacing = 2 };
        AutomationProperties.SetName(panel, $"{who} message");
        panel.Children.Add(header);
        panel.Children.Add(body);
        Thread.Children.Add(panel);
        ThreadScroll.ChangeView(null, ThreadScroll.ScrollableHeight, null);
    }

    private void Submit()
    {
        var text = AskBox.Text.Trim();
        if (text.Length == 0)
        {
            StatusText.Text = "Type a request first.";
            return;
        }
        AddMessage("You", text);
        AskBox.Text = string.Empty;
        StatusText.Text = "Working…";
        // Phase 2 replaces this placeholder with the brain bridge reply.
        AddMessage("Cobble", "The brain bridge is not connected yet.");
        StatusText.Text = "Ready.";
    }

    private void AskBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                        .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (e.Key == VirtualKey.Enter && !shift)
        {
            e.Handled = true;
            Submit();
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            HideBox();
        }
    }

    private void SendButton_Click(object sender, RoutedEventArgs e) => Submit();

    private void MicButton_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = AppSettings.Current.DictationEnabled
            ? "Dictation arrives in a later phase."
            : "Dictation is off. Turn it on in Settings.";
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void HideButton_Click(object sender, RoutedEventArgs e) => HideBox();

    public void OpenSettings()
    {
        _settings ??= new SettingsWindow();
        _settings.Activate();
    }

    public void HideBox() => AppWindow.Hide();
}
