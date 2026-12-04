using Cobble.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Cobble.Views;

public sealed partial class SettingsWindow : Window
{
    private bool _loading;

    public SettingsWindow()
    {
        InitializeComponent();
        Title = "Cobble settings";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(600, 620));
        WindowPlacement.Center(AppWindow, 600, 620);
        LoadFromSettings();
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var settings = AppSettings.Current;
        SelectTag(ClientBox, settings.Client);
        SelectTag(HotkeyBox, settings.Hotkey);
        LocalServerBox.Text = settings.LocalServerUrl;
        KeepOnTopSwitch.IsOn = settings.KeepOnTop;
        _loading = false;
    }

    private static void SelectTag(ComboBox box, string tag)
    {
        foreach (ComboBoxItem item in box.Items)
        {
            if (item.Tag as string == tag)
            {
                box.SelectedItem = item;
                return;
            }
        }
    }

    private void ClientBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ClientBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }
        AppSettings.Current.Client = (string)item.Tag;
        SaveOrReport();
    }

    private void HotkeyBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || HotkeyBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        var id = (string)item.Tag;
        if (!Hotkeys.TryUse(id, out var error))
        {
            // Hotkeys.TryUse restores the previous shortcut; show it again in the picker.
            ShowError(error);
            _loading = true;
            SelectTag(HotkeyBox, AppSettings.Current.Hotkey);
            _loading = false;
            return;
        }

        AppSettings.Current.Hotkey = id;
        SaveOrReport();
    }

    private void LocalServerBox_LostFocus(object sender, RoutedEventArgs e) => CommitServerUrl();

    private void LocalServerBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            CommitServerUrl();
            e.Handled = true;
        }
    }

    private void CommitServerUrl()
    {
        if (_loading)
        {
            return;
        }

        var url = LocalServerBox.Text.Trim();
        if (url.Length == 0)
        {
            url = AppSettings.DefaultServerUrl;
        }

        if (!AppSettings.IsValidServerUrl(url))
        {
            ShowError("Enter a full address such as http://localhost:11434.");
            LocalServerBox.Text = AppSettings.Current.LocalServerUrl;
            return;
        }

        LocalServerBox.Text = url;
        if (url == AppSettings.Current.LocalServerUrl)
        {
            return;
        }
        AppSettings.Current.LocalServerUrl = url;
        SaveOrReport();
    }

    private void KeepOnTopSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }
        AppSettings.Current.KeepOnTop = KeepOnTopSwitch.IsOn;
        SaveOrReport();
    }

    private void QuitButton_Click(object sender, RoutedEventArgs e) => App.Instance.Box?.Quit();

    private void SaveOrReport()
    {
        if (AppSettings.Save())
        {
            ErrorBar.IsOpen = false;
        }
        else
        {
            ShowError("The change works for this session but could not be written to settings.json in %APPDATA%\\Cobble.");
        }
    }

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }
}
