using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Coworker.Helpers;
using Coworker.Models;
using Coworker.Services;

namespace Coworker.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly AppSettings _settings = AppSettings.Instance;
    private bool _isLoading = true;

    public SettingsPage()
    {
        InitializeComponent();
        LoadSettings();
        _isLoading = false;
        FetchModelsFromServer();
    }

    private void LoadSettings()
    {
        ChatModeToggle.IsOn = _settings.ChatModeEnabled;
        TranslationToggle.IsOn = _settings.TranslationEnabled;
        PrivacyModeToggle.IsOn = _settings.PrivacyModeEnabled;
        FunctionsToggle.IsOn = _settings.EnableFunctions;

        ClipboardToggle.IsOn = _settings.ClipboardHistoryEnabled;
        AutoPasteToggle.IsOn = _settings.AutoPaste;
        AutoEnterToggle.IsOn = _settings.AutoSubmitEnabled;
        MediaBarToggle.IsOn = _settings.ShowMediaBar;
        ClearOnQuitToggle.IsOn = _settings.ClearHistoryOnQuit;

        LoadLanguages();
        LoadMaxItems();

        VersionText.Text = $"v{ApiConstants.AppVersion}";
    }

    private async void FetchModelsFromServer()
    {
        var allModels = await ApiService.Shared.GetAllModels();
        DispatcherQueue.TryEnqueue(() => RenderModelCards(allModels.Transcription));
    }

    private void RenderModelCards(List<TranscriptionModel> models)
    {
        if (models.Count == 0) return;

        if (!models.Any(m => m.Code == _settings.SelectedModel))
        {
            _settings.SelectedModel = models.First().Code;
            _settings.Save();
        }

        var viewModels = models.Select(m => new ModelCardViewModel(
            m.Code, m.Name, m.Description, m.Icon ?? "\u2728",
            m.Code == _settings.SelectedModel ? Visibility.Visible : Visibility.Collapsed
        )).ToArray();

        ModelCardsRepeater.ItemsSource = viewModels;
    }

    private void LoadLanguages()
    {
        var languages = LanguageOption.Languages;
        LanguageCombo.Items.Clear();
        int selectedIndex = 0;

        for (int i = 0; i < languages.Length; i++)
        {
            LanguageCombo.Items.Add(new ComboBoxItem
            {
                Content = languages[i].Name,
                Tag = languages[i].Code
            });
            if (languages[i].Code == _settings.SelectedLanguage)
                selectedIndex = i;
        }

        LanguageCombo.SelectedIndex = selectedIndex;
    }

    private void LoadMaxItems()
    {
        var options = new[] { 10, 25, 50, 100, 200 };
        MaxItemsCombo.Items.Clear();
        int selectedIndex = 2;

        for (int i = 0; i < options.Length; i++)
        {
            MaxItemsCombo.Items.Add(new ComboBoxItem
            {
                Content = options[i].ToString(),
                Tag = options[i]
            });
            if (options[i] == _settings.MaxHistoryItems)
                selectedIndex = i;
        }

        MaxItemsCombo.SelectedIndex = selectedIndex;
    }

    private void SaveSettings()
    {
        if (_isLoading) return;
        _settings.Save();
    }

    private void OnChatModeToggled(object sender, RoutedEventArgs e)
    {
        _settings.ChatModeEnabled = ChatModeToggle.IsOn;
        SaveSettings();
    }

    private void OnTranslationToggled(object sender, RoutedEventArgs e)
    {
        _settings.TranslationEnabled = TranslationToggle.IsOn;
        SaveSettings();
    }

    private void OnPrivacyModeToggled(object sender, RoutedEventArgs e)
    {
        _settings.PrivacyModeEnabled = PrivacyModeToggle.IsOn;
        SaveSettings();
    }

    private void OnFunctionsToggled(object sender, RoutedEventArgs e)
    {
        _settings.EnableFunctions = FunctionsToggle.IsOn;
        SaveSettings();
    }

    private void OnClipboardToggled(object sender, RoutedEventArgs e)
    {
        _settings.ClipboardHistoryEnabled = ClipboardToggle.IsOn;
        SaveSettings();
    }

    private void OnAutoPasteToggled(object sender, RoutedEventArgs e)
    {
        _settings.AutoPaste = AutoPasteToggle.IsOn;
        SaveSettings();
    }

    private void OnAutoEnterToggled(object sender, RoutedEventArgs e)
    {
        _settings.AutoSubmitEnabled = AutoEnterToggle.IsOn;
        SaveSettings();
    }

    private void OnMediaBarToggled(object sender, RoutedEventArgs e)
    {
        _settings.ShowMediaBar = MediaBarToggle.IsOn;
        SaveSettings();
    }

    private void OnClearOnQuitToggled(object sender, RoutedEventArgs e)
    {
        _settings.ClearHistoryOnQuit = ClearOnQuitToggle.IsOn;
        SaveSettings();
    }

    private void OnMaxItemsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MaxItemsCombo.SelectedItem is ComboBoxItem item && item.Tag is int value)
        {
            _settings.MaxHistoryItems = value;
            SaveSettings();
        }
    }

    private void OnModelCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string code)
        {
            _settings.SelectedModel = code;
            SaveSettings();
            FetchModelsFromServer();
        }
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageCombo.SelectedItem is ComboBoxItem item && item.Tag is string code)
        {
            _settings.SelectedLanguage = code;
            SaveSettings();
        }
    }

    private void OnCheckForUpdates(object sender, RoutedEventArgs e)
    {
        _ = Windows.System.Launcher.LaunchUriAsync(
            new Uri($"{ApiConstants.WebBaseUrl}/coworker/download"));
    }

    private void OnRestart(object sender, RoutedEventArgs e)
    {
        Microsoft.Windows.AppLifecycle.AppInstance.Restart("");
    }

    private void OnQuit(object sender, RoutedEventArgs e)
    {
        App.Quit();
    }
}

public record ModelCardViewModel(
    string Code,
    string Name,
    string Description,
    string Icon,
    Visibility IsSelectedVisibility);
