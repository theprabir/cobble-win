using System.Text;
using Cobble.Services;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace Cobble.Views;

public sealed partial class MainWindow : Window
{
    private const int BoxWidth = 520;
    private const int BoxHeight = 640;

    private readonly IntPtr _hwnd;
    private readonly BrainClient _brain = new();
    private readonly List<BrainTurn> _history = new();
    private SettingsWindow? _settings;
    private bool _busy;
    private bool _quitting;

    public MainWindow()
    {
        InitializeComponent();
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        Title = "Cobble";

        AppWindow.Resize(new Windows.Graphics.SizeInt32(BoxWidth, BoxHeight));
        WindowPlacement.Center(AppWindow, BoxWidth, BoxHeight);
        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
        }

        ApplySettings();
        AppSettings.Changed += ApplySettings;
        Closed += OnClosed;
        // The X button hides the box; there is no tray icon yet, so quitting stays on Ctrl+Q and Settings > Quit.
        AppWindow.Closing += (_, args) =>
        {
            if (!_quitting)
            {
                args.Cancel = true;
                HideBox();
            }
        };

        var hotkeyOk = Hotkeys.Attach(_hwnd, ToggleBox, AppSettings.Current.Hotkey);
        AddNotice(hotkeyOk
            ? $"Ready. Press {Hotkeys.LabelOf(AppSettings.Current.Hotkey)} from any app to show or hide this box."
            : $"Your shortcut ({Hotkeys.LabelOf(AppSettings.Current.Hotkey)}) is in use by another app. Choose a different one in Settings.");
        AskBox.Focus(FocusState.Programmatic);
    }

    // Ctrl+, opens Settings and Ctrl+Q quits. Handled in a KeyDown handler rather than KeyboardAccelerator,
    // because adding accelerators in this WinUI build made the first render fail.
    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrlDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        if (!ctrlDown)
        {
            return;
        }

        // 0xBC is VK_OEM_COMMA, the comma key that goes with Ctrl+,
        if ((int)e.Key == 0xBC)
        {
            e.Handled = true;
            OpenSettings();
        }
        else if (e.Key == VirtualKey.Q)
        {
            e.Handled = true;
            Quit();
        }
    }

    /// <summary>Shows the box, or hides it when it is already in front.</summary>
    public void ToggleBox()
    {
        if (AppWindow.IsVisible && NativeMethods.GetForegroundWindow() == _hwnd)
        {
            HideBox();
        }
        else
        {
            ShowBox();
        }
    }

    public void ShowBox()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }
        Activate();
        AskBox.Focus(FocusState.Programmatic);
    }

    public void HideBox() => AppWindow.Hide();

    public void Quit()
    {
        _quitting = true;
        Close();
    }

    public void OpenSettings()
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow();
            _settings.Closed += (_, _) => _settings = null;
        }
        _settings.Activate();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        AppSettings.Changed -= ApplySettings;
        Hotkeys.Detach();
        _brain.Dispose();
        _settings?.Close();
        _settings = null;
        Application.Current.Exit();
    }

    private void ApplySettings()
    {
        FooterText.Text = $"AI client: {AppSettings.ClientName(AppSettings.Current.Client)}";
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = AppSettings.Current.KeepOnTop;
        }
    }

    private void AddNotice(string text)
    {
        var notice = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
        };
        ConversationPanel.Children.Add(notice);
        ScrollToEnd();
    }

    private TextBlock AddMessage(string speaker, string text)
    {
        var block = new TextBlock
        {
            Text = $"{speaker}: {text}",
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        };
        AutomationProperties.SetName(block, $"{speaker} said");
        ConversationPanel.Children.Add(block);
        ScrollToEnd();
        return block;
    }

    private void ScrollToEnd()
    {
        // Wait for layout so the new message is measured before scrolling to the bottom.
        DispatcherQueue.TryEnqueue(
            () => ThreadScroll.ChangeView(null, ThreadScroll.ScrollableHeight, null));
    }

    private TextBlock AddReply()
    {
        var block = AddMessage("Cobble", "Thinking…");
        return block;
    }

    private async void Submit()
    {
        if (_busy)
        {
            StatusText.Text = "Cobble is still answering. Wait for this reply.";
            return;
        }

        var request = AskBox.Text.Trim();
        if (request.Length == 0)
        {
            StatusText.Text = "Type a request first.";
            return;
        }

        var context = _history.ToList();
        AddMessage("You", request);
        AskBox.Text = string.Empty;
        _history.Add(new BrainTurn("user", request));
        TrimHistory();

        var block = AddReply();
        var streamed = new StringBuilder();
        var progress = new Progress<string>(chunk =>
        {
            streamed.Append(chunk);
            block.Text = "Cobble: " + streamed.ToString().TrimStart();
            ScrollToEnd();
        });

        _busy = true;
        SendButton.IsEnabled = false;
        StatusText.Text = "Cobble is thinking…";
        try
        {
            var answer = await _brain.AskAsync(request, context, progress);
            answer = answer.Trim();
            block.Text = "Cobble: " + answer;
            _history.Add(new BrainTurn("assistant", answer));
            TrimHistory();
            StatusText.Text = "Ready. Type a request below.";
        }
        catch (BrainException error)
        {
            block.Text = "Cobble: " + error.Message;
            StatusText.Text = "Cobble could not answer. The reason is in the box.";
        }
        catch (Exception error)
        {
            Diagnostics.Log($"Unexpected ask failure: {error}");
            block.Text = "Cobble: Something went wrong while asking. Try again, or open Settings and check the AI client.";
            StatusText.Text = "Cobble could not answer.";
        }
        finally
        {
            _busy = false;
            SendButton.IsEnabled = true;
            ScrollToEnd();
            if (NativeMethods.GetForegroundWindow() == _hwnd)
            {
                AskBox.Focus(FocusState.Programmatic);
            }
        }
    }

    private void TrimHistory()
    {
        if (_history.Count > 20)
        {
            _history.RemoveRange(0, _history.Count - 20);
        }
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

    private void MicButton_Click(object sender, RoutedEventArgs e) =>
        StatusText.Text = "Dictation is not available yet. It arrives in a later update.";

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void HideButton_Click(object sender, RoutedEventArgs e) => HideBox();

}
