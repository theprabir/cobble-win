using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cobble.Services;

namespace Cobble.Views;

/// <summary>Settings window. Changes save immediately to settings.json.</summary>
public sealed partial class SettingsWindow : Window
{
    private bool _loading;

    public SettingsWindow()
    {
        InitializeComponent();
        Title = "Cobble settings";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(600, 620));
        LoadFromSettings();
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var s = AppSettings.Current;
        foreach (ComboBoxItem item in ClientBox.Items)
        {
            if (item.Tag as string == s.Client)
            {
                ClientBox.SelectedItem = item;
            }
        }
        LocalServerBox.Text = s.LocalServerUrl;
        KeepOnTopSwitch.IsOn = s.KeepOnTop;
        DictationSwitch.IsOn = s.DictationEnabled;
        _loading = false;
    }

    private void ClientBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ClientBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }
        AppSettings.Current.Client = (string)item.Tag;
        AppSettings.Save();
    }

    private void LocalServerBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }
        var url = LocalServerBox.Text.Trim();
        if (url.Length == 0)
        {
            url = "http://localhost:11434";
            LocalServerBox.Text = url;
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            LocalServerBox.Text = AppSettings.Current.LocalServerUrl;
            return;
        }
        AppSettings.Current.LocalServerUrl = url;
        AppSettings.Save();
    }

    private void Switch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }
        AppSettings.Current.KeepOnTop = KeepOnTopSwitch.IsOn;
        AppSettings.Current.DictationEnabled = DictationSwitch.IsOn;
        AppSettings.Save();
    }
}
