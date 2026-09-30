using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI;
using Windows.UI;
using Coworker.Models;
using Coworker.Services;

namespace Coworker.Pages;

public sealed partial class DictionaryPage : Page
{
    private List<DictionaryEntry> _entries = new();
    private string _searchText = "";
    private bool _addFormVisible;

    public DictionaryPage()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadEntries();
    }

    private async void LoadEntries()
    {
        ShowState("loading");
        try
        {
            _entries = await ApiService.Shared.GetDictionaryEntries();
            DispatcherQueue.TryEnqueue(() =>
            {
                UpdateSubtitle();
                RenderEntries();
            });
        }
        catch
        {
            DispatcherQueue.TryEnqueue(() => RenderEntries());
        }
    }

    private void UpdateSubtitle()
    {
        SubtitleText.Text = _entries.Count == 0
            ? "Custom words and replacements for cleaner dictation."
            : $"{_entries.Count} custom entries ready for transcription and text expansion.";
    }

    private void RenderEntries()
    {
        var filtered = string.IsNullOrEmpty(_searchText)
            ? _entries
            : _entries.Where(e =>
                e.Word.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
                e.Definition.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
                (e.Shortcut?.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();

        ContentPanel.Children.Clear();

        if (filtered.Count == 0 && _entries.Count == 0)
        {
            ShowState("empty");
            return;
        }

        ShowState("content");

        // Section header
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(24, 20, 24, 12) };
        header.Children.Add(new TextBlock
        {
            Text = "Dictionary Entries", FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        });
        header.Children.Add(new TextBlock
        {
            Text = $"({filtered.Count})", FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["TextFillColorTertiaryBrush"]
        });
        ContentPanel.Children.Add(header);

        foreach (var entry in filtered)
        {
            ContentPanel.Children.Add(CreateEntryRow(entry));
        }
    }

    private UIElement CreateEntryRow(DictionaryEntry entry)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(12), Margin = new Thickness(24, 0, 24, 8),
            Padding = new Thickness(16, 10, 16, 10),
            Background = new SolidColorBrush(Color.FromArgb(0x0F, 0x24, 0x73, 0xF2)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x2E, 0x24, 0x73, 0xF2)),
            BorderThickness = new Thickness(1)
        };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Left: word + type badge + definition
        var left = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var wordRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        wordRow.Children.Add(new TextBlock
        {
            Text = entry.Word, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });

        var badge = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(5, 2, 5, 2),
            Background = new SolidColorBrush(Color.FromArgb(0x1A, 0x80, 0x80, 0x80))
        };
        badge.Child = new TextBlock
        {
            Text = entry.TypeLabel, FontSize = 9, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        };
        wordRow.Children.Add(badge);
        left.Children.Add(wordRow);

        if (!string.IsNullOrEmpty(entry.Definition) && entry.Definition != entry.Word)
        {
            left.Children.Add(new TextBlock
            {
                Text = entry.Definition, FontSize = 12, MaxLines = 1,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            });
        }
        Grid.SetColumn(left, 0);
        row.Children.Add(left);

        // Middle: shortcut
        if (!string.IsNullOrEmpty(entry.Shortcut))
        {
            var shortcutPill = new Border
            {
                CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(8, 0, 0, 0),
                Background = new SolidColorBrush(Color.FromArgb(0x14, 0x24, 0x73, 0xF2)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0x24, 0x73, 0xF2)),
                BorderThickness = new Thickness(0.5), VerticalAlignment = VerticalAlignment.Center
            };
            var shortcutContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            shortcutContent.Children.Add(new FontIcon
            {
                Glyph = "\uE72A", FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 0x24, 0x73, 0xF2))
            });
            shortcutContent.Children.Add(new TextBlock
            {
                Text = entry.Shortcut, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.Medium,
                Foreground = (Brush)Application.Current.Resources["CwAccentBrush"],
                MaxLines = 1, MaxWidth = 200
            });
            shortcutPill.Child = shortcutContent;
            Grid.SetColumn(shortcutPill, 1);
            row.Children.Add(shortcutPill);
        }

        // Right: actions (on hover)
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        var editBtn = new Button
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13),
            Padding = new Thickness(0), Background = new SolidColorBrush(Color.FromArgb(0x1A, 0x24, 0x73, 0xF2))
        };
        editBtn.Content = new FontIcon { Glyph = "\uE70F", FontSize = 12, Foreground = (Brush)Application.Current.Resources["CwAccentBrush"] };

        var deleteBtn = new Button
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13),
            Padding = new Thickness(0), Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0x00, 0x00))
        };
        deleteBtn.Content = new FontIcon { Glyph = "\uE74D", FontSize = 12, Foreground = new SolidColorBrush(Colors.Red) };
        deleteBtn.Click += async (_, _) =>
        {
            try { await ApiService.Shared.DeleteDictionaryEntry(entry.Id); } catch { }
            _entries.Remove(entry);
            UpdateSubtitle();
            RenderEntries();
        };

        actions.Children.Add(editBtn);
        actions.Children.Add(deleteBtn);
        Grid.SetColumn(actions, 2);
        row.Children.Add(actions);

        card.Child = row;

        card.PointerEntered += (_, _) => actions.Visibility = Visibility.Visible;
        card.PointerExited += (_, _) => actions.Visibility = Visibility.Collapsed;

        return card;
    }

    private void ShowState(string state)
    {
        ContentPanel.Visibility = state == "content" ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = state == "empty" ? Visibility.Visible : Visibility.Collapsed;
        LoadingState.Visibility = state == "loading" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnToggleAddForm(object sender, RoutedEventArgs e)
    {
        _addFormVisible = !_addFormVisible;
        AddFormPanel.Visibility = _addFormVisible ? Visibility.Visible : Visibility.Collapsed;
        AddIcon.Glyph = _addFormVisible ? "\uE711" : "\uE710";
        AddText.Text = _addFormVisible ? "Cancel" : "Add Entry";
        if (_addFormVisible) { NewWordBox.Text = ""; NewShortcutBox.Text = ""; }
    }

    private async void OnSaveEntry(object sender, RoutedEventArgs e)
    {
        var word = NewWordBox.Text.Trim();
        if (string.IsNullOrEmpty(word)) return;
        var shortcut = NewShortcutBox.Text.Trim();

        try
        {
            await ApiService.Shared.AddDictionaryEntry(word, word, string.IsNullOrEmpty(shortcut) ? null : shortcut);
            _addFormVisible = false;
            AddFormPanel.Visibility = Visibility.Collapsed;
            AddIcon.Glyph = "\uE710";
            AddText.Text = "Add Entry";
            LoadEntries();
        }
        catch { }
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => LoadEntries();

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _searchText = SearchBox.Text;
        ClearSearch.Visibility = string.IsNullOrEmpty(_searchText) ? Visibility.Collapsed : Visibility.Visible;
        RenderEntries();
    }

    private void OnClearSearch(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = "";
        _searchText = "";
        ClearSearch.Visibility = Visibility.Collapsed;
        RenderEntries();
    }
}
